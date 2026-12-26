namespace System.IO
{
    public class MemoryStream : Stream
    {
        private byte[] _buffer;
        private int _length;
        private int _position;
        private bool _writable;
        private bool _disposed;

        public MemoryStream()
        {
            _buffer = new byte[256];
            _length = 0;
            _position = 0;
            _writable = true;
            _disposed = false;
        }

        public MemoryStream(byte[] buffer)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException("buffer");
            }

            _buffer = buffer;
            _length = buffer.Length;
            _position = 0;
            _writable = false;
            _disposed = false;
        }

        public override bool CanRead => !_disposed;

        public override bool CanWrite => !_disposed && _writable;

        public override bool CanSeek => !_disposed;

        public override long Length
        {
            get
            {
                EnsureOpen();
                return _length;
            }
        }

        public override long Position
        {
            get
            {
                EnsureOpen();
                return _position;
            }
            set
            {
                EnsureOpen();
                if (value < 0)
                {
                    throw new ArgumentOutOfRangeException("Position cannot be negative.");
                }

                _position = (int)value;
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            EnsureOpen();
            if (buffer == null)
            {
                throw new ArgumentNullException("buffer");
            }

            int available = _length - _position;
            if (available <= 0 || count <= 0)
            {
                return 0;
            }

            int n = count < available ? count : available;
            for (int i = 0; i < n; i++)
            {
                buffer[offset + i] = _buffer[_position + i];
            }

            _position = _position + n;
            return n;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            EnsureOpen();
            if (!_writable)
            {
                throw new InvalidOperationException("MemoryStream is not writable.");
            }

            if (buffer == null)
            {
                throw new ArgumentNullException("buffer");
            }

            int required = _position + count;
            if (required > _buffer.Length)
            {
                int nextCap = _buffer.Length * 2;
                while (nextCap < required)
                {
                    nextCap = nextCap * 2;
                }

                var grown = new byte[nextCap];
                for (int i = 0; i < _length; i++)
                {
                    grown[i] = _buffer[i];
                }

                _buffer = grown;
            }

            for (int i = 0; i < count; i++)
            {
                _buffer[_position + i] = buffer[offset + i];
            }

            _position = required;
            if (_position > _length)
            {
                _length = _position;
            }
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            EnsureOpen();
            long target;
            if (origin == SeekOrigin.Begin)
            {
                target = offset;
            }
            else if (origin == SeekOrigin.Current)
            {
                target = _position + offset;
            }
            else if (origin == SeekOrigin.End)
            {
                target = _length + offset;
            }
            else
            {
                throw new ArgumentOutOfRangeException("origin");
            }
            if (target < 0)
            {
                throw new IOException("Attempted to seek before the beginning of the stream.");
            }

            _position = (int)target;
            return _position;
        }

        public override void Flush()
        {
            EnsureOpen();
        }

        public override void SetLength(long value)
        {
            EnsureOpen();
            if (!_writable)
            {
                throw new NotSupportedException("MemoryStream is not writable.");
            }

            if (value < 0 || value > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException("value");
            }

            int length = (int)value;
            if (length > _buffer.Length)
            {
                var grown = new byte[length];
                for (int i = 0; i < _length; i++)
                {
                    grown[i] = _buffer[i];
                }

                _buffer = grown;
            }
            else
            {
                for (int i = length; i < _length; i++)
                {
                    _buffer[i] = 0;
                }
            }

            _length = length;
            if (_position > _length)
            {
                _position = _length;
            }
        }

        public byte[] ToArray()
        {
            var copy = new byte[_length];
            for (int i = 0; i < _length; i++)
            {
                copy[i] = _buffer[i];
            }

            return copy;
        }

        public override void Dispose()
        {
            _disposed = true;
        }

        private void EnsureOpen()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("MemoryStream");
            }
        }
    }
}
