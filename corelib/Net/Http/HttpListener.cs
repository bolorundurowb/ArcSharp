using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net
{
    public class HttpListener : IDisposable
    {
        private TcpListener _listener;
        private bool _started;
        private readonly List<TcpClient> _activeClients = new List<TcpClient>();

        public void Start()
        {
            if (_started)
            {
                return;
            }
            string prefix = Prefixes.Prefix;
            if (prefix == null)
            {
                throw new InvalidOperationException("A prefix must be added before starting the listener.");
            }

            Uri uri = new Uri(prefix);
            if (!string.Equals(uri.Scheme, "http", StringComparison.Ordinal) || !string.Equals(uri.AbsolutePath, "/", StringComparison.Ordinal))
            {
                throw new NotSupportedException("Only an HTTP root prefix is supported.");
            }
            IPAddress address = IPAddress.Parse(string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ? "127.0.0.1" : uri.Host);
            _listener = new TcpListener(address, uri.Port);
            _listener.Start();
            _started = true;
        }

        public void Stop()
        {
            _started = false;
            if (_listener != null)
            {
                _listener.Stop();
                _listener = null;
            }
            for (int i = 0; i < _activeClients.Count; i++)
            {
                _activeClients[i].Close();
            }
            _activeClients.Clear();
        }

        public void Close()
        {
            Stop();
        }

        public void Dispose()
        {
            Stop();
        }

        public HttpListenerPrefixCollection Prefixes { get; }

        public HttpListener()
        {
            Prefixes = new HttpListenerPrefixCollection();
        }

        public int Port
        {
            get
            {
                if (_listener == null)
                {
                    return 0;
                }

                return ((IPEndPoint)_listener.LocalEndpoint).Port;
            }
        }

        public void AddPrefix(string prefix)
        {
            Prefixes.Add(prefix);
        }

        public Task<HttpListenerContext> GetContextAsync()
        {
            return GetContextAsync(CancellationToken.None);
        }

        public async Task<HttpListenerContext> GetContextAsync(CancellationToken cancellationToken)
        {
            if (!_started || _listener == null)
            {
                throw new InvalidOperationException("The listener has not been started.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            TcpListener listener = _listener;
            TcpClient client = await listener.AcceptTcpClientAsync(cancellationToken);
            bool transferred = false;
            try
            {
                if (!_started || _listener != listener)
                {
                    throw new HttpListenerException("The listener was stopped.");
                }
                if (_activeClients.Count >= 64)
                {
                    throw new HttpListenerException("The listener connection limit was reached.");
                }
                _activeClients.Add(client);
                NetworkStream stream = client.GetStream();
                HttpListenerRequest request = await ReadRequestWithDeadline(stream, cancellationToken);
                if (!_started || _listener != listener)
                {
                    throw new HttpListenerException("The listener was stopped.");
                }
                HttpListenerContext context = new HttpListenerContext(this, client, stream, request);
                transferred = true;
                return context;
            }
            finally
            {
                if (!transferred)
                {
                    ReleaseClient(client);
                }
            }
        }

        internal void ReleaseClient(TcpClient client)
        {
            client.Close();
            _activeClients.Remove(client);
        }

        private static async Task<HttpListenerRequest> ReadRequestWithDeadline(Stream stream, CancellationToken cancellationToken)
        {
            var timeout = new CancellationTokenSource();
            CancellationTokenRegistration registration = default(CancellationTokenRegistration);
            try
            {
                timeout.CancelAfter(30000);
                if (cancellationToken.CanBeCanceled)
                {
                    registration = cancellationToken.Register(timeout.Cancel);
                }
                return await ReadRequest(stream, timeout.Token);
            }
            finally
            {
                registration.Dispose();
                timeout.Dispose();
            }
        }

        private static async Task<HttpListenerRequest> ReadRequest(Stream stream, CancellationToken cancellationToken)
        {
            MemoryStream memory = new MemoryStream();
            byte[] chunk = new byte[1024];
            int headerEnd = -1;
            while (headerEnd < 0)
            {
                int read = await stream.ReadAsync(chunk, 0, chunk.Length, cancellationToken);
                if (read <= 0)
                {
                    break;
                }

                memory.Write(chunk, 0, read);
                headerEnd = FindHeaderEnd(memory.ToArray());
                if (memory.ToArray().Length > 65536)
                {
                    throw new HttpListenerException("The request headers exceeded the size limit.");
                }
            }

            byte[] raw = memory.ToArray();
            if (headerEnd < 0)
            {
                throw new HttpListenerException("The request was malformed.");
            }

            string headerText = Encoding.UTF8.GetString(raw, 0, headerEnd);
            string[] lines = headerText.Split("\r\n");
            string[] parts = lines[0].Split(' ');
            if (parts.Length != 3 || !HttpHeaders.IsToken(parts[0]) || !parts[1].StartsWith("/") || !string.Equals(parts[2], "HTTP/1.1", StringComparison.Ordinal))
            {
                throw new HttpListenerException("The request line was malformed.");
            }

            HttpListenerRequest request = new HttpListenerRequest();
            request.HttpMethod = parts[0];
            request.RawUrl = parts[1];
            string host = null;
            int contentLength = -1;
            bool chunked = false;
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0)
                {
                    throw new HttpListenerException("A request header was malformed.");
                }

                string name = lines[i].Substring(0, colon);
                string value = lines[i].Substring(colon + 1).Trim();
                if (!HttpHeaders.IsToken(name) || !ValidHeaderValue(value))
                {
                    throw new HttpListenerException("A request header was malformed.");
                }
                request.AddHeader(name, value);
                if (string.Equals(name, "Host", StringComparison.OrdinalIgnoreCase))
                {
                    if (host != null || value.Length == 0)
                    {
                        throw new HttpListenerException("The request Host header was invalid.");
                    }
                    host = value;
                }
                if (string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    int parsed;
                    if (contentLength >= 0 || !int.TryParse(value, out parsed) || parsed < 0 || parsed > 1048576)
                    {
                        throw new HttpListenerException("The request Content-Length was invalid or excessive.");
                    }
                    contentLength = parsed;
                }

                if (string.Equals(name, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                {
                    if (chunked || !string.Equals(value, "chunked", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new HttpListenerException("The request transfer encoding was unsupported.");
                    }
                    chunked = true;
                }
            }

            if (host == null || host.IndexOf(' ') >= 0 || host.IndexOf('\t') >= 0 || host.IndexOf('/') >= 0 || host.IndexOf('@') >= 0)
            {
                throw new HttpListenerException("The request Host header was invalid.");
            }
            Uri url;
            if (!Uri.TryCreate("http://" + host + request.RawUrl, UriKind.Absolute, out url))
            {
                throw new HttpListenerException("The request URI was invalid.");
            }
            request.Url = url;

            if (chunked && contentLength >= 0)
            {
                throw new HttpListenerException("The request framing was ambiguous.");
            }

            int bodyStart = headerEnd + 4;
            MemoryStream body = new MemoryStream();
            int already = raw.Length - bodyStart;
            if (!chunked)
            {
                contentLength = Math.Max(contentLength, 0);
                already = Math.Min(already, contentLength);
            }
            if (already > 0)
            {
                body.Write(raw, bodyStart, already);
            }

            if (chunked)
            {
                byte[] chunkedBody = await ReadChunkedBody(stream, body, chunk, cancellationToken);
                request.SetBody(chunkedBody);
                return request;
            }

            while (already < contentLength)
            {
                int read = await stream.ReadAsync(chunk, 0, Math.Min(chunk.Length, contentLength - already), cancellationToken);
                if (read <= 0)
                {
                    throw new HttpListenerException("The request body was truncated.");
                }

                body.Write(chunk, 0, read);
                already += read;
            }

            request.SetBody(body.ToArray());
            return request;
        }

        internal static bool ValidHeaderValue(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                if ((value[i] < 32 && value[i] != '\t') || value[i] == 127)
                {
                    return false;
                }
            }
            return true;
        }

        private static async Task<byte[]> ReadChunkedBody(Stream stream, MemoryStream already, byte[] chunk, CancellationToken cancellationToken)
        {
            MemoryStream decoded = new MemoryStream();
            byte[] pending = already.ToArray();
            int index = 0;
            while (true)
            {
                while (IndexOfCrlf(pending, index) < 0)
                {
                    int read = await stream.ReadAsync(chunk, 0, chunk.Length, cancellationToken);
                    if (read <= 0)
                    {
                        throw new HttpListenerException("The chunked request body was truncated.");
                    }

                    pending = Concat(pending, chunk, read);
                    if (pending.Length > 1048576)
                    {
                        throw new HttpListenerException("The request body exceeded the size limit.");
                    }
                }

                int lineEnd = IndexOfCrlf(pending, index);
                string sizeText = Encoding.UTF8.GetString(pending, index, lineEnd - index);
                int semi = sizeText.IndexOf(';');
                if (semi >= 0)
                {
                    sizeText = sizeText.Substring(0, semi);
                }

                int size = ParseHex(sizeText.Trim());
                index = lineEnd + 2;
                if (size == 0)
                {
                    while (true)
                    {
                        lineEnd = IndexOfCrlf(pending, index);
                        if (lineEnd == index)
                        {
                            break;
                        }
                        if (lineEnd >= 0)
                        {
                            index = lineEnd + 2;
                            continue;
                        }
                        int read = await stream.ReadAsync(chunk, 0, chunk.Length, cancellationToken);
                        if (read <= 0 || pending.Length > 1048576 - read)
                        {
                            throw new HttpListenerException("The chunked request trailers were truncated or excessive.");
                        }
                        pending = Concat(pending, chunk, read);
                    }
                    return decoded.ToArray();
                }

                if (size > 1048576 - index - 2)
                {
                    throw new HttpListenerException("The request body exceeded the size limit.");
                }
                while (pending.Length < index + size + 2)
                {
                    int read = await stream.ReadAsync(chunk, 0, chunk.Length, cancellationToken);
                    if (read <= 0)
                    {
                        throw new HttpListenerException("The chunked request body was truncated.");
                    }

                    if (pending.Length > 1048576 - read)
                    {
                        throw new HttpListenerException("The request body exceeded the size limit.");
                    }
                    pending = Concat(pending, chunk, read);
                }

                if (pending[index + size] != 13 || pending[index + size + 1] != 10)
                {
                    throw new HttpListenerException("The chunked request was malformed.");
                }
                decoded.Write(pending, index, size);
                index = index + size + 2;
                if (decoded.ToArray().Length > 1048576)
                {
                    throw new HttpListenerException("The request body exceeded the size limit.");
                }
            }
        }

        private static byte[] Concat(byte[] pending, byte[] chunk, int count)
        {
            byte[] next = new byte[pending.Length + count];
            for (int i = 0; i < pending.Length; i++)
            {
                next[i] = pending[i];
            }

            for (int i = 0; i < count; i++)
            {
                next[pending.Length + i] = chunk[i];
            }

            return next;
        }

        private static int IndexOfCrlf(byte[] raw, int start)
        {
            for (int i = start; i + 1 < raw.Length; i++)
            {
                if (raw[i] == 13 && raw[i + 1] == 10)
                {
                    return i;
                }
            }

            return -1;
        }

        private static int ParseHex(string text)
        {
            if (text.Length == 0)
            {
                throw new HttpListenerException("A chunk size was malformed.");
            }
            int value = 0;
            for (int i = 0; i < text.Length; i++)
            {
                int hex = HexValue(text[i]);
                if (hex < 0 || value > (int.MaxValue - hex) / 16)
                {
                    throw new HttpListenerException("A chunk size was malformed.");
                }

                value = (value << 4) + hex;
            }

            return value;
        }

        private static int HexValue(char c)
        {
            if (c >= '0' && c <= '9')
            {
                return c - '0';
            }

            if (c >= 'a' && c <= 'f')
            {
                return c - 'a' + 10;
            }

            if (c >= 'A' && c <= 'F')
            {
                return c - 'A' + 10;
            }

            return -1;
        }

        private static int FindHeaderEnd(byte[] raw)
        {
            for (int i = 0; i + 3 < raw.Length; i++)
            {
                if (raw[i] == 13 && raw[i + 1] == 10 && raw[i + 2] == 13 && raw[i + 3] == 10)
                {
                    return i;
                }
            }

            return -1;
        }
    }

    public class HttpListenerPrefixCollection
    {
        private string _prefix;

        internal string Prefix => _prefix;

        public void Add(string uriPrefix)
        {
            if (uriPrefix == null)
            {
                throw new ArgumentNullException("uriPrefix");
            }

            _prefix = uriPrefix;
        }

        public int Count => _prefix == null ? 0 : 1;
    }

    public class HttpListenerContext
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;

        internal HttpListenerContext(HttpListener listener, TcpClient client, NetworkStream stream, HttpListenerRequest request)
        {
            _client = client;
            _stream = stream;
            Request = request;
            Response = new HttpListenerResponse(listener, stream, client);
        }

        public HttpListenerRequest Request { get; }

        public HttpListenerResponse Response { get; }
    }

    public class HttpListenerRequest
    {
        private readonly List<string> _headerNames = new List<string>();
        private readonly List<string> _headerValues = new List<string>();
        private byte[] _body = new byte[0];

        public string HttpMethod { get; internal set; }

        public string RawUrl { get; internal set; }

        public Uri Url { get; internal set; }

        public Stream InputStream => new MemoryStream(_body);

        public long ContentLength64 => _body.Length;

        internal void AddHeader(string name, string value)
        {
            _headerNames.Add(name);
            _headerValues.Add(value);
        }

        internal void SetBody(byte[] body)
        {
            _body = body;
        }

        public string GetHeader(string name)
        {
            for (int i = 0; i < _headerNames.Count; i++)
            {
                if (string.Equals(_headerNames[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return _headerValues[i];
                }
            }

            return null;
        }
    }

    public class HttpListenerResponse : IDisposable
    {
        private readonly Stream _stream;
        private readonly TcpClient _client;
        private readonly HttpListener _listener;
        private readonly MemoryStream _body = new MemoryStream();
        private bool _closed;

        internal HttpListenerResponse(HttpListener listener, Stream stream, TcpClient client)
        {
            _listener = listener;
            _stream = stream;
            _client = client;
            StatusCode = 200;
        }

        public int StatusCode { get; set; }

        public string ContentType { get; set; }

        public string RedirectLocation { get; set; }

        public bool SendChunked { get; set; }

        public Stream OutputStream => _body;

        public void Close()
        {
            CloseAsync().GetAwaiter().GetResult();
        }

        private async Task CloseAsync()
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            try
            {
                await WriteResponse();
            }
            finally
            {
                _listener.ReleaseClient(_client);
            }
        }

        private async Task WriteResponse()
        {
            if (StatusCode < 100 || StatusCode > 599 || (ContentType != null && !HttpListener.ValidHeaderValue(ContentType)) || (RedirectLocation != null && !HttpListener.ValidHeaderValue(RedirectLocation)))
            {
                throw new HttpListenerException("The response status or headers were invalid.");
            }
            byte[] body = _body.ToArray();
            if (StatusCode == 204 || StatusCode == 304)
            {
                body = new byte[0];
                SendChunked = false;
            }
            var builder = new StringBuilder();
            builder.Append("HTTP/1.1 ");
            builder.Append(StatusCode.ToString());
            builder.Append(' ');
            builder.Append(Reason(StatusCode));
            if (SendChunked)
            {
                builder.Append("\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n");
            }
            else
            {
                builder.Append("\r\nContent-Length: ");
                builder.Append(body.Length.ToString());
                builder.Append("\r\nConnection: close\r\n");
            }

            if (ContentType != null)
            {
                builder.Append("Content-Type: ");
                builder.Append(ContentType);
                builder.Append("\r\n");
            }

            if (RedirectLocation != null)
            {
                builder.Append("Location: ");
                builder.Append(RedirectLocation);
                builder.Append("\r\n");
            }

            builder.Append("\r\n");
            byte[] header = Encoding.UTF8.GetBytes(builder.ToString());
            await _stream.WriteAsync(header, 0, header.Length);
            if (SendChunked)
            {
                await WriteChunk(body);
            }
            else if (body.Length > 0)
            {
                await _stream.WriteAsync(body, 0, body.Length);
            }

            await _stream.FlushAsync();
        }

        public void Dispose()
        {
            Close();
        }

        private static string Reason(int status)
        {
            if (status == 200)
            {
                return "OK";
            }

            if (status == 201)
            {
                return "Created";
            }

            if (status == 204)
            {
                return "No Content";
            }

            if (status == 301)
            {
                return "Moved Permanently";
            }

            if (status == 302)
            {
                return "Found";
            }

            if (status == 303)
            {
                return "See Other";
            }

            if (status == 307)
            {
                return "Temporary Redirect";
            }

            if (status == 400)
            {
                return "Bad Request";
            }

            if (status == 404)
            {
                return "Not Found";
            }

            return "OK";
        }

        private async Task WriteChunk(byte[] body)
        {
            if (body.Length > 0)
            {
                byte[] size = Encoding.UTF8.GetBytes(ToHex(body.Length) + "\r\n");
                await _stream.WriteAsync(size, 0, size.Length);
                await _stream.WriteAsync(body, 0, body.Length);
                byte[] crlf = new byte[2];
                crlf[0] = 13;
                crlf[1] = 10;
                await _stream.WriteAsync(crlf, 0, 2);
            }

            byte[] end = Encoding.UTF8.GetBytes("0\r\n\r\n");
            await _stream.WriteAsync(end, 0, end.Length);
        }

        private static string ToHex(int value)
        {
            if (value == 0)
            {
                return "0";
            }

            string text = "";
            while (value > 0)
            {
                int hex = value & 15;
                char digit = (char)(hex < 10 ? '0' + hex : 'a' + (hex - 10));
                text = digit + text;
                value = value >> 4;
            }

            return text;
        }
    }

    public class HttpListenerException : Exception
    {
        public HttpListenerException() : base("An HTTP listener error occurred.")
        {
        }

        public HttpListenerException(string message) : base(message)
        {
        }
    }
}
