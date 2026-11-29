using System.Collections.Generic;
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
    private static bool _closed;

    internal static void Enqueue(Action continuation)
    {
        if (_closed)
        {
            return;
        }

        if (_ready == null)
        {
            _ready = new Queue<Action>();
        }

        _ready.Enqueue(continuation);
    }

    internal static void RunUntil(Task task)
    {
        while (!task.IsCompleted)
        {
            if (_closed || _ready == null)
            {
                throw new InvalidOperationException("No continuation can complete the task.");
            }

            RunNext();
        }
    }

    internal static void Register(Task task, Action continuation)
    {
        if (_closed)
        {
            return;
        }

        if (task.IsCompleted)
        {
            Enqueue(continuation);
            return;
        }

        if (_waiting == null)
        {
            _waiting = new Queue<AsyncContinuation>();
        }

        _waiting.Enqueue(new AsyncContinuation(task, continuation));
    }

    internal static void ScheduleContinuations(Task task)
    {
        if (_closed || _waiting == null)
        {
            return;
        }

        int count = _waiting.Count;
        for (int i = 0; i < count; i++)
        {
            AsyncContinuation registration = _waiting.Dequeue();
            if (registration.Task == task)
            {
                Enqueue(registration.Callback);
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

    internal static void Clear()
    {
        // Releasing saved locals can run a finaliser that calls an async method.
        _closed = true;
        _waiting = null;
        _ready = null;
    }

    private static void RunNext()
    {
        Action continuation = _ready.Dequeue();
        // The queue roots only waiting callbacks. Release it before invoking
        // the callback, which may synchronously run another task.
        if (_ready.Count == 0)
        {
            _ready = null;
        }

        continuation();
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
