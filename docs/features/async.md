# Async methods and tasks

ArcSharp uses cooperative async state machines and supports parallel jobs through `Task.Run`. An
async method starts running when called and returns its task when it finishes
or reaches an incomplete awaitable. An await of an already completed task
continues immediately. `Task.Yield()` forces a suspension and queues the
continuation.

```csharp
using System.Threading.Tasks;

class Program
{
    static async Task<int> Value()
    {
        await Task.Yield();
        return 42;
    }

    static async Task Main()
    {
        var value = await Value();
        Console.WriteLine(value);
    }
}
```

The program prints `42`. Both `Main()` and `Main(string[] args)` can return
`Task` or `Task<int>`. The native entry point drives the scheduler until the task
completes. For `Task<int>`, the result is the process exit code.

## Ownership and exceptions

The compiler lowers each async method to an ARC-managed state machine. At a
suspension point, the state machine saves its locals in ordinary ARC fields.
On resumption it restores the locals and continues at the await site. The
scheduler owns suspended and ready continuations in separate queues. A task
can be kept by a suspended method without forming a cycle with its own
continuation. Completed tasks carry their result or exception. Awaiting a
faulted task raises its exception at the await site, where an enclosing
`catch` can handle it. At program exit, the scheduler releases queued work.

`await using` invokes asynchronous disposal when control leaves the resource
scope, including a return or an exception. A disposal failure replaces a
pending exception from the body, as with `finally`. `DisposeAsync()` is an
explicit cleanup operation. ARC finalisation still runs at the last strong
release.

The compiler saves every local conservatively and clears the saved fields
when the state machine resumes. Async cleanup saves pending returns and
exceptions in those same locals, so `DisposeAsync()` and `finally` can suspend.

## Library surface

| Type | Members |
|---|---|
| `Task` | `IsCompleted`, `IsCanceled`, `GetAwaiter()`, `CompletedTask`, `FromResult<T>(T)`, `Yield()`, `Run(Action)`, `Run<T>(Func<T>)`, `WhenAll(Task[])`, `WhenAll(Task, Task)`, `WhenAny(Task[])`, `Delay(int)`, `Delay(TimeSpan)` and cancellation-token delay overloads |
| `Task<T>` | `IsCompleted`, `GetAwaiter()` |
| `ValueTask` | `ValueTask(Task)`, `CompletedTask`, `AsTask()`, `GetAwaiter()` |
| `ValueTask<T>` | `ValueTask(T)`, `ValueTask(Task<T>)`, `AsTask()`, `GetAwaiter()` |
| `IAsyncDisposable` | `ValueTask DisposeAsync()` |

The task awaiters expose `IsCompleted`, `OnCompleted(Action)` and `GetResult()`.
A direct `GetResult()` call on a pending task runs ready continuations until
that task completes.

The [verification suite](../verification.md) checks both the observable output
and ARC accounting for suspension, resumption, fault propagation and
asynchronous disposal.

## Parallel execution

`Task.Run(Action)`, `Task.Run<T>(Func<T>)`, `Task.WhenAll(Task[])` and `Task.WhenAll(Task, Task)` support parallel jobs. `Environment.CurrentManagedThreadId` identifies the executing thread. `System.Threading.Interlocked` supports `int` and `long` overloads of `Increment`, `Decrement`, `Add`, `Exchange` and `CompareExchange`, and `long` `Read`. See [Synchronisation](synchronisation.md) for locks, waits and concurrent collections.

ArcSharp supports parallel tasks on a lazy four-worker native pool. Thread-confined objects use non-atomic counts. Before a worker can observe an object, the runtime publishes its reachable graph and switches its counts to synchronised operations for the rest of its lifetime. Shared reference slots coordinate reads, retains and replacement; weak promotion coordinates with finalisation. Applications must still synchronise compound mutations of shared data. See [Parallel tasks](parallel-tasks.md).

## Timers

`Task.Delay(int)` and `Task.Delay(TimeSpan)` wait through the scheduler without
occupying worker threads. See [Async timers and external completion](async-timers.md).

## Cancellation and task composition

A delay can accept a `CancellationToken` from a `CancellationTokenSource`.
Awaiting a cancelled task raises a cancellation exception. `Task.WhenAny`
returns the winning task, while `Task.WhenAll` waits for all of its inputs.
See [Cancellation and task composition](cancellation-and-task-composition.md).

## Limits

The supported awaitables are `Task`, `Task<T>`, `ValueTask`, `ValueTask<T>`
and the value returned by `Task.Yield()`. Parallel jobs use the [native worker pool](parallel-tasks-worker-pool.md).
Custom awaitables, async lambdas, async local functions,
async iterators, `async void` and async struct methods are outside this subset.
Async methods still return `Task`, `Task<T>` or `ValueTask`.
`await using` requires a reference type implementing `IAsyncDisposable`.

An `await` can appear in returns, local initialisers, loop conditions and
updates, and supported binary and conditional expressions. Some placements
remain unsupported, including a `??` right operand, a field or element
assignment value, and call arguments following a nonconstant argument or an
explicit receiver such as a local variable. Store the awaited result in a
local before using it in those expressions.
