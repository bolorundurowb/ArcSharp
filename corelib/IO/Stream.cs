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

    public abstract class Stream : IDisposable, IAsyncDisposable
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

        public abstract void SetLength(long value);

        public void CopyTo(Stream destination)
        {
            CopyTo(destination, 81920);
        }

        public virtual void CopyTo(Stream destination, int bufferSize)
        {
            if (destination == null)
            {
                throw new ArgumentNullException("destination");
            }

            if (bufferSize <= 0)
            {
                throw new ArgumentOutOfRangeException("bufferSize");
            }

            if (!CanRead)
            {
                throw new NotSupportedException("Stream does not support reading.");
            }

            if (!destination.CanWrite)
            {
                throw new NotSupportedException("Destination stream does not support writing.");
            }

            byte[] buffer = new byte[bufferSize];
            while (true)
            {
                int read = Read(buffer, 0, buffer.Length);
                if (read == 0)
                {
                    break;
                }

                destination.Write(buffer, 0, read);
            }
        }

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

        public virtual ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            return new ValueTask<int>(ReadMemoryAsync(buffer, cancellationToken));
        }

        public virtual ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            return new ValueTask(WriteMemoryAsync(buffer, cancellationToken));
        }

        private async Task<int> ReadMemoryAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            byte[] scratch = new byte[buffer.Length];
            int read = await ReadAsync(scratch, 0, scratch.Length, cancellationToken);
            byte[] destination = buffer.Buffer;
            int start = buffer.Start;
            for (int i = 0; i < read; i++)
            {
                destination[start + i] = scratch[i];
            }

            return read;
        }

        private async Task WriteMemoryAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
        {
            byte[] scratch = buffer.ToArray();
            await WriteAsync(scratch, 0, scratch.Length, cancellationToken);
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

        public Task CopyToAsync(Stream destination)
        {
            return CopyToAsync(destination, 81920, CancellationToken.None);
        }

        public Task CopyToAsync(Stream destination, int bufferSize)
        {
            return CopyToAsync(destination, bufferSize, CancellationToken.None);
        }

        public Task CopyToAsync(Stream destination, CancellationToken cancellationToken)
        {
            return CopyToAsync(destination, 81920, cancellationToken);
        }

        public virtual async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            if (destination == null)
            {
                throw new ArgumentNullException("destination");
            }
            if (bufferSize <= 0)
            {
                throw new ArgumentOutOfRangeException("bufferSize");
            }
            if (!CanRead)
            {
                throw new NotSupportedException("Stream does not support reading.");
            }
            if (!destination.CanWrite)
            {
                throw new NotSupportedException("Destination stream does not support writing.");
            }
            byte[] buffer = new byte[bufferSize];
            while (true)
            {
                int read = await ReadAsync(buffer, 0, buffer.Length, cancellationToken);
                if (read == 0)
                {
                    break;
                }
                await destination.WriteAsync(buffer, 0, read, cancellationToken);
            }
        }

        public virtual void Close()
        {
            Dispose();
        }

        public virtual void Dispose()
        {
        }

        public virtual ValueTask DisposeAsync()
        {
            Dispose();
            return new ValueTask();
        }
    }
}
