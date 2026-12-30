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

The compiler discovers scheduler use after lowering transitive method bodies
and resolving generic implementations. When discovery reaches the scheduler,
its cleanup method is included and any additional queued lowering is drained.
This also covers native library shutdown and `--lower-all`. Synchronous
programs whose lowered types never reach the scheduler omit the managed
scheduler and its shutdown call. The remaining runtime shutdown and exception
handling follow their existing paths.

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

## Scheduler discovery verification

The Windows x64 full `-O2` harness passed 384 checks, including the new
synchronous and indirect-async IR checks, full lowering, async entry and
exception paths, async shutdown, and native library hosts. A separate native
library export started a suspended async method and returned to the C host.
Library shutdown finalised its saved object and reported
`alloc=7 dead=7 freed=7 live=0`.

The synchronous churn module contains 54 function definitions after this
change. Of those, 44 belong to `System` exception types (including teardown
functions), and 26 have no other direct symbol reference in the emitted IR.
This counts textual references within the module; runtime requirements and
indirect references must be considered before removing individual bodies.

A Windows x64 comparison used the Release compiler with .NET SDK 11.0.101,
`bench/churn.cs` and `bench/types.cs`, one warm-up compile, and five measured
compiles per mode. Native builds used `-O2` with a warm runtime object cache.
Both compiler versions used the same runtime optimisation settings.

| Measurement | Before | After |
|---|---:|---:|
| Emit-only median | 1,524.4 ms | 1,140.4 ms |
| Release native compile median | 2,767.0 ms | 1,360.3 ms |
| Verify native compile median | 2,993.1 ms | 1,400.7 ms |
| LLVM IR lines | 75,294 | 2,556 |
| LLVM IR bytes | 4,261,251 | 113,169 |
| LLVM function definitions | 942 | 54 |
| Release executable bytes | 1,442,816 | 851,968 |
| Verify executable bytes | 1,453,568 | 863,744 |

The resulting binaries printed `checksum=7199100000`. Verification builds
reported `alloc=1400360 dead=1400360 freed=1400360 live=0` and release builds
had no ARC accounting output.
