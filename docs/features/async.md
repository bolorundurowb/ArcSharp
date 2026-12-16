# Async methods and tasks

ArcSharp runs async methods and their continuations on a single thread. An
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
| `Task` | `IsCompleted`, `GetAwaiter()`, `CompletedTask`, `FromResult<T>(T)`, `Yield()` |
| `Task<T>` | `IsCompleted`, `GetAwaiter()` |
| `ValueTask` | `ValueTask(Task)`, `CompletedTask`, `AsTask()`, `GetAwaiter()` |
| `IAsyncDisposable` | `ValueTask DisposeAsync()` |

The task awaiters expose `IsCompleted`, `OnCompleted(Action)` and `GetResult()`.
A direct `GetResult()` call on a pending task runs ready continuations until
that task completes.

The [verification suite](../verification.md) checks both the observable output
and ARC accounting for suspension, resumption, fault propagation and
asynchronous disposal.

## Limits

The supported awaitables are `Task`, `Task<T>`, `ValueTask` and the value
returned by `Task.Yield()`. The task library is cooperative and single-threaded.
Custom awaitables, `ValueTask<T>`, async lambdas, async local functions,
async iterators, `async void` and async struct methods are outside this subset.
`await using` requires a reference type implementing `IAsyncDisposable`.

An `await` can appear in returns, local initialisers, loop conditions and
updates, and supported binary and conditional expressions. Some placements
remain unsupported, including a `??` right operand, a field or element
assignment value, and call arguments following a nonconstant argument or an
explicit receiver such as a local variable. Store the awaited result in a
local before using it in those expressions.
