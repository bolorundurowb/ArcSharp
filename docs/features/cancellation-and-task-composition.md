# Cancellation and task composition (M18.2)

ArcSharp supports the following subset of task cancellation and composition:

- `CancellationToken.None`, `CanBeCanceled`, `IsCancellationRequested` and
  `ThrowIfCancellationRequested()`.
- `CancellationTokenSource()` with `Token`, `IsCancellationRequested`,
  `Cancel()`, `CancelAfter(int)` and `Dispose()`.
- `Task.Delay(int, CancellationToken)` and `Task.Delay(TimeSpan, CancellationToken)`.
- `OperationCanceledException`, `TaskCanceledException` and `Task.IsCanceled`.
- `Task.WhenAny(Task[])`, returning `Task<Task>`, and `Task.WhenAll(Task[])`
  and `Task.WhenAll(Task, Task)`.

## Cancellation and timing

A token holds a strong reference to its source. The default token and
`CancellationToken.None` cannot be cancelled. Calling `Cancel()` synchronously
marks the source cancelled and completes its pending delays with a
`TaskCanceledException` carrying the token. Cancellation is idempotent.
`ThrowIfCancellationRequested()` raises `OperationCanceledException` with the
same token. A delay submitted with an already cancelled token returns a
cancelled task, including a zero delay.

`CancelAfter(int)` is a monotonic scheduler deadline; calling it again
replaces the previous deadline. Minus one disables the scheduled cancellation.
Values below minus one raise `ArgumentOutOfRangeException`. An expired
cancellation deadline is processed by the scheduler or by checking task or
token status. If both the delay and the cancellation deadline have elapsed
when the scheduler polls, the earlier deadline wins, with cancellation winning
on equal deadlines. A completed delay has one terminal outcome.

Disposing a source removes its timer and prevents later `Cancel()`,
`CancelAfter()` and `Token` access, which raise `ObjectDisposedException`.
Disposal itself does not cancel outstanding delays. Existing tokens preserve
the cancellation state. `CancellationToken.Register` runs callbacks after the
scheduler unlocks. See [Synchronisation](synchronisation.md).

The scheduler's existing mutex serialises registration, cancellation, expiry
and outcome publication. The scheduler owns pending delay records and timed
cancellation sources. A source does not own registered tasks, so registering a
cancellable delay cannot create a strong cycle with its source. Completed
records are removed from the pending table and released after unlocking.
A task which completes with an `OperationCanceledException` (including a derived
`TaskCanceledException`) is marked cancelled, and awaiting it raises that
exception. A cancellation exception may therefore also propagate through an
async method or worker task.

## Composition

`WhenAny` snapshots the input array. It completes successfully with the first
completed input task, regardless of that task's outcome. If several inputs
are already complete when registered, the first in array order wins. Await
that task separately to observe its result, fault or cancellation. Once a
winner is chosen, the scheduler removes the composition registration and
releases its references to the other inputs outside the mutex. It leaves
independent losing tasks running. Nested composition is resolved iteratively.

`WhenAll` snapshots its inputs and waits for every task, even if an earlier
input faults or is cancelled. After all tasks terminate, it raises the first
non-cancellation exception in array order, if any, or the first cancellation
exception if there was one. It succeeds when all inputs succeed. An empty
array succeeds immediately. `WhenAny` requires at least one input. Both APIs
reject null arrays or null elements. Aggregate fault objects and the broader
.NET task overloads remain outside this subset.

`Task<Task>` requires the frontend to defer the layout of a derived type
whose base is still being populated, including the case where a base member
returns a derived generic instantiation. The deferred layout pass now checks
base dependencies as well as inline struct fields before finishing layout.

## Verification

The harness exercises cancellation before submission, immediate and timed
cancellation, replacement and disposal of cancellation sources, token identity,
and completion versus cancellation across workers. The composition fixture
checks winning task identity, snapshots, faults taking precedence over mixed
cancellation, and waiting for all inputs after a fault. All three fixtures
check observable output and balanced ARC accounting.
