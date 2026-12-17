using System.Text;

namespace System.IO
{
    public class StreamWriter : IDisposable
    {
        private readonly Stream _stream;
        private readonly Encoding _encoding;
        private readonly bool _leaveOpen;
        private readonly byte[] _buffer;
        private int _bufferPos;
        private bool _preambleWritten;
        private bool _disposed;

        public StreamWriter(string path)
            : this(path, false, Encoding.UTF8, 4096)
        {
        }

        public StreamWriter(string path, bool append)
            : this(path, append, Encoding.UTF8, 4096)
        {
        }

        public StreamWriter(string path, bool append, Encoding encoding)
            : this(path, append, encoding, 4096)
        {
        }

        public StreamWriter(string path, bool append, Encoding encoding, int bufferSize)
            : this(new FileStream(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write), encoding, false, bufferSize)
        {
        }

        public StreamWriter(Stream stream)
            : this(stream, Encoding.UTF8, false, 4096)
        {
        }

        public StreamWriter(Stream stream, Encoding encoding)
            : this(stream, encoding, false, 4096)
        {
        }

        public StreamWriter(Stream stream, Encoding encoding, bool leaveOpen, int bufferSize)
        {
            if (stream == null)
            {
                throw new ArgumentNullException("stream");
            }

            if (encoding == null)
            {
                throw new ArgumentNullException("encoding");
            }

            if (!stream.CanWrite)
            {
                throw new ArgumentException("Stream was not writable.");
            }

            if (bufferSize <= 0)
            {
                throw new ArgumentOutOfRangeException("bufferSize");
            }

            _stream = stream;
            _encoding = encoding;
            _leaveOpen = leaveOpen;
            _buffer = new byte[bufferSize < 16 ? 16 : bufferSize];
        }

        public bool AutoFlush { get; set; }

        public void Write(char value)
        {
            Write(value.ToString());
        }

        public void Write(string value)
        {
            EnsureNotDisposed();
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            EnsurePreamble();
            byte[] encoded = _encoding.GetBytes(value);
            WriteBytes(encoded);
            if (AutoFlush)
            {
                Flush();
            }
        }

        public void WriteLine()
        {
            Write(Environment.NewLine);
        }

        public void WriteLine(string value)
        {
            Write(value);
            Write(Environment.NewLine);
        }

        public void Flush()
        {
            EnsureNotDisposed();
            FlushBuffer();
            _stream.Flush();
        }

        public void Close()
        {
            Dispose();
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                try
                {
                    FlushBuffer();
                    _stream.Flush();
                }
                finally
                {
                    _disposed = true;
                    if (!_leaveOpen)
                    {
                        _stream.Dispose();
                    }
                }
            }
        }

        private void EnsurePreamble()
        {
            if (_preambleWritten)
            {
                return;
            }

            _preambleWritten = true;
            if (_encoding is UTF8Encoding utf8 && utf8.EmitBom)
            {
                byte[] bom = new byte[3];
                bom[0] = 0xEF;
                bom[1] = 0xBB;
                bom[2] = 0xBF;
                WriteBytes(bom);
            }
        }

        private void WriteBytes(byte[] data)
        {
            int offset = 0;
            int remaining = data.Length;
            while (remaining > 0)
            {
                int space = _buffer.Length - _bufferPos;
                if (space == 0)
                {
                    FlushBuffer();
                    space = _buffer.Length;
                }

                int chunk = remaining < space ? remaining : space;
                for (int i = 0; i < chunk; i++)
                {
                    _buffer[_bufferPos + i] = data[offset + i];
                }

                _bufferPos += chunk;
                offset += chunk;
                remaining -= chunk;
            }
        }

        private void FlushBuffer()
        {
            if (_bufferPos > 0)
            {
                _stream.Write(_buffer, 0, _bufferPos);
                _bufferPos = 0;
            }
        }

        private void EnsureNotDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("StreamWriter");
            }
        }
    }
}
