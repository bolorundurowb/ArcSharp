using System.Runtime.CompilerServices;

namespace System.Threading.Tasks;

public class Task
{
    private bool _completed;
    private Exception _exception;

    internal Task()
    {
    }

    public bool IsCompleted => _completed;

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

        // M17.1: Publish static roots and the captured delegate graph before execution.
        NativeParallel.PublishAllRoots();
        NativeParallel.Publish(action);
        Task task = new Task();
        NativeParallel.Publish(task);
        try
        {
            action();
            task.SetResult();
        }
        catch (Exception ex)
        {
            NativeParallel.Publish(ex);
            task.SetException(ex);
        }

        return task;
    }

    public static Task<T> Run<T>(Func<T> function)
    {
        if (function == null)
        {
            throw new ArgumentNullException("function");
        }

        NativeParallel.PublishAllRoots();
        NativeParallel.Publish(function);
        Task<T> task = new Task<T>();
        NativeParallel.Publish(task);
        try
        {
            T result = function();
            task.SetResult(result);
        }
        catch (Exception ex)
        {
            NativeParallel.Publish(ex);
            task.SetException(ex);
        }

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
        _exception = exception;
        SetResult();
    }

    internal void SetResult()
    {
        _completed = true;
        AsyncScheduler.ScheduleContinuations(this);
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

    internal void SetResult(T result)
    {
        _result = result;
        base.SetResult();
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
