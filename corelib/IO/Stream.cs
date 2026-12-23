using System.Threading;
using System.Threading.Tasks;

namespace System.IO
{
    public enum FileMode
    {
        CreateNew = 1,
        Create = 2,
        Open = 3,
        OpenOrCreate = 4,
        Truncate = 5,
        Append = 6
    }

    public enum FileAccess
    {
        Read = 1,
        Write = 2,
        ReadWrite = 3
    }

    public enum SeekOrigin
    {
        Begin = 0,
        Current = 1,
        End = 2
    }

    public abstract class Stream : IDisposable
    {
        public abstract bool CanRead { get; }

        public abstract bool CanWrite { get; }

        public abstract bool CanSeek { get; }

        public abstract long Length { get; }

        public abstract long Position { get; set; }

        public abstract int Read(byte[] buffer, int offset, int count);

        public abstract void Write(byte[] buffer, int offset, int count);

        public abstract long Seek(long offset, SeekOrigin origin);

        public abstract void Flush();

        public Task<int> ReadAsync(byte[] buffer, int offset, int count)
        {
            return ReadAsync(buffer, offset, count, CancellationToken.None);
        }

        public virtual Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Task<int> task = new Task<int>();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                ValidateBuffer(buffer, offset, count);
                task.SetResult(Read(buffer, offset, count));
            }
            catch (Exception ex)
            {
                task.SetException(ex);
            }
            return task;
        }

        public Task WriteAsync(byte[] buffer, int offset, int count)
        {
            return WriteAsync(buffer, offset, count, CancellationToken.None);
        }

        public virtual Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Task task = new Task();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                ValidateBuffer(buffer, offset, count);
                Write(buffer, offset, count);
                task.SetResult();
            }
            catch (Exception ex)
            {
                task.SetException(ex);
            }
            return task;
        }

        public Task FlushAsync()
        {
            return FlushAsync(CancellationToken.None);
        }

        public virtual Task FlushAsync(CancellationToken cancellationToken)
        {
            Task task = new Task();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                Flush();
                task.SetResult();
            }
            catch (Exception ex)
            {
                task.SetException(ex);
            }
            return task;
        }

        protected static void ValidateBuffer(byte[] buffer, int offset, int count)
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

        public virtual void Close()
        {
            Dispose();
        }

        public virtual void Dispose()
        {
        }
    }
}
