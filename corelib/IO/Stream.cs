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

        public virtual void Close()
        {
            Dispose();
        }

        public virtual void Dispose()
        {
        }
    }
}
