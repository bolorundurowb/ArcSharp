using System.Collections.Generic;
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

    public CancellationTokenRegistration Register(Action callback)
    {
        if (callback == null)
        {
            throw new ArgumentNullException("callback");
        }

        if (Source == null)
        {
            return default(CancellationTokenRegistration);
        }

        return new CancellationTokenRegistration(Source, AsyncScheduler.RegisterCallback(Source, callback));
    }
}

internal sealed class CancellationCallback
{
    internal readonly Action Callback;
    internal bool Removed;

    internal CancellationCallback(Action callback)
    {
        Callback = callback;
    }
}

public readonly struct CancellationTokenRegistration : IDisposable
{
    private readonly CancellationTokenSource _source;
    private readonly CancellationCallback _registration;

    internal CancellationTokenRegistration(CancellationTokenSource source, CancellationCallback registration)
    {
        _source = source;
        _registration = registration;
    }

    public void Dispose()
    {
        AsyncScheduler.UnregisterCallback(_source, _registration);
    }
}

public sealed class CancellationTokenSource : IDisposable
{
    internal bool Cancelled;
    internal bool Disposed;
    internal long Deadline = -1;
    internal List<CancellationCallback> Callbacks;

    public CancellationToken Token
    {
        get
        {
            AsyncScheduler.EnterLock();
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
            AsyncScheduler.EnterLock();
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
