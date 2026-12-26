using System.Runtime.CompilerServices;
using System.Threading;

namespace System.Threading.Tasks;

public class Task
{
    private bool _completed;
    private Exception _exception;

    internal Task()
    {
    }

    public bool IsCompleted
    {
        get
        {
            AsyncScheduler.EnterLock();
            AsyncScheduler.PollExternalUnlocked();
            bool done = _completed;
            AsyncScheduler.Unlock();
            return done;
        }
    }

    public bool IsCanceled
    {
        get
        {
            AsyncScheduler.EnterLock();
            AsyncScheduler.PollExternalUnlocked();
            bool cancelled = _completed && _exception is OperationCanceledException;
            AsyncScheduler.Unlock();
            return cancelled;
        }
    }

    internal bool IsCompletedUnlocked => _completed;

    internal void MarkCompletedUnlocked(Exception exception)
    {
        _exception = exception;
        _completed = true;
    }

    public static Task CompletedTask
    {
        get
        {
            Task task = new Task();
            task.SetResult();
            return task;
        }
    }

    public static Task<T> FromResult<T>(T value)
    {
        Task<T> task = new Task<T>();
        task.SetResult(value);
        return task;
    }

    public static Task Run(Action action)
    {
        if (action == null)
        {
            throw new ArgumentNullException("action");
        }

        Task task = new Task();
        TaskActionWork work = new TaskActionWork(task, action);
        NativeParallel.EnqueueWork(work.Execute);
        return task;
    }

    public static Task<T> Run<T>(Func<T> function)
    {
        if (function == null)
        {
            throw new ArgumentNullException("function");
        }

        Task<T> task = new Task<T>();
        TaskFuncWork<T> work = new TaskFuncWork<T>(task, function);
        NativeParallel.EnqueueWork(work.Execute);
        return task;
    }

    public static Task WhenAll(Task[] tasks)
    {
        return WhenAllCore(SnapshotTasks(tasks));
    }

    public static Task WhenAll(Task task1, Task task2)
    {
        Task[] pair = new Task[2];
        pair[0] = task1;
        pair[1] = task2;
        return WhenAll(pair);
    }

    private static async Task WhenAllCore(Task[] tasks)
    {
        Exception fault = null;
        OperationCanceledException cancelled = null;
        for (int i = 0; i < tasks.Length; i++)
        {
            try
            {
                await tasks[i];
            }
            catch (OperationCanceledException ex)
            {
                if (cancelled == null)
                {
                    cancelled = ex;
                }
            }
            catch (Exception ex)
            {
                if (fault == null)
                {
                    fault = ex;
                }
            }
        }
        if (fault != null)
        {
            throw fault;
        }
        if (cancelled != null)
        {
            throw cancelled;
        }
    }

    public static Task<Task> WhenAny(Task[] tasks)
    {
        Task[] snapshot = SnapshotTasks(tasks);
        if (snapshot.Length == 0)
        {
            throw new ArgumentException("At least one task is required.");
        }
        return AsyncScheduler.RegisterWhenAny(snapshot);
    }

    private static Task[] SnapshotTasks(Task[] tasks)
    {
        if (tasks == null)
        {
            throw new ArgumentNullException("tasks");
        }
        Task[] snapshot = new Task[tasks.Length];
        for (int i = 0; i < tasks.Length; i++)
        {
            Task task = tasks[i];
            if (task == null)
            {
                throw new ArgumentException("Tasks must not contain null.");
            }
            snapshot[i] = task;
        }
        return snapshot;
    }

    public static Task Delay(int millisecondsDelay)
    {
        return Delay(millisecondsDelay, CancellationToken.None);
    }

    public static Task Delay(int millisecondsDelay, CancellationToken cancellationToken)
    {
        return DelayMilliseconds(millisecondsDelay, cancellationToken);
    }

    public static Task Delay(TimeSpan delay)
    {
        return Delay(delay, CancellationToken.None);
    }

    public static Task Delay(TimeSpan delay, CancellationToken cancellationToken)
    {
        return DelayMilliseconds((long)delay.TotalMilliseconds, cancellationToken);
    }

    private static Task DelayMilliseconds(long millisecondsDelay, CancellationToken cancellationToken)
    {
        if (millisecondsDelay < -1 || millisecondsDelay > 4294967294L)
        {
            throw new ArgumentOutOfRangeException("delay");
        }

        Task task = new Task();
        AsyncScheduler.RegisterExternal(task, millisecondsDelay, cancellationToken.Source);
        return task;
    }

    public static YieldAwaitable Yield() => new YieldAwaitable();

    public TaskAwaiter GetAwaiter() => new TaskAwaiter(this);

