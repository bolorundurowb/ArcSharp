using System.IO;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Http
{
    public class HttpMethod
    {
        public static HttpMethod Get => new HttpMethod("GET");
        public static HttpMethod Post => new HttpMethod("POST");
        public static HttpMethod Put => new HttpMethod("PUT");
        public static HttpMethod Delete => new HttpMethod("DELETE");

        public HttpMethod(string method)
        {
            if (method == null)
            {
                throw new ArgumentNullException("method");
            }

            Method = method;
        }

        public string Method { get; }

        public override string ToString() => Method;
    }

    public enum HttpStatusCode
    {
        Continue = 100,
        OK = 200,
        Created = 201,
        NoContent = 204,
        MovedPermanently = 301,
        Found = 302,
        SeeOther = 303,
        TemporaryRedirect = 307,
        BadRequest = 400,
        NotFound = 404,
        InternalServerError = 500
    }

    public class HttpRequestMessage : IDisposable
    {
        public HttpRequestMessage()
            : this(HttpMethod.Get, (Uri)null)
        {
        }

        public HttpRequestMessage(HttpMethod method, string requestUri)
            : this(method, requestUri == null ? null : new Uri(requestUri))
        {
        }

        public HttpRequestMessage(HttpMethod method, Uri requestUri)
        {
            Method = method ?? HttpMethod.Get;
            RequestUri = requestUri;
        }

        public HttpMethod Method { get; set; }

        public Uri RequestUri { get; set; }

        public HttpContent Content { get; set; }

        public HttpRequestHeaders Headers { get; } = new HttpRequestHeaders();

        public void Dispose()
        {
        }
    }

    public class HttpResponseMessage : IDisposable
    {
        public HttpStatusCode StatusCode { get; set; }

        public bool IsSuccessStatusCode => (int)StatusCode >= 200 && (int)StatusCode <= 299;

        public HttpContent Content { get; set; }

        public HttpResponseHeaders Headers { get; } = new HttpResponseHeaders();

        public HttpRequestMessage RequestMessage { get; set; }

        public HttpResponseMessage EnsureSuccessStatusCode()
        {
            if (!IsSuccessStatusCode)
            {
                throw new HttpRequestException("Response status code does not indicate success: " + (int)StatusCode + ".");
            }

            return this;
        }

        public void Dispose()
        {
        }
    }

    public class HttpRequestException : Exception
    {
        public HttpRequestException() : base("An error occurred while sending the request.")
        {
        }

        public HttpRequestException(string message) : base(message)
        {
        }
    }

    public class HttpClient : IDisposable
    {
        public Uri BaseAddress { get; set; }

        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(100);

        public int MaxResponseContentBufferSize { get; set; } = 1048576;

        public bool AllowAutoRedirect { get; set; } = true;

        public int MaxAutomaticRedirections { get; set; } = 5;

        public Task<string> GetStringAsync(string requestUri)
        {
            return GetStringAsync(MakeUri(requestUri));
        }

        public async Task<string> GetStringAsync(Uri requestUri)
        {
            HttpResponseMessage response = await GetAsync(requestUri);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }

        public Task<HttpResponseMessage> GetAsync(string requestUri)
        {
            return SendAsync(new HttpRequestMessage(HttpMethod.Get, MakeUri(requestUri)));
        }

        public Task<HttpResponseMessage> GetAsync(Uri requestUri)
        {
            return SendAsync(new HttpRequestMessage(HttpMethod.Get, requestUri));
        }

        public Task<HttpResponseMessage> PostAsync(string requestUri, HttpContent content)
        {
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, MakeUri(requestUri));
            request.Content = content;
            return SendAsync(request);
        }

        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            return SendAsync(request, CancellationToken.None);
        }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request == null)
            {
                throw new ArgumentNullException("request");
            }

            if (request.RequestUri == null)
            {
                throw new InvalidOperationException("The request URI has not been set.");
            }

            Uri uri = request.RequestUri;
            if (!uri.IsAbsoluteUri)
            {
                if (BaseAddress == null)
                {
                    throw new InvalidOperationException("An invalid request URI was provided.");
                }

                uri = new Uri(BaseAddress, uri.OriginalString);
            }

            CancellationTokenSource timeout = null;
            CancellationTokenRegistration registration = default(CancellationTokenRegistration);
            CancellationToken token = cancellationToken;
            if (Timeout.TotalMilliseconds > 0 && Timeout.TotalMilliseconds <= int.MaxValue)
            {
                timeout = new CancellationTokenSource();
                timeout.CancelAfter((int)Timeout.TotalMilliseconds);
                token = timeout.Token;
                if (cancellationToken.CanBeCanceled)
                {
                    registration = cancellationToken.Register(timeout.Cancel);
                }
            }

            int redirects = 0;
            try
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    HttpResponseMessage response = await SendOnce(request, uri, token);
                    int code = (int)response.StatusCode;
                    if (!AllowAutoRedirect || redirects >= MaxAutomaticRedirections || (code != 301 && code != 302 && code != 303 && code != 307))
                    {
                        return response;
                    }

                    string location = response.Headers.Get("Location");
                    if (location == null)
                    {
                        return response;
                    }

                    uri = new Uri(uri, location);
                    request = new HttpRequestMessage(code == 303 ? HttpMethod.Get : request.Method, uri);
                    redirects++;
                }
            }
            finally
            {
                registration.Dispose();
                if (timeout != null)
                {
                    timeout.Dispose();
                }
            }
        }

        public void Dispose()
        {
        }

        private Uri MakeUri(string requestUri)
        {
            if (requestUri == null)
            {
                throw new ArgumentNullException("requestUri");
            }

            return new Uri(requestUri, UriKind.RelativeOrAbsolute);
        }

        private async Task<HttpResponseMessage> SendOnce(HttpRequestMessage request, Uri uri, CancellationToken cancellationToken)
        {
            if (!string.Equals(uri.Scheme, "http", StringComparison.Ordinal) && !string.Equals(uri.Scheme, "https", StringComparison.Ordinal))
            {
                throw new NotSupportedException("Only HTTP and HTTPS are supported.");
            }

            TcpClient client = new TcpClient();
            SslStream ssl = null;
            try
            {
                await client.ConnectAsync(uri.Host, uri.Port, cancellationToken);
                NetworkStream stream = client.GetStream();
                Stream transport = stream;
                if (string.Equals(uri.Scheme, "https", StringComparison.Ordinal))
                {
                    ssl = new SslStream(stream, true);
                    await ssl.AuthenticateAsClientAsync(uri.Host, cancellationToken);
                    transport = ssl;
                }

                byte[] payload = BuildRequest(request, uri);
                await transport.WriteAsync(payload, 0, payload.Length, cancellationToken);
                HttpResponseMessage response = await ReadResponse(transport, cancellationToken);
                response.RequestMessage = request;
                return response;
            }
            finally
            {
                if (ssl != null)
                {
                    ssl.Dispose();
                }

                client.Close();
            }
        }

        private static byte[] BuildRequest(HttpRequestMessage request, Uri uri)
        {
            var builder = new StringBuilder();
            builder.Append(request.Method.Method);
            builder.Append(' ');
            builder.Append(uri.PathAndQuery);
            builder.Append(" HTTP/1.1\r\nHost: ");
            builder.Append(uri.Host);
            if (!uri.IsDefaultPort)
            {
                builder.Append(':');
                builder.Append(uri.Port.ToString());
            }

            builder.Append("\r\nConnection: close\r\n");
            byte[] body = request.Content == null ? null : request.Content.Serialize();
            if (body != null)
            {
                builder.Append("Content-Length: ");
                builder.Append(body.Length.ToString());
                builder.Append("\r\n");
                if (request.Content.Headers.ContentType != null)
                {
                    builder.Append("Content-Type: ");
                    builder.Append(request.Content.Headers.ContentType);
                    builder.Append("\r\n");
                }
            }

            for (int i = 0; i < request.Headers.Count; i++)
            {
                builder.Append(request.Headers.NameAt(i));
                builder.Append(": ");
                builder.Append(request.Headers.ValueAt(i));
                builder.Append("\r\n");
            }

            builder.Append("\r\n");
            byte[] header = Encoding.UTF8.GetBytes(builder.ToString());
            if (body == null || body.Length == 0)
            {
                return header;
            }

            byte[] all = new byte[header.Length + body.Length];
            for (int i = 0; i < header.Length; i++)
            {
                all[i] = header[i];
            }

            for (int i = 0; i < body.Length; i++)
            {
                all[header.Length + i] = body[i];
            }

            return all;
        }

        private async Task<HttpResponseMessage> ReadResponse(Stream stream, CancellationToken cancellationToken)
        {
            byte[] raw = await ReadUntilCloseOrLength(stream, cancellationToken);
            string text = Encoding.UTF8.GetString(raw);
            int split = text.IndexOf("\r\n\r\n");
            if (split < 0)
            {
                throw new HttpRequestException("The response was malformed.");
            }

            string headerText = text.Substring(0, split);
            string[] lines = headerText.Split("\r\n");
            if (lines.Length == 0 || lines[0].Length < 12)
            {
                throw new HttpRequestException("The response status line was malformed.");
            }

            int status = ParseStatus(lines[0]);
            HttpResponseMessage response = new HttpResponseMessage();
            response.StatusCode = (HttpStatusCode)status;
            int contentLength = -1;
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
                response.Headers.Add(name, value);
                if (string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    int parsed;
                    if (int.TryParse(value, out parsed))
                    {
                        contentLength = parsed;
                    }
                }

                if (string.Equals(name, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase) && value.Contains("chunked"))
                {
                    chunked = true;
                }
            }

            int bodyStart = split + 4;
            byte[] body;
            if (chunked)
            {
                body = DecodeChunked(raw, bodyStart);
            }
            else if (contentLength >= 0)
            {
                if (bodyStart + contentLength > raw.Length)
                {
                    contentLength = raw.Length - bodyStart;
                }

                body = Slice(raw, bodyStart, contentLength);
            }
            else
            {
                body = Slice(raw, bodyStart, raw.Length - bodyStart);
            }

            if (body.Length > MaxResponseContentBufferSize)
            {
                throw new HttpRequestException("The response exceeded the configured size limit.");
            }

            ByteArrayContent content = new ByteArrayContent(body);
            string contentType = response.Headers.Get("Content-Type");
            if (contentType != null)
            {
                content.Headers.ContentType = contentType;
            }

            response.Content = content;
            return response;
        }

        private static async Task<byte[]> ReadUntilCloseOrLength(Stream stream, CancellationToken cancellationToken)
        {
            MemoryStream memory = new MemoryStream();
            byte[] chunk = new byte[4096];
            int total = 0;
            while (true)
            {
                int read = await stream.ReadAsync(chunk, 0, chunk.Length, cancellationToken);
                if (read <= 0)
                {
                    break;
                }

                memory.Write(chunk, 0, read);
                total = total + read;
                if (total > 8 * 1024 * 1024)
                {
                    throw new HttpRequestException("The response exceeded the size limit.");
                }
            }

            return memory.ToArray();
        }

        private static int ParseStatus(string line)
        {
            int first = line.IndexOf(' ');
            if (first < 0 || first + 4 > line.Length)
            {
                throw new HttpRequestException("The response status line was malformed.");
            }

            int status;
            if (!int.TryParse(line.Substring(first + 1, 3), out status))
            {
                throw new HttpRequestException("The response status line was malformed.");
            }

            return status;
        }

        private static byte[] DecodeChunked(byte[] raw, int start)
        {
            MemoryStream memory = new MemoryStream();
            int index = start;
            while (index < raw.Length)
            {
                int lineEnd = IndexOfCrlf(raw, index);
                if (lineEnd < 0)
                {
                    break;
                }

                string sizeText = Encoding.UTF8.GetString(raw, index, lineEnd - index);
                int semi = sizeText.IndexOf(';');
                if (semi >= 0)
                {
                    sizeText = sizeText.Substring(0, semi);
                }

                int size = ParseHex(sizeText.Trim());
                index = lineEnd + 2;
                if (size == 0)
                {
                    break;
                }

                if (index + size > raw.Length)
                {
                    size = raw.Length - index;
                }

                memory.Write(raw, index, size);
                index = index + size + 2;
            }

            return memory.ToArray();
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
                    throw new HttpRequestException("A chunk size was malformed.");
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

        private static byte[] Slice(byte[] raw, int start, int count)
        {
            if (count < 0)
            {
                count = 0;
            }

            byte[] body = new byte[count];
            for (int i = 0; i < count; i++)
            {
                body[i] = raw[start + i];
            }

            return body;
        }
    }
}
