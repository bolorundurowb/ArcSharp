---
title: Delegates, events and async
description: Single and multicast delegates, lambdas, nested closures, local functions, field-like events, and async/await and parallel tasks in ArcSharp.
---

# Delegates, events and async

ArcSharp supports callbacks, closures, events, and cooperative asynchronous methods using ordinary ARC-owned heap objects. Because closures and event subscriptions hold strong references, understanding how they interact with reference counting is essential for avoiding leaks.

## Delegates

Both custom `delegate` declarations (generic and non-generic) and the standard `System.Action`, `System.Func`, and `System.Predicate<T>` types are supported.

- Bind a delegate from a static or instance method group, a local function, or a lambda.
- Combine and remove handlers with `+`, `-`, `+=`, and `-=`, compare delegates with `==` and `!=`, and invoke with `d(...)` or `d?.Invoke(...)`.
- A multicast delegate is an immutable linked list of handler nodes; invoking it runs each handler in order and returns the value of the last handler.
- A delegate holds a **strong reference** to its target object (or closure environment). When the last reference to the delegate is released, the target is released as well.

```csharp Multicast delegates
using System;

delegate int Transform(int value);

class Multiplier
{
    public int Factor;
    public Multiplier(int factor) { Factor = factor; }
    public int Apply(int x) => x * Factor;
}

class Program
{
    static void Main()
    {
        var m = new Multiplier(3);
        Transform t = m.Apply;
        t += x => x + 10;
        Console.WriteLine(t(4)); // 14 (last handler's return value)
    }
}
```

Limits (`ARC3001`): delegates cannot bind to library methods or struct instance methods, and lambdas cannot take `ref` or `out` parameters.

## Lambdas, closures, and local functions

Expression and block lambdas can be nested and can capture local variables, `foreach` iteration variables (fresh cell per iteration), by-value parameters, and class receivers (`this`). Captured variables live in ARC-managed capture cells so they stay alive as long as the closure does.

Synchronous local functions support recursion (including mutual recursion), generic specialisation, `ref`/`out`/`in` parameters, and conversion to delegates. Anonymous `delegate(...) { ... }` methods are rejected with `ARC3001`.

### Closure capture cycles

Because a closure holds strong references to captured variables and `this`, storing a lambda inside a field of the object it captures forms a strong cycle:

```csharp Capture cycle (warns ARC3100 and leaks)
using System;

class Publisher
{
    public Action OnTick;

    public void Wire()
    {
        // Publisher -> OnTick (delegate) -> closure -> this (Publisher)
        OnTick = () => Console.WriteLine(this);
    }
}
```

`ARC3100` warns when a lambda or event handler captures its owner into a delegate or event field. Break the cycle by capturing a `WeakReference<Publisher>` instead, or by clearing the delegate field (`OnTick = null;`) when done.

## Events

Classes can declare non-virtual field-like events (instance or static) with `+=` and `-=`:

```csharp Field-like event
using System;

class Button
{
    public event Action Clicked;

    public void Press()
    {
        Clicked?.Invoke();
    }
}
```

Custom `add`/`remove` accessors, `virtual`/`abstract`/`override`/`extern` events, and events on interfaces or structs report `ARC3001`.

## `async` and `await`

ArcSharp supports `async` class methods returning `Task`, `Task<T>`, or `ValueTask`, with cooperative suspension and optional parallel worker jobs.

```csharp Cooperative async method and Task<int> Main
using System;
using System.Threading.Tasks;

class Program
{
    static async Task<int> ComputeAsync()
    {
        await Task.Yield();
        return 42;
    }

    static async Task Main()
    {
        int value = await ComputeAsync();
        Console.WriteLine(value);
    }
}
```

Both `Main()` and `Main(string[] args)` can return `Task` or `Task<int>`. The runtime drives the scheduler until the entry task completes. A `Task<int>` supplies the process exit code.

### Supported async library surface

| Type | Supported members |
|---|---|
| `Task` | `IsCompleted`, `IsCanceled`, `GetAwaiter()`, `Task.CompletedTask`, `Task.FromResult<T>(T)`, `Task.Yield()`, `Task.Run(Action)`, `Task.Run<T>(Func<T>)`, `Task.WhenAll(Task[])`, `Task.WhenAll(Task, Task)`, `Task.WhenAny(Task[])`, `Task.Delay(int)`, `Task.Delay(TimeSpan)` and cancellation-token delay overloads |
| `Task<T>` | `IsCompleted`, `GetAwaiter()` |
| `ValueTask` | `ValueTask(Task)`, `ValueTask.CompletedTask`, `AsTask()`, `GetAwaiter()` |
| `ValueTask<T>` | `ValueTask(T)`, `ValueTask(Task<T>)`, `AsTask()`, `GetAwaiter()` |
| `IAsyncDisposable` | `ValueTask DisposeAsync()` |