    internal void GetResult()
    {
        AsyncScheduler.RunUntil(this);
        if (_exception != null)
        {
            throw _exception;
        }
    }

    internal void OnCompleted(Action continuation)
    {
        AsyncScheduler.Register(this, continuation);
    }

    internal void SetException(Exception exception)
    {
        AsyncScheduler.CompleteAndSchedule(this, exception);
    }

    internal void SetResult()
    {
        AsyncScheduler.CompleteAndSchedule(this, null);
    }
}

public class Task<T> : Task
{
    private T _result;

    internal Task()
    {
    }

    public new TaskAwaiter<T> GetAwaiter() => new TaskAwaiter<T>(this);

    internal new T GetResult()
    {
        base.GetResult();
        return _result;
    }

    internal void SetResultValueUnlocked(T result)
    {
        _result = result;
    }

    internal void SetResult(T result)
    {
        _result = result;
        base.SetResult();
    }
}

public class TaskCompletionSource<T>
{
    private readonly Task<T> _task = new Task<T>();
    private readonly object _gate = new object();
    private bool _completed;

    public Task<T> Task => _task;

    public bool TrySetResult(T result)
    {
        Monitor.Enter(_gate);
        if (_completed)
        {
            Monitor.Exit(_gate);
            return false;
        }

        _completed = true;
        Monitor.Exit(_gate);
        _task.SetResult(result);
        return true;
    }

    public void SetResult(T result)
    {
        if (!TrySetResult(result))
        {
            throw new InvalidOperationException("The task is already completed.");
        }
    }

    public bool TrySetException(Exception exception)
    {
        if (exception == null)
        {
            throw new ArgumentNullException("exception");
        }

        Monitor.Enter(_gate);
        if (_completed)
        {
            Monitor.Exit(_gate);
            return false;
        }

        _completed = true;
        Monitor.Exit(_gate);
        _task.SetException(exception);
        return true;
    }

    public void SetException(Exception exception)
    {
        if (!TrySetException(exception))
        {
            throw new InvalidOperationException("The task is already completed.");
        }
    }

    public bool TrySetCanceled()
    {
        return TrySetCanceled(CancellationToken.None);
    }

    public bool TrySetCanceled(CancellationToken cancellationToken)
    {
        Monitor.Enter(_gate);
        if (_completed)
        {
            Monitor.Exit(_gate);
            return false;
        }

        _completed = true;
        Monitor.Exit(_gate);
        _task.SetException(new TaskCanceledException(cancellationToken));
        return true;
    }

    public void SetCanceled()
    {
        SetCanceled(CancellationToken.None);
    }

    public void SetCanceled(CancellationToken cancellationToken)
    {
        if (!TrySetCanceled(cancellationToken))
        {
            throw new InvalidOperationException("The task is already completed.");
        }
    }
}

[AsyncMethodBuilder(typeof(AsyncValueTaskMethodBuilder))]
public struct ValueTask
{
    private readonly Task _task;

    public ValueTask(Task task)
    {
        _task = task;
    }

    public static ValueTask CompletedTask => default(ValueTask);

    public Task AsTask()
    {
        if (_task == null)
        {
            return Task.CompletedTask;
        }

        return _task;
    }

    public ValueTaskAwaiter GetAwaiter() => new ValueTaskAwaiter(_task);
}

public struct ValueTask<T>
{
    private readonly Task<T> _task;
    private readonly T _result;

    public ValueTask(T result)
    {
        _task = null;
        _result = result;
    }

    public ValueTask(Task<T> task)
    {
        _task = task;
        _result = default(T);
    }

    public Task<T> AsTask()
    {
        if (_task == null)
        {
            return Task.FromResult(_result);
        }

        return _task;
    }

    public ValueTaskAwaiter<T> GetAwaiter() => new ValueTaskAwaiter<T>(_task, _result);
}

internal sealed class TaskActionWork
{
    private readonly Task _task;
    private readonly Action _action;

    internal TaskActionWork(Task task, Action action)
    {
        _task = task;
        _action = action;
    }

    internal void Execute()
    {
        try
        {
            _action();
            _task.SetResult();
        }
        catch (Exception ex)
        {
            NativeParallel.Publish(ex);
            _task.SetException(ex);
        }
    }
}

internal sealed class TaskFuncWork<T>
{
    private readonly Task<T> _task;
    private readonly Func<T> _function;

    internal TaskFuncWork(Task<T> task, Func<T> function)
    {
        _task = task;
        _function = function;
    }

    internal void Execute()
    {
        try
        {
            T result = _function();
            _task.SetResult(result);
        }
        catch (Exception ex)
        {
            NativeParallel.Publish(ex);
            _task.SetException(ex);
        }
    }
}
