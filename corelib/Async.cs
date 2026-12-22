using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace System.Runtime.CompilerServices;

public interface INotifyCompletion
{
    void OnCompleted(Action continuation);
}

public interface ICriticalNotifyCompletion : INotifyCompletion
{
    void UnsafeOnCompleted(Action continuation);
}

public struct TaskAwaiter : ICriticalNotifyCompletion
{
    private readonly Task _task;

    internal TaskAwaiter(Task task)
    {
        _task = task;
    }

    public bool IsCompleted => _task.IsCompleted;

    public void OnCompleted(Action continuation) => _task.OnCompleted(continuation);

    public void UnsafeOnCompleted(Action continuation) => OnCompleted(continuation);

    public void GetResult() => _task.GetResult();
}

public struct TaskAwaiter<T> : ICriticalNotifyCompletion
{
    private readonly Task<T> _task;

    internal TaskAwaiter(Task<T> task)
    {
        _task = task;
    }

    public bool IsCompleted => _task.IsCompleted;

    public void OnCompleted(Action continuation) => _task.OnCompleted(continuation);

    public void UnsafeOnCompleted(Action continuation) => OnCompleted(continuation);

    public T GetResult() => _task.GetResult();
}

public struct ValueTaskAwaiter : ICriticalNotifyCompletion
{
    private readonly Task _task;

    internal ValueTaskAwaiter(Task task)
    {
        _task = task;
    }

    public bool IsCompleted => _task == null || _task.IsCompleted;

    public void OnCompleted(Action continuation)
    {
        if (_task == null)
        {
            AsyncScheduler.Enqueue(continuation);
        }
        else
        {
            _task.OnCompleted(continuation);
        }
    }

    public void GetResult()
    {
        if (_task != null)
        {
            _task.GetResult();
        }
    }

    public void UnsafeOnCompleted(Action continuation) => OnCompleted(continuation);
}

public struct YieldAwaitable
{
    public YieldAwaiter GetAwaiter() => new YieldAwaiter();

    public struct YieldAwaiter : ICriticalNotifyCompletion
    {
        public bool IsCompleted => false;

        public void OnCompleted(Action continuation) => AsyncScheduler.Enqueue(continuation);

        public void UnsafeOnCompleted(Action continuation) => OnCompleted(continuation);

        public void GetResult()
        {
        }
    }
}

internal static class AsyncScheduler
{
    private static Queue<Action> _ready;
    private static Queue<AsyncContinuation> _waiting;
    private static List<AsyncExternalOperation> _external;
    private static Queue<AsyncExternalOperation> _externalCompleted;
    private static bool _closed;

    // A deadline of -1 represents an external operation with no timer.
    internal static void RegisterExternal(Task task, long milliseconds)
    {
        NativeParallel.Lock();
        if (!_closed)
        {
            if (_external == null)
            {
                _external = new List<AsyncExternalOperation>();
            }
            long deadline = milliseconds < 0 ? -1 : NativeParallel.NowMilliseconds() + milliseconds;
            _external.Add(new AsyncExternalOperation(task, deadline));
            NativeParallel.NotifyAll();
        }
        NativeParallel.Unlock();
    }

    // An external producer posts an outcome under the same lock used by waiters.
    internal static void PostExternal(Task task, Exception error)
    {
        NativeParallel.Lock();
        if (_external != null)
        {
            for (int i = 0; i < _external.Count; i++)
            {
                AsyncExternalOperation operation = _external[i];
                if (operation.Task == task)
                {
                    QueueExternalUnlocked(operation, i, error);
                    break;
                }
            }
        }
        NativeParallel.Unlock();
    }

    private static void QueueExternalUnlocked(AsyncExternalOperation operation, int index, Exception error)
    {
        operation.Error = error;
        if (_externalCompleted == null)
        {
            _externalCompleted = new Queue<AsyncExternalOperation>();
        }
        _externalCompleted.Enqueue(operation);
        _external.RemoveAt(index);
        NativeParallel.NotifyAll();
    }

    internal static void PollExternalUnlocked()
    {
        if (_external != null && _external.Count != 0)
        {
            long now = NativeParallel.NowMilliseconds();
            int i = 0;
            while (i < _external.Count)
            {
                AsyncExternalOperation operation = _external[i];
                if (operation.Deadline >= 0 && operation.Deadline <= now)
                {
                    QueueExternalUnlocked(operation, i, null);
                }
                else
                {
                    i++;
                }
            }
        }
        if (_externalCompleted != null)
        {
            while (_externalCompleted.Count != 0)
            {
                AsyncExternalOperation operation = _externalCompleted.Dequeue();
                CompleteAndScheduleUnlocked(operation.Task, operation.Error);
            }
        }
    }

    private static long NextDeadlineUnlocked()
    {
        long deadline = -1;
        if (_external != null)
        {
            for (int i = 0; i < _external.Count; i++)
            {
                long candidate = _external[i].Deadline;
                if (candidate >= 0 && (deadline < 0 || candidate < deadline))
                {
                    deadline = candidate;
                }
            }
        }
        return deadline;
    }

