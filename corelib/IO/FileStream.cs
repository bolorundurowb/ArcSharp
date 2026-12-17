namespace System.IO
{
    public class FileStream : Stream
    {
        private long _handle;
        private readonly string _path;
        private readonly bool _canRead;
        private readonly bool _canWrite;
        private bool _disposed;

        public FileStream(string path, FileMode mode)
            : this(path, mode, mode == FileMode.Append ? FileAccess.Write : FileAccess.ReadWrite)
        {
        }

        public FileStream(string path, FileMode mode, FileAccess access)
        {
            if (path == null)
            {
                throw new ArgumentNullException("path");
            }

            if (path.Length == 0)
            {
                throw new ArgumentException("Path cannot be empty.");
            }

            _path = path;
            _canRead = access == FileAccess.Read || access == FileAccess.ReadWrite;
            _canWrite = access == FileAccess.Write || access == FileAccess.ReadWrite;
            _handle = NativeIO.Open(path, (int)mode, (int)access);
            if (_handle < 0)
            {
                NativeIO.ThrowForError(NativeIO.LastError(), path);
            }
        }

        ~FileStream()
        {
            if (_handle >= 0)
            {
                NativeIO.Close(_handle);
                _handle = -1;
            }
        }

        public override bool CanRead => !_disposed && _canRead;

        public override bool CanWrite => !_disposed && _canWrite;

        public override bool CanSeek => !_disposed;

        public override long Length
        {
            get
            {
                EnsureNotDisposed();
                long len = NativeIO.Length(_handle);
                if (len < 0)
                {
                    NativeIO.ThrowForError(NativeIO.LastError(), _path);
                }

                return len;
            }
        }

        public override long Position
        {
            get
            {
                EnsureNotDisposed();
                long pos = NativeIO.Seek(_handle, 0, (int)SeekOrigin.Current);
                if (pos < 0)
                {
                    NativeIO.ThrowForError(NativeIO.LastError(), _path);
                }

                return pos;
            }
            set
            {
                Seek(value, SeekOrigin.Begin);
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            EnsureNotDisposed();
            if (!_canRead)
            {
                throw new NotSupportedException("Stream does not support reading.");
            }

            ValidateBuffer(buffer, offset, count);
            if (count == 0)
            {
                return 0;
            }

            int n = NativeIO.Read(_handle, buffer, offset, count);
            if (n < 0)
            {
                NativeIO.ThrowForError(NativeIO.LastError(), _path);
            }

            return n;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            EnsureNotDisposed();
            if (!_canWrite)
            {
                throw new NotSupportedException("Stream does not support writing.");
            }

            ValidateBuffer(buffer, offset, count);
            if (count == 0)
            {
                return;
            }

            int rc = NativeIO.Write(_handle, buffer, offset, count);
            if (rc < 0)
            {
                NativeIO.ThrowForError(NativeIO.LastError(), _path);
            }
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            EnsureNotDisposed();
            long pos = NativeIO.Seek(_handle, offset, (int)origin);
            if (pos < 0)
            {
                NativeIO.ThrowForError(NativeIO.LastError(), _path);
            }

            return pos;
        }

        public override void Flush()
        {
            EnsureNotDisposed();
        }

        public override void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                if (_handle >= 0)
                {
                    NativeIO.Close(_handle);
                    _handle = -1;
                }

                GC.SuppressFinalize(this);
            }
        }

        private void EnsureNotDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("FileStream");
            }
        }

        private static void ValidateBuffer(byte[] buffer, int offset, int count)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException("buffer");
            }

            if (offset < 0 || count < 0 || offset > buffer.Length - count)
            {
                throw new ArgumentOutOfRangeException("offset");
            }
        }
    }
}
