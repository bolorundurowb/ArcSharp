using System.Collections.Generic;
using System.Threading.Tasks;

namespace System.Threading
{
    public class SemaphoreSlim : IDisposable
    {
        private readonly object _gate = new object();
        private readonly int _maxCount;
        private int _count;
        private bool _disposed;
        private List<SemaphoreWaiter> _waiters;

        public SemaphoreSlim(int initialCount) : this(initialCount, int.MaxValue)
        {
        }

        public SemaphoreSlim(int initialCount, int maxCount)
        {
            if (initialCount < 0 || maxCount <= 0 || initialCount > maxCount)
            {
                throw new ArgumentOutOfRangeException("initialCount");
            }

            _count = initialCount;
            _maxCount = maxCount;
        }

        public int CurrentCount
        {
            get
            {
                Monitor.Enter(_gate);
                int count = _count;
                Monitor.Exit(_gate);
                return count;
            }
        }

        public void Wait()
        {
            Wait(CancellationToken.None);
        }

        public bool Wait(int millisecondsTimeout)
        {
            return Wait(millisecondsTimeout, CancellationToken.None);
        }

        public void Wait(CancellationToken cancellationToken)
        {
            if (!Wait(-1, cancellationToken))
            {
                throw new OperationCanceledException(cancellationToken);
            }
        }

        public bool Wait(int millisecondsTimeout, CancellationToken cancellationToken)
        {
            if (millisecondsTimeout < -1)
            {
                throw new ArgumentOutOfRangeException("millisecondsTimeout");
            }

            cancellationToken.ThrowIfCancellationRequested();
            long deadline = millisecondsTimeout < 0 ? -1 : NativeParallel.NowMilliseconds() + millisecondsTimeout;
            object gate = _gate;
            CancellationTokenRegistration registration = cancellationToken.CanBeCanceled
                ? cancellationToken.Register(() => PulseGate(gate))
                : default(CancellationTokenRegistration);
            try
            {
                while (true)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(cancellationToken);
                    }

                    Monitor.Enter(_gate);
                    try
                    {
                        ThrowIfDisposedUnlocked();
                        if (_count > 0)
                        {
                            _count--;
                            return true;
                        }

                        if (millisecondsTimeout == 0)
                        {
                            return false;
                        }

                        int slice = -1;
                        if (deadline >= 0)
                        {
                            long remaining = deadline - NativeParallel.NowMilliseconds();
                            if (remaining <= 0)
                            {
                                return false;
                            }

                            slice = remaining > int.MaxValue ? int.MaxValue : (int)remaining;
                        }

                        Monitor.Wait(_gate, slice);
                    }
                    finally
                    {
                        Monitor.Exit(_gate);
                    }
                }
            }
            finally
            {
                registration.Dispose();
            }
        }

        public Task WaitAsync()
        {
            return WaitAsync(CancellationToken.None);
        }

        public Task WaitAsync(CancellationToken cancellationToken)
        {
            Monitor.Enter(_gate);
            if (_disposed)
            {
                Monitor.Exit(_gate);
                throw new ObjectDisposedException("SemaphoreSlim");
            }

            if (cancellationToken.IsCancellationRequested)
            {
                Monitor.Exit(_gate);
                Task cancelled = new Task();
                cancelled.SetException(new TaskCanceledException(cancellationToken));
                return cancelled;
            }

            if (_count > 0)
            {
                _count--;
                Monitor.Exit(_gate);
                return Task.CompletedTask;
            }

            SemaphoreWaiter waiter = new SemaphoreWaiter();
            if (_waiters == null)
            {
                _waiters = new List<SemaphoreWaiter>();
            }

            _waiters.Add(waiter);
            Monitor.Exit(_gate);
            if (cancellationToken.CanBeCanceled)
            {
                waiter.Registration = cancellationToken.Register(waiter.Cancel);
            }

            return waiter.Task;
        }

        public int Release()
        {
            return Release(1);
        }

        public int Release(int releaseCount)
        {
            if (releaseCount < 1)
            {
                throw new ArgumentOutOfRangeException("releaseCount");
            }

            List<SemaphoreWaiter> ready = null;
            Monitor.Enter(_gate);
            ThrowIfDisposedUnlocked();
            if (_count > _maxCount - releaseCount)
            {
                Monitor.Exit(_gate);
                throw new SemaphoreFullException();
            }

            int previous = _count;
            int remaining = releaseCount;
            while (remaining > 0 && _waiters != null && _waiters.Count > 0)
            {
                SemaphoreWaiter waiter = _waiters[0];
                _waiters.RemoveAt(0);
                if (waiter.Done)
                {
                    continue;
                }

                waiter.Done = true;
                if (ready == null)
                {
                    ready = new List<SemaphoreWaiter>();
                }

                ready.Add(waiter);
                remaining--;
            }

            _count += remaining;
            Monitor.Pulse(_gate);
            Monitor.Exit(_gate);
            if (ready != null)
            {
                for (int i = 0; i < ready.Count; i++)
                {
                    ready[i].Complete();
                }
            }

            return previous;
        }

        public void Dispose()
        {
            List<SemaphoreWaiter> waiters = null;
            Monitor.Enter(_gate);
            if (_disposed)
            {
                Monitor.Exit(_gate);
                return;
            }

            _disposed = true;
            waiters = _waiters;
            _waiters = null;
            Monitor.Pulse(_gate);
            Monitor.Exit(_gate);
            if (waiters != null)
            {
                for (int i = 0; i < waiters.Count; i++)
                {
                    waiters[i].Fail(new ObjectDisposedException("SemaphoreSlim"));
                }
            }
        }

        private static void PulseGate(object gate)
        {
            Monitor.Enter(gate);
            Monitor.Pulse(gate);
            Monitor.Exit(gate);
        }

        private void ThrowIfDisposedUnlocked()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("SemaphoreSlim");
            }
        }

        private sealed class SemaphoreWaiter
        {
            internal readonly Task Task = new Task();
            internal CancellationTokenRegistration Registration;
            internal bool Done;

            internal void Cancel()
            {
                Fail(new TaskCanceledException());
            }

            internal void Complete()
            {
                Registration.Dispose();
                Registration = default(CancellationTokenRegistration);
                Task.SetResult();
            }

            internal void Fail(Exception error)
            {
                if (Done)
                {
                    return;
                }

                Done = true;
                Registration.Dispose();
                Registration = default(CancellationTokenRegistration);
                Task.SetException(error);
            }
        }
    }

    public class SemaphoreFullException : SystemException
    {
        public SemaphoreFullException() : base("Adding the specified count to the semaphore would cause it to exceed its maximum count.")
        {
        }
    }
}
