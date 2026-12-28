using System.Collections.Generic;
using System.IO;
using System.Net;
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

public struct ValueTaskAwaiter<T> : ICriticalNotifyCompletion
{
    private readonly Task<T> _task;
    private readonly T _result;

    internal ValueTaskAwaiter(Task<T> task, T result)
    {
        _task = task;
        _result = result;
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

    public T GetResult()
    {
        if (_task == null)
        {
            return _result;
        }

        return _task.GetResult();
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
    private static List<CancellationTokenSource> _cancelTimers;
    private static List<AsyncWhenAny> _whenAny;
    private static List<AsyncExternalOperation> _retiredExternal;
    private static List<AsyncWhenAny> _retiredAny;
    private static bool _closed;
    private static List<FileOperation> _files;
    private static List<FileOperation> _retiredFiles;
    private static List<NetPendingOperation> _net;
    private static List<NetPendingOperation> _retiredNet;
    private static List<CancellationCallback> _cancelCallbacks;
    private static int _lockDepth;
    private static bool _drainingCallbacks;

    internal static void EnterLock()
    {
        NativeParallel.Lock();
        _lockDepth++;
    }

    internal static bool FileSubmissionOpenUnlocked => !_closed;

    internal static void RegisterFileUnlocked(FileOperation operation)
    {
        if (_files == null)
        {
            _files = new List<FileOperation>();
        }
        _files.Add(operation);
    }

    private static void PollFilesUnlocked()
    {
        if (_files == null)
        {
            return;
        }
        int i = 0;
        while (i < _files.Count)
        {
            FileOperation operation = _files[i];
            if (operation.Token.Source != null && operation.Token.Source.Cancelled)
            {
                operation.Cancel();
            }
            if (!operation.TryComplete())
            {
                i++;
                continue;
            }
            if (_retiredFiles == null)
            {
                _retiredFiles = new List<FileOperation>();
            }
            _retiredFiles.Add(operation);
            _files.RemoveAt(i);
        }
    }

    internal static void RegisterNetUnlocked(NetPendingOperation operation)
    {
        if (_net == null)
        {
            _net = new List<NetPendingOperation>();
        }
        _net.Add(operation);
    }

    private static void PollNetUnlocked()
    {
        if (_net == null)
        {
            return;
        }
        int i = 0;
        while (i < _net.Count)
        {
            NetPendingOperation operation = _net[i];
            if (operation.Token.Source != null && operation.Token.Source.Cancelled)
            {
                operation.Cancel();
            }
            if (!operation.TryComplete())
            {
                i++;
                continue;
            }
            if (_retiredNet == null)
            {
                _retiredNet = new List<NetPendingOperation>();
            }
            _retiredNet.Add(operation);
            _net.RemoveAt(i);
        }
    }

    // A deadline of -1 represents an external operation with no timer.
    internal static void RegisterExternal(Task task, long milliseconds, CancellationTokenSource source)
    {
        EnterLock();
        PollExternalUnlocked();
        if (!_closed)
        {
            if (source != null && source.Cancelled)
            {
                CompleteAndScheduleUnlocked(task, CancelledException(source));
            }
            else if (milliseconds == 0)
            {
                CompleteAndScheduleUnlocked(task, null);
            }
            else
            {
                if (_external == null)
                {
                    _external = new List<AsyncExternalOperation>();
                }
                long deadline = milliseconds < 0 ? -1 : NativeParallel.NowMilliseconds() + milliseconds;
                _external.Add(new AsyncExternalOperation(task, deadline, source));
                NativeParallel.NotifyAll();
            }
        }
        Unlock();
    }

    // An external producer posts an outcome under the same lock used by waiters.
    internal static void PostExternal(Task task, Exception error)
    {
        EnterLock();
        PollExternalUnlocked();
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
        Unlock();
    }

    private static Exception CancelledException(CancellationTokenSource source)
    {
        return new TaskCanceledException(new CancellationToken(source));
    }

    internal static void CancelSource(CancellationTokenSource source)
    {
        EnterLock();
        PollExternalUnlocked();
        if (source.Disposed)
        {
            Unlock();
            throw new ObjectDisposedException("CancellationTokenSource");
        }
        CancelSourceUnlocked(source);
        DrainExternalUnlocked();
        Unlock();
    }

    internal static void CancelSourceAfter(CancellationTokenSource source, long milliseconds)
    {
        EnterLock();
        PollExternalUnlocked();
        if (source.Disposed)
        {
            Unlock();
            throw new ObjectDisposedException("CancellationTokenSource");
        }
        RemoveCancelTimerUnlocked(source);
        if (!_closed && !source.Cancelled && milliseconds >= 0)
        {
            if (_cancelTimers == null)
            {
                _cancelTimers = new List<CancellationTokenSource>();
            }
            source.Deadline = NativeParallel.NowMilliseconds() + milliseconds;
            _cancelTimers.Add(source);
        }
        NativeParallel.NotifyAll();
        Unlock();
    }

    internal static void DisposeSource(CancellationTokenSource source)
    {
        EnterLock();
        PollExternalUnlocked();
        source.Disposed = true;
        RemoveCancelTimerUnlocked(source);
        NativeParallel.NotifyAll();
        Unlock();
    }

    private static void RemoveCancelTimerUnlocked(CancellationTokenSource source)
    {
        if (_cancelTimers != null && source.Deadline >= 0)
        {
            for (int i = 0; i < _cancelTimers.Count; i++)
            {
                if (_cancelTimers[i] == source)
                {
                    _cancelTimers.RemoveAt(i);
                    break;
                }
            }
        }
        source.Deadline = -1;
    }

    private static void CancelSourceUnlocked(CancellationTokenSource source)
    {
        RemoveCancelTimerUnlocked(source);
        if (source.Cancelled)
        {
            return;
        }
        source.Cancelled = true;
        QueueCallbacksUnlocked(source);
        if (_external != null)
        {
            int i = 0;
            while (i < _external.Count)
            {
                AsyncExternalOperation operation = _external[i];
                if (operation.Source == source)
                {
                    QueueExternalUnlocked(operation, i, CancelledException(source));
                }
                else
                {
                    i++;
                }
            }
        }
        PollFilesUnlocked();
        NativeParallel.NotifyAll();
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

    private static void DrainExternalUnlocked()
    {
        if (_externalCompleted != null)
        {
            while (_externalCompleted.Count != 0)
            {
                AsyncExternalOperation operation = _externalCompleted.Dequeue();
                if (_retiredExternal == null)
                {
                    _retiredExternal = new List<AsyncExternalOperation>();
                }
                _retiredExternal.Add(operation);
                CompleteAndScheduleUnlocked(operation.Task, operation.Error);
            }
        }
    }

    internal static void PollExternalUnlocked()
    {
        PollFilesUnlocked();
        PollNetUnlocked();
        DrainExternalUnlocked();
        if ((_external == null || _external.Count == 0) && (_cancelTimers == null || _cancelTimers.Count == 0))
        {
            return;
        }
        long now = NativeParallel.NowMilliseconds();
        while (true)
        {
            int selected = -1;
            long deadline = -1;
            CancellationTokenSource source = null;
            if (_external != null)
            {
                for (int i = 0; i < _external.Count; i++)
                {
                    long candidate = _external[i].Deadline;
                    if (candidate >= 0 && candidate <= now && (deadline < 0 || candidate < deadline))
                    {
                        deadline = candidate;
                        selected = i;
                    }
                }
            }
            if (_cancelTimers != null)
            {
                for (int i = 0; i < _cancelTimers.Count; i++)
                {
                    CancellationTokenSource candidate = _cancelTimers[i];
                    if (candidate.Deadline <= now && (deadline < 0 || candidate.Deadline <= deadline))
                    {
                        deadline = candidate.Deadline;
                        source = candidate;
                    }
                }
            }
            if (source != null)
            {
                CancelSourceUnlocked(source);
            }
            else if (selected >= 0)
            {
                QueueExternalUnlocked(_external[selected], selected, null);
            }
            else
            {
                break;
            }
            DrainExternalUnlocked();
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
        if (_cancelTimers != null)
        {
            for (int i = 0; i < _cancelTimers.Count; i++)
            {
                long candidate = _cancelTimers[i].Deadline;
                if (deadline < 0 || candidate < deadline)
                {
                    deadline = candidate;
                }
            }
        }
        return deadline;
    }

    internal static Task<Task> RegisterWhenAny(Task[] tasks)
    {
        Task<Task> result = new Task<Task>();
        EnterLock();
        PollExternalUnlocked();
        Task winner = FindCompleteTaskUnlocked(tasks);
        if (winner != null)
        {
            result.SetResultValueUnlocked(winner);
            CompleteAndScheduleUnlocked(result, null);
        }
        else if (!_closed)
        {
            if (_whenAny == null)
            {
                _whenAny = new List<AsyncWhenAny>();
            }
            _whenAny.Add(new AsyncWhenAny(tasks, result));
        }
        Unlock();
        return result;
    }

    private static Task FindCompleteTaskUnlocked(Task[] tasks)
    {
        for (int i = 0; i < tasks.Length; i++)
        {
            if (tasks[i].IsCompletedUnlocked)
            {
                return tasks[i];
            }
        }
        return null;
    }

    // Drop completed registration roots outside the lock: a losing task can
    // own a result with a user finaliser which calls back into the scheduler.
    internal static void Unlock()
    {
        List<AsyncExternalOperation> external = _retiredExternal;
        List<AsyncWhenAny> any = _retiredAny;
        List<FileOperation> files = _retiredFiles;
        List<NetPendingOperation> net = _retiredNet;
        _retiredFiles = null;
        _retiredNet = null;
        _retiredExternal = null;
        _retiredAny = null;
        _lockDepth--;
        NativeParallel.Unlock();
        external = null;
        any = null;
        files = null;
        net = null;
        DrainCancelCallbacks();
    }

    private static void DrainCancelCallbacks()
    {
        if (_lockDepth != 0 || _drainingCallbacks)
        {
            return;
        }

        _drainingCallbacks = true;
        while (_cancelCallbacks != null && _cancelCallbacks.Count > 0)
        {
            CancellationCallback registration = _cancelCallbacks[0];
            _cancelCallbacks.RemoveAt(0);
            if (!registration.Removed)
            {
                registration.Callback();
            }
        }

        _cancelCallbacks = null;
        _drainingCallbacks = false;
    }

    private static void QueueCallbacksUnlocked(CancellationTokenSource source)
    {
        if (source.Callbacks == null)
        {
            return;
        }

        if (_cancelCallbacks == null)
        {
            _cancelCallbacks = new List<CancellationCallback>();
        }

        for (int i = 0; i < source.Callbacks.Count; i++)
        {
            CancellationCallback registration = source.Callbacks[i];
            if (!registration.Removed)
            {
                _cancelCallbacks.Add(registration);
            }
        }

        source.Callbacks = null;
    }

    internal static CancellationCallback RegisterCallback(CancellationTokenSource source, Action callback)
    {
        EnterLock();
        PollExternalUnlocked();
        if (source.Disposed)
        {
            Unlock();
            throw new ObjectDisposedException("CancellationTokenSource");
        }

        if (source.Cancelled)
        {
            Unlock();
            callback();
            return null;
        }

        if (source.Callbacks == null)
        {
            source.Callbacks = new List<CancellationCallback>();
        }

        CancellationCallback registration = new CancellationCallback(callback);
        source.Callbacks.Add(registration);
        Unlock();
        return registration;
    }

    internal static void UnregisterCallback(CancellationTokenSource source, CancellationCallback registration)
    {
        if (source == null || registration == null)
        {
            return;
        }

        EnterLock();
        registration.Removed = true;
        if (source.Callbacks != null)
        {
            for (int i = 0; i < source.Callbacks.Count; i++)
            {
                if (source.Callbacks[i] == registration)
                {
                    source.Callbacks.RemoveAt(i);
                    break;
                }
            }
        }
        Unlock();
    }

    internal static void Enqueue(Action continuation)
    {
        EnterLock();
        if (_closed)
        {
            Unlock();
            return;
        }

        if (_ready == null)
        {
            _ready = new Queue<Action>();
        }

        _ready.Enqueue(continuation);
        NativeParallel.NotifyAll();
        Unlock();
    }

    internal static void RunUntil(Task task)
    {
        while (true)
        {
            Action next = null;
            EnterLock();
            PollExternalUnlocked();
            if (task.IsCompletedUnlocked)
            {
                Unlock();
                return;
            }

            if (_ready != null && _ready.Count > 0)
            {
                next = _ready.Dequeue();
                if (_ready.Count == 0)
                {
                    _ready = null;
                }

                Unlock();
                next();
                continue;
            }

            if (_closed)
            {
                Unlock();
                throw new InvalidOperationException("No continuation can complete the task.");
            }

            long deadline = NextDeadlineUnlocked();
            if (deadline >= 0)
            {
                NativeParallel.WaitMilliseconds(deadline - NativeParallel.NowMilliseconds());
                Unlock();
                continue;
            }

            if ((_external != null && _external.Count != 0) || (_files != null && _files.Count != 0) || (_net != null && _net.Count != 0) || NativeParallel.PendingWorkCount() > 0)
            {
                NativeParallel.Wait();
                Unlock();
                continue;
            }

            Unlock();
            throw new InvalidOperationException("No continuation can complete the task.");
        }
    }

    internal static void Register(Task task, Action continuation)
    {
        EnterLock();
        if (_closed)
        {
            Unlock();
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
            Unlock();
            return;
        }

        if (_waiting == null)
        {
            _waiting = new Queue<AsyncContinuation>();
        }

        _waiting.Enqueue(new AsyncContinuation(task, continuation));
        Unlock();
    }

    internal static void CompleteAndSchedule(Task task, Exception exception)
    {
        EnterLock();
        CompleteAndScheduleUnlocked(task, exception);
        Unlock();
    }

    internal static void CompleteAndScheduleUnlocked(Task task, Exception exception)
    {
        CompleteTaskUnlocked(task, exception);
        if (_whenAny == null)
        {
            return;
        }
        int i = 0;
        while (i < _whenAny.Count)
        {
            AsyncWhenAny registration = _whenAny[i];
            Task winner = FindCompleteTaskUnlocked(registration.Tasks);
            if (winner != null)
            {
                if (_retiredAny == null)
                {
                    _retiredAny = new List<AsyncWhenAny>();
                }
                _retiredAny.Add(registration);
                _whenAny.RemoveAt(i);
                registration.Result.SetResultValueUnlocked(winner);
                CompleteTaskUnlocked(registration.Result, null);
                i = 0;
            }
            else
            {
                i++;
            }
        }
    }

    private static void CompleteTaskUnlocked(Task task, Exception exception)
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
        EnterLock();
        _closed = true;
        if (_files != null)
        {
            FileOperation.Stop();
            PollFilesUnlocked();
            _files = null;
        }
        if (_net != null)
        {
            DnsOperation.Stop();
            PollNetUnlocked();
            _net = null;
        }
        Queue<AsyncContinuation> waiting = _waiting;
        Queue<Action> ready = _ready;
        List<AsyncExternalOperation> external = _external;
        Queue<AsyncExternalOperation> completed = _externalCompleted;
        List<CancellationTokenSource> cancellationTimers = _cancelTimers;
        List<AsyncWhenAny> any = _whenAny;
        _waiting = null;
        _ready = null;
        _external = null;
        _externalCompleted = null;
        _cancelTimers = null;
        _whenAny = null;
        NativeParallel.NotifyAll();
        Unlock();
        waiting = null;
        ready = null;
        external = null;
        completed = null;
        cancellationTimers = null;
        any = null;
    }
}

internal sealed class AsyncExternalOperation
{
    internal readonly Task Task;
    internal readonly long Deadline;
    internal readonly CancellationTokenSource Source;
    internal Exception Error;

    internal AsyncExternalOperation(Task task, long deadline, CancellationTokenSource source)
    {
        Task = task;
        Deadline = deadline;
        Source = source;
    }
}

internal sealed class AsyncWhenAny
{
    internal readonly Task[] Tasks;
    internal readonly Task<Task> Result;

    internal AsyncWhenAny(Task[] tasks, Task<Task> result)
    {
        Tasks = tasks;
        Result = result;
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