### State machine ownership and exceptions

- Each `async` method is lowered to an ARC-managed state machine. Suspended locals are stored in ordinary ARC fields and cleared on resumption.
- An `await` on an already completed task continues synchronously; `await Task.Yield()` suspends and queues the continuation.
- Exceptions thrown across an `await` are captured on the task and rethrown at the await site, where `try`/`catch`/`finally` handles them normally (including awaited `catch` and `finally` blocks).
- `await using` works on reference types implementing `IAsyncDisposable` and awaits `DisposeAsync()` on normal exit, `return`, loop exit, and exception unwinding.
- At program exit or native library shutdown, any remaining queued continuations are released so their saved locals are reclaimed (`live=0`). The compiler includes scheduler cleanup when transitive lowering reaches the scheduler.

## Parallel tasks

`Task.Run(Action)`, `Task.Run<T>(Func<T>)`, `Task.WhenAll(Task[])` and `Task.WhenAll(Task, Task)` support parallel jobs. `Environment.CurrentManagedThreadId` identifies the executing thread. `System.Threading.Interlocked` supports `int` and `long` overloads of `Increment`, `Decrement`, `Add`, `Exchange` and `CompareExchange`, and `long` `Read`. `Monitor`, `lock`, `Volatile`, `SemaphoreSlim`, `TaskCompletionSource<T>` and the concurrent collections are listed on the [core library](/core-library#synchronisation) page.

ArcSharp supports parallel tasks on a lazy four-worker native pool. Thread-confined objects use non-atomic counts. Before a worker can observe an object, the runtime publishes its reachable graph and switches its counts to synchronised operations for the rest of its lifetime. Shared reference slots coordinate reads, retains and replacement; weak promotion coordinates with finalisation. Applications must still synchronise compound mutations of shared data. Direct OS thread management is outside the supported subset. See [Memory model](/memory-model#parallel-task-contract) and [Verification](/verification#m17-parallel-tasks).

## Timers

`Task.Delay(int)` and `Task.Delay(TimeSpan)` use a monotonic scheduler deadline without occupying a CPU worker. Zero milliseconds completes immediately, minus one remains pending indefinitely and other negative integral durations or durations above 4,294,967,294 milliseconds are rejected. Expired deadlines are processed by the scheduler or when `Task.IsCompleted` is queried. Pending tasks are released when the scheduler shuts down.

## Cancellation and task composition

`CancellationTokenSource` provides `Token`, `Cancel`, `CancelAfter(int)` and `Dispose`. A token exposes `None`, `CanBeCanceled`, `IsCancellationRequested`, `ThrowIfCancellationRequested()` and `Register`. Awaiting a cancelled delay raises `TaskCanceledException`, which derives from `OperationCanceledException`. `Task.IsCanceled` reports the terminal cancellation state. Timer expiry and cancellation are serialised under the scheduler lock. Callbacks run after that lock is released. Disposing a source removes its cancellation deadline; it does not cancel its outstanding delays.

`Task.WhenAny(Task[])` returns the first completed input task, including a faulted or cancelled task. `Task.WhenAll` waits for every input, and then raises the first fault in input order or, if there is no fault, the first cancellation exception. Both snapshot the supplied tasks. Completed composition registrations release their roots outside the scheduler lock.

### Async limits

- Custom awaitables, `async void`, async lambdas, async local functions, async iterators (`IAsyncEnumerable<T>`), and async methods in structs are rejected (`ARC3001`). `ValueTask<T>` can be awaited. Async methods still return `Task`, `Task<T>` or `ValueTask`.
- Some `await` placements inside complex expressions—such as the right operand of `??`, a field or array-element assignment value, or a call argument following a non-constant argument or an explicit receiver—are not supported. Assign the `await` result to a local variable first.

## Asynchronous file operations

File reads, writes and flushes use a bounded, separate native executor. The
scheduler applies completions and resumes awaiting tasks. See [asynchronous
streams](/core-library#asynchronous-streams) for supported methods and limits.
