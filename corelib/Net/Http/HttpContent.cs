using System.IO;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Http
{
    public abstract class HttpContent : IDisposable
    {
        private readonly HttpContentHeaders _headers = new HttpContentHeaders();
        private byte[] _buffer;

        public HttpContentHeaders Headers => _headers;

        public Task<string> ReadAsStringAsync()
        {
            return ReadAsStringAsync(CancellationToken.None);
        }

        public async Task<string> ReadAsStringAsync(CancellationToken cancellationToken)
        {
            byte[] bytes = await ReadAsByteArrayAsync(cancellationToken);
            return Encoding.UTF8.GetString(bytes);
        }

        public Task<byte[]> ReadAsByteArrayAsync()
        {
            return ReadAsByteArrayAsync(CancellationToken.None);
        }

        public Task<byte[]> ReadAsByteArrayAsync(CancellationToken cancellationToken)
        {
            return ReadBytesAsync(int.MaxValue, cancellationToken);
        }

        internal async Task<byte[]> ReadBytesAsync(int limit, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long? declaredLength = Headers.ContentLength;
            if (declaredLength.HasValue && declaredLength.Value > limit)
            {
                throw new HttpRequestException("The request content exceeded the size limit.");
            }
            if (_buffer != null)
            {
                if (_buffer.Length > limit)
                {
                    throw new HttpRequestException("The request content exceeded the size limit.");
                }
                return _buffer;
            }

            Stream stream = await ReadAsStreamAsync(cancellationToken);
            MemoryStream memory = new MemoryStream();
            byte[] chunk = new byte[4096];
            int total = 0;
            while (true)
            {
                int read = await stream.ReadAsync(chunk, 0, chunk.Length, cancellationToken);
                if (read == 0)
                {
                    break;
                }

                if (read > limit - total)
                {
                    throw new HttpRequestException("The request content exceeded the size limit.");
                }
                total += read;

                memory.Write(chunk, 0, read);
            }

            _buffer = memory.ToArray();
            return _buffer;
        }

        public Task<Stream> ReadAsStreamAsync()
        {
            return ReadAsStreamAsync(CancellationToken.None);
        }

        public virtual Task<Stream> ReadAsStreamAsync(CancellationToken cancellationToken)
        {
            Task<Stream> task = new Task<Stream>();
            task.SetResult(new MemoryStream(Serialize()));
            return task;
        }

        internal byte[] Serialize()
        {
            if (_buffer != null)
            {
                return _buffer;
            }

            _buffer = CreateBytes();
            return _buffer;
        }

        internal void SetBuffer(byte[] buffer)
        {
            _buffer = buffer;
            Headers.ContentLength = buffer == null ? 0 : buffer.Length;
        }

        protected abstract byte[] CreateBytes();

        public void Dispose()
        {
        }
    }

    public class ByteArrayContent : HttpContent
    {
        private readonly byte[] _content;

        public ByteArrayContent(byte[] content)
        {
            if (content == null)
            {
                throw new ArgumentNullException("content");
            }

            _content = content;
            Headers.ContentLength = content.Length;
        }

        protected override byte[] CreateBytes() => _content;
    }

    public class StringContent : ByteArrayContent
    {
        public StringContent(string content)
            : this(content, Encoding.UTF8, "text/plain")
        {
        }

        public StringContent(string content, Encoding encoding, string mediaType)
            : base(Encode(content, encoding))
        {
            if (mediaType != null)
            {
                Headers.ContentType = mediaType + "; charset=utf-8";
            }
        }

        private static byte[] Encode(string content, Encoding encoding)
        {
            if (content == null)
            {
                throw new ArgumentNullException("content");
            }

            Encoding used = encoding == null ? Encoding.UTF8 : encoding;
            return used.GetBytes(content);
        }
    }

    public class StreamContent : HttpContent
    {
        private readonly Stream _stream;

        public StreamContent(Stream stream)
        {
            if (stream == null)
            {
                throw new ArgumentNullException("stream");
            }

            _stream = stream;
        }

        public override Task<Stream> ReadAsStreamAsync(CancellationToken cancellationToken)
        {
            Task<Stream> task = new Task<Stream>();
            task.SetResult(_stream);
            return task;
        }

        protected override byte[] CreateBytes()
        {
            MemoryStream memory = new MemoryStream();
            byte[] chunk = new byte[4096];
            while (true)
            {
                int read = _stream.Read(chunk, 0, chunk.Length);
                if (read == 0)
                {
                    break;
                }

                memory.Write(chunk, 0, read);
            }

            return memory.ToArray();
        }
    }
}