    internal static void Enqueue(Action continuation)
    {
        NativeParallel.Lock();
        if (_closed)
        {
            NativeParallel.Unlock();
            return;
        }

        if (_ready == null)
        {
            _ready = new Queue<Action>();
        }

        _ready.Enqueue(continuation);
        NativeParallel.NotifyAll();
        NativeParallel.Unlock();
    }

    internal static void RunUntil(Task task)
    {
        while (true)
        {
            Action next = null;
            NativeParallel.Lock();
            PollExternalUnlocked();
            if (task.IsCompletedUnlocked)
            {
                NativeParallel.Unlock();
                return;
            }

            if (_ready != null && _ready.Count > 0)
            {
                next = _ready.Dequeue();
                if (_ready.Count == 0)
                {
                    _ready = null;
                }

                NativeParallel.Unlock();
                next();
                continue;
            }

            if (_closed)
            {
                NativeParallel.Unlock();
                throw new InvalidOperationException("No continuation can complete the task.");
            }

            long deadline = NextDeadlineUnlocked();
            if (deadline >= 0)
            {
                NativeParallel.WaitMilliseconds(deadline - NativeParallel.NowMilliseconds());
                NativeParallel.Unlock();
                continue;
            }

            if ((_external != null && _external.Count != 0) || NativeParallel.PendingWorkCount() > 0)
            {
                NativeParallel.Wait();
                NativeParallel.Unlock();
                continue;
            }

            NativeParallel.Unlock();
            throw new InvalidOperationException("No continuation can complete the task.");
        }
    }

    internal static void Register(Task task, Action continuation)
    {
        NativeParallel.Lock();
        if (_closed)
        {
            NativeParallel.Unlock();
            return;
        }

        if (task.IsCompletedUnlocked)
        {
            if (_ready == null)
            {
                _ready = new Queue<Action>();
            }

            _ready.Enqueue(continuation);
            NativeParallel.NotifyAll();
            NativeParallel.Unlock();
            return;
        }

        if (_waiting == null)
        {
            _waiting = new Queue<AsyncContinuation>();
        }

        _waiting.Enqueue(new AsyncContinuation(task, continuation));
        NativeParallel.Unlock();
    }

    internal static void CompleteAndSchedule(Task task, Exception exception)
    {
        NativeParallel.Lock();
        CompleteAndScheduleUnlocked(task, exception);
        NativeParallel.Unlock();
    }

    private static void CompleteAndScheduleUnlocked(Task task, Exception exception)
    {
        if (task.IsCompletedUnlocked)
        {
            return;
        }
        task.MarkCompletedUnlocked(exception);
        if (!_closed && _waiting != null)
        {
            int count = _waiting.Count;
            for (int i = 0; i < count; i++)
            {
                AsyncContinuation registration = _waiting.Dequeue();
                if (registration.Task == task)
                {
                    if (_ready == null)
                    {
                        _ready = new Queue<Action>();
                    }

                    _ready.Enqueue(registration.Callback);
                }
                else
                {
                    _waiting.Enqueue(registration);
                }
            }

            if (_waiting.Count == 0)
            {
                _waiting = null;
            }
        }

        NativeParallel.NotifyAll();
    }

    internal static void Clear()
    {
        // Releasing saved locals can run a finaliser that calls an async method.
        NativeParallel.Lock();
        _closed = true;
        Queue<AsyncContinuation> waiting = _waiting;
        Queue<Action> ready = _ready;
        List<AsyncExternalOperation> external = _external;
        Queue<AsyncExternalOperation> completed = _externalCompleted;
        _waiting = null;
        _ready = null;
        _external = null;
        _externalCompleted = null;
        NativeParallel.NotifyAll();
        NativeParallel.Unlock();
        waiting = null;
        ready = null;
        external = null;
        completed = null;
    }
}

internal sealed class AsyncExternalOperation
{
    internal readonly Task Task;
    internal readonly long Deadline;
    internal Exception Error;

    internal AsyncExternalOperation(Task task, long deadline)
    {
        Task = task;
        Deadline = deadline;
    }
}

// Keep waiters outside Task so a suspended machine can safely hold its awaited
// task. The scheduler owns both waiting and ready callbacks until entry exits.
internal sealed class AsyncContinuation
{
    internal readonly Task Task;
    internal readonly Action Callback;

    internal AsyncContinuation(Task task, Action callback)
    {
        Task = task;
        Callback = callback;
    }
}

internal abstract class AsyncStateMachine
{
    public int State = 0;
    public Task Task = new Task();

    public abstract void MoveNext();

    public void Suspend(Task task) => task.OnCompleted(MoveNext);

    public void Yield() => AsyncScheduler.Enqueue(MoveNext);
}

internal abstract class AsyncStateMachine<T>
{
    public int State = 0;
    public Task<T> Task = new Task<T>();

    public abstract void MoveNext();

    public void Suspend(Task task) => task.OnCompleted(MoveNext);

    public void Yield() => AsyncScheduler.Enqueue(MoveNext);
}
