using System.Threading.Tasks;

namespace System.Runtime.CompilerServices;

[AttributeUsage(AttributeTargets.Struct)]
public sealed class AsyncMethodBuilderAttribute : Attribute
{
    public AsyncMethodBuilderAttribute(Type builderType)
    {
    }
}

// Roslyn requires the builders when emitting CIL against the reference
// assembly. ArcSharp supplies its own state machine and never uses them.
public interface IAsyncStateMachine
{
    void MoveNext();
    void SetStateMachine(IAsyncStateMachine stateMachine);
}

public struct AsyncTaskMethodBuilder
{
    public static AsyncTaskMethodBuilder Create() => throw new NotSupportedException();

    public Task Task => throw new NotSupportedException();

    public void SetResult() => throw new NotSupportedException();

    public void SetException(Exception exception) => throw new NotSupportedException();

    public void SetStateMachine(IAsyncStateMachine stateMachine) => throw new NotSupportedException();

    public void Start<TStateMachine>(ref TStateMachine stateMachine)
        where TStateMachine : IAsyncStateMachine => throw new NotSupportedException();

    public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : INotifyCompletion
        where TStateMachine : IAsyncStateMachine => throw new NotSupportedException();

    public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : ICriticalNotifyCompletion
        where TStateMachine : IAsyncStateMachine => throw new NotSupportedException();
}

public struct AsyncTaskMethodBuilder<T>
{
    public static AsyncTaskMethodBuilder<T> Create() => throw new NotSupportedException();

    public Task<T> Task => throw new NotSupportedException();

    public void SetResult(T result) => throw new NotSupportedException();

    public void SetException(Exception exception) => throw new NotSupportedException();

    public void SetStateMachine(IAsyncStateMachine stateMachine) => throw new NotSupportedException();

    public void Start<TStateMachine>(ref TStateMachine stateMachine)
        where TStateMachine : IAsyncStateMachine => throw new NotSupportedException();

    public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : INotifyCompletion
        where TStateMachine : IAsyncStateMachine => throw new NotSupportedException();

    public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : ICriticalNotifyCompletion
        where TStateMachine : IAsyncStateMachine => throw new NotSupportedException();
}

public struct AsyncValueTaskMethodBuilder
{
    public static AsyncValueTaskMethodBuilder Create() => throw new NotSupportedException();

    public ValueTask Task => throw new NotSupportedException();

    public void SetResult() => throw new NotSupportedException();

    public void SetException(Exception exception) => throw new NotSupportedException();

    public void SetStateMachine(IAsyncStateMachine stateMachine) => throw new NotSupportedException();

    public void Start<TStateMachine>(ref TStateMachine stateMachine)
        where TStateMachine : IAsyncStateMachine => throw new NotSupportedException();

    public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : INotifyCompletion
        where TStateMachine : IAsyncStateMachine => throw new NotSupportedException();

    public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : ICriticalNotifyCompletion
        where TStateMachine : IAsyncStateMachine => throw new NotSupportedException();
}
