using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO
{
    public class FileStream : Stream
    {
        private long _handle = -1;
        private readonly string _path;
        private readonly bool _canRead;
        private readonly bool _canWrite;
        private bool _disposed;
        internal bool Busy;
        private long _pendingId;
        private Task _disposeTask;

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

        internal long Handle => _handle;

        public override bool CanRead => !_disposed && _canRead;

        public override bool CanWrite => !_disposed && _canWrite;

        public override bool CanSeek => !_disposed;

        public override long Length
        {
            get
            {
                BeginSync();
                try
                {
                    long len = NativeIO.Length(_handle);
                    if (len < 0)
                    {
                        NativeIO.ThrowForError(NativeIO.LastError(), _path);
                    }

                    return len;
                }
                finally
                {
                    EndSync();
                }
            }
        }

        public override long Position
        {
            get
            {
                BeginSync();
                try
                {
                    long pos = NativeIO.Seek(_handle, 0, (int)SeekOrigin.Current);
                    if (pos < 0)
                    {
                        NativeIO.ThrowForError(NativeIO.LastError(), _path);
                    }

                    return pos;
                }
                finally
                {
                    EndSync();
                }
            }
            set
            {
                Seek(value, SeekOrigin.Begin);
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            BeginSync();
            try
            {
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
            finally
            {
                EndSync();
            }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            BeginSync();
            try
            {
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
            finally
            {
                EndSync();
            }
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            BeginSync();
            try
            {
                long pos = NativeIO.Seek(_handle, offset, (int)origin);
                if (pos < 0)
                {
                    NativeIO.ThrowForError(NativeIO.LastError(), _path);
                }

                return pos;
            }
            finally
            {
                EndSync();
            }
        }

        public override void Flush()
        {
            BeginSync();
            EndSync();
        }

        public override void SetLength(long value)
        {
            BeginSync();
            try
            {
                if (!_canWrite)
                {
                    throw new NotSupportedException("Stream does not support writing.");
                }

                if (value < 0)
                {
                    throw new ArgumentOutOfRangeException("value");
                }

                if (NativeIO.SetLength(_handle, value) < 0)
                {
                    NativeIO.ThrowForError(NativeIO.LastError(), _path);
                }

                long position = NativeIO.Seek(_handle, 0, (int)SeekOrigin.Current);
                if (position > value)
                {
                    NativeIO.Seek(_handle, value, (int)SeekOrigin.Begin);
                }
            }
            finally
            {
                EndSync();
            }
        }

        public override void Dispose()
        {
            AsyncScheduler.EnterLock();
            try
            {
                _disposed = true;
                if (Busy && _pendingId != 0)
                {
                    NativeIO.Cancel(_pendingId);
                }
                AsyncScheduler.PollExternalUnlocked();
                while (Busy)
                {
                    NativeParallel.Wait();
                    AsyncScheduler.PollExternalUnlocked();
                }
                CloseHandleUnlocked();
            }
            finally
            {
                AsyncScheduler.Unlock();
            }
        }

        public override ValueTask DisposeAsync()
        {
            Task waitTask = null;
            AsyncScheduler.EnterLock();
            try
            {
                _disposed = true;
                if (Busy && _pendingId != 0)
                {
                    NativeIO.Cancel(_pendingId);
                }
                AsyncScheduler.PollExternalUnlocked();
                if (!Busy)
                {
                    CloseHandleUnlocked();
                }
                else
                {
                    if (_disposeTask == null)
                    {
                        _disposeTask = new Task();
                    }
                    waitTask = _disposeTask;
                }
            }
            finally
            {
                AsyncScheduler.Unlock();
            }
            return waitTask == null ? new ValueTask() : new ValueTask(waitTask);
        }

        internal void OnOperationCompleteUnlocked()
        {
            Busy = false;
            _pendingId = 0;
            if (_disposed)
            {
                CloseHandleUnlocked();
                if (_disposeTask != null)
                {
                    Task disposeTask = _disposeTask;
                    _disposeTask = null;
                    AsyncScheduler.CompleteAndScheduleUnlocked(disposeTask, null);
                }
            }
            NativeParallel.NotifyAll();
        }

        private void CloseHandleUnlocked()
        {
            if (_handle >= 0)
            {
                NativeIO.Close(_handle);
                _handle = -1;
            }
            GC.SuppressFinalize(this);
        }

        private void BeginSync()
        {
            AsyncScheduler.EnterLock();
            try
            {
                EnsureNotDisposed();
                Busy = true;
            }
            finally
            {
                AsyncScheduler.Unlock();
            }
        }

        private void EndSync()
        {
            AsyncScheduler.EnterLock();
            Busy = false;
            NativeParallel.NotifyAll();
            AsyncScheduler.Unlock();
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return Start(buffer, offset, count, 0, cancellationToken);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return Start(buffer, offset, count, 1, cancellationToken);
        }

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            return Start(null, 0, 0, 2, cancellationToken);
        }

        private Task<int> Start(byte[] buffer, int offset, int count, int kind, CancellationToken token)
        {
            if (kind != 2)
            {
                ValidateBuffer(buffer, offset, count);
            }
            Task<int> task = new Task<int>();
            AsyncScheduler.EnterLock();
            AsyncScheduler.PollExternalUnlocked();
            try
            {
                EnsureNotDisposed();
                if (!AsyncScheduler.FileSubmissionOpenUnlocked)
                {
                    throw new InvalidOperationException("The file I/O scheduler is closed.");
                }
                if ((kind == 0 && !_canRead) || (kind == 1 && !_canWrite))
                {
                    throw new NotSupportedException("Stream access is not supported.");
                }
                if (token.Source != null && token.Source.Cancelled)
                {
                    AsyncScheduler.CompleteAndScheduleUnlocked(task, new TaskCanceledException(token));
                }
                else
                {
                    long id = NativeIO.Submit(_handle, buffer, offset, count, kind);
                    if (id == 0)
                    {
                        throw new IOException("The file I/O queue is full.");
                    }
                    Busy = true;
                    _pendingId = id;
                    AsyncScheduler.RegisterFileUnlocked(new FileOperation(this, task, buffer, offset, id, token));
                }
            }
            finally
            {
                AsyncScheduler.Unlock();
            }
            return task;
        }

        internal Exception FileError(int error)
        {
            try
            {
                NativeIO.ThrowForError(error, _path);
            }
            catch (Exception ex)
            {
                return ex;
            }
            return null;
        }

        private void EnsureNotDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("FileStream");
            }
            if (Busy)
            {
                throw new InvalidOperationException("A file operation is pending.");
            }
        }

    }
}
