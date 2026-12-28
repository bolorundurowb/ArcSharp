using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net
{
    public class HttpListener : IDisposable
    {
        private TcpListener _listener;
        private bool _started;
        private string _prefix;

        public void Start()
        {
            string prefix = _prefix ?? Prefixes.Prefix;
            if (prefix == null)
            {
                throw new InvalidOperationException("A prefix must be added before starting the listener.");
            }

            Uri uri = new Uri(prefix);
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
            _prefix = prefix;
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
            TcpClient client = await _listener.AcceptTcpClientAsync(cancellationToken);
            NetworkStream stream = client.GetStream();
            HttpListenerRequest request = await ReadRequest(stream, cancellationToken);
            return new HttpListenerContext(client, stream, request);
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
            if (parts.Length < 2)
            {
                throw new HttpListenerException("The request line was malformed.");
            }

            HttpListenerRequest request = new HttpListenerRequest();
            request.HttpMethod = parts[0];
            request.RawUrl = parts[1];
            int contentLength = 0;
            bool chunked = false;
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0)
                {
                    continue;
                }

                string name = lines[i].Substring(0, colon).Trim();
                string value = lines[i].Substring(colon + 1).Trim();
                request.AddHeader(name, value);
                if (string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    int.TryParse(value, out contentLength);
                }

                if (string.Equals(name, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase) && value.Contains("chunked"))
                {
                    chunked = true;
                }
            }

            if (chunked && contentLength > 0)
            {
                throw new HttpListenerException("The request framing was ambiguous.");
            }

            int bodyStart = headerEnd + 4;
            MemoryStream body = new MemoryStream();
            int already = raw.Length - bodyStart;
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

            while (body.ToArray().Length < contentLength)
            {
                int read = await stream.ReadAsync(chunk, 0, chunk.Length, cancellationToken);
                if (read <= 0)
                {
                    break;
                }

                body.Write(chunk, 0, read);
            }

            request.SetBody(body.ToArray());
            return request;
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
                    return decoded.ToArray();
                }

                while (pending.Length < index + size + 2)
                {
                    int read = await stream.ReadAsync(chunk, 0, chunk.Length, cancellationToken);
                    if (read <= 0)
                    {
                        throw new HttpListenerException("The chunked request body was truncated.");
                    }

                    pending = Concat(pending, chunk, read);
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
            int value = 0;
            for (int i = 0; i < text.Length; i++)
            {
                int hex = HexValue(text[i]);
                if (hex < 0)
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

        internal HttpListenerContext(TcpClient client, NetworkStream stream, HttpListenerRequest request)
        {
            _client = client;
            _stream = stream;
            Request = request;
            Response = new HttpListenerResponse(stream, client);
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

        public Uri Url => new Uri("http://localhost" + (RawUrl.StartsWith("/") ? RawUrl : "/" + RawUrl));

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
        private readonly MemoryStream _body = new MemoryStream();
        private bool _closed;

        internal HttpListenerResponse(Stream stream, TcpClient client)
        {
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
            if (_closed)
            {
                return;
            }

            _closed = true;
            byte[] body = _body.ToArray();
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
            _stream.Write(header, 0, header.Length);
            if (SendChunked)
            {
                WriteChunk(body);
            }
            else if (body.Length > 0)
            {
                _stream.Write(body, 0, body.Length);
            }

            _stream.Flush();
            _client.Close();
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

        private void WriteChunk(byte[] body)
        {
            if (body.Length > 0)
            {
                byte[] size = Encoding.UTF8.GetBytes(ToHex(body.Length) + "\r\n");
                _stream.Write(size, 0, size.Length);
                _stream.Write(body, 0, body.Length);
                byte[] crlf = new byte[2];
                crlf[0] = 13;
                crlf[1] = 10;
                _stream.Write(crlf, 0, 2);
            }

            byte[] end = Encoding.UTF8.GetBytes("0\r\n\r\n");
            _stream.Write(end, 0, end.Length);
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
