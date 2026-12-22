using System.Runtime.CompilerServices;

namespace System.Threading;

public readonly struct CancellationToken
{
    internal readonly CancellationTokenSource Source;

    internal CancellationToken(CancellationTokenSource source)
    {
        Source = source;
    }

    public static CancellationToken None => default(CancellationToken);

    public bool CanBeCanceled => Source != null;

    public bool IsCancellationRequested => Source != null && Source.IsCancellationRequested;

    public void ThrowIfCancellationRequested()
    {
        if (IsCancellationRequested)
        {
            throw new OperationCanceledException(this);
        }
    }
}

public sealed class CancellationTokenSource : IDisposable
{
    internal bool Cancelled;
    internal bool Disposed;
    internal long Deadline = -1;

    public CancellationToken Token
    {
        get
        {
            NativeParallel.Lock();
            bool disposed = Disposed;
            AsyncScheduler.Unlock();
            if (disposed)
            {
                throw new ObjectDisposedException("CancellationTokenSource");
            }
            return new CancellationToken(this);
        }
    }

    public bool IsCancellationRequested
    {
        get
        {
            NativeParallel.Lock();
            AsyncScheduler.PollExternalUnlocked();
            bool cancelled = Cancelled;
            AsyncScheduler.Unlock();
            return cancelled;
        }
    }

    public void Cancel() => AsyncScheduler.CancelSource(this);

    public void CancelAfter(int millisecondsDelay)
    {
        if (millisecondsDelay < -1)
        {
            throw new ArgumentOutOfRangeException("millisecondsDelay");
        }
        AsyncScheduler.CancelSourceAfter(this, millisecondsDelay);
    }

    public void Dispose() => AsyncScheduler.DisposeSource(this);
}
