# Async timers and external completion (M18.1)

`Task.Delay(int millisecondsDelay)` and `Task.Delay(TimeSpan delay)` create
awaitable tasks. A zero delay completes immediately. A delay of minus one
millisecond remains pending indefinitely. Other negative integral millisecond
values and values above 4,294,967,294 milliseconds raise
`ArgumentOutOfRangeException`. A `TimeSpan` is truncated to whole milliseconds.

## Scheduler and lifetime

The scheduler keeps pending external tasks and their deadlines in a list. An
external producer can post a task outcome into the completion queue. Expired
timers post through the same queue; the scheduler consumes the outcome once,
marks the task complete and schedules registered continuations. The deadline
of an external request without a timer is minus one. Pending entries own their
tasks until completion or scheduler shutdown. Completion entries own their tasks
and errors until consumed. Producers sharing managed objects across workers
follow the M17 publication protocol.

Native monotonic milliseconds come from `GetTickCount64` on Windows and
`CLOCK_MONOTONIC` on Linux and macOS. The scheduler checks pending work and the
nearest deadline while holding its existing lock. It waits on the existing
condition variable, using a monotonic absolute timeout on Linux and relative
timeouts on Windows and macOS. Waking from notifications or timeouts always
rechecks the queues. This avoids the lost wake-up between inspecting pending
work and sleeping. Timers use no worker threads. Timer completion is cooperative:
`RunUntil` and `Task.IsCompleted` process expired deadlines. A timer callback
never executes user code on an I/O or timer thread.

Shutdown detaches the pending and completion queues, then drops their roots
outside the scheduler lock. [Cancellation and task composition](cancellation-and-task-composition.md)
extends the same scheduler in M18.2. Native file requests will use the external
completion protocol in M18.3.

## Verification

`samples/m18_timers.cs` exercises zero, invalid, finite and infinite delays,
cooperative progress, and cleanup of an abandoned infinite delay. The
`samples/m18_timer_workers.cs` rendezvous holds four CPU workers until a timer
completes on the scheduler, establishing that a delay needs no free worker.
Both run with `ARC_CHECK=1` in the harness and check balanced ARC accounting
without fixing the number of scheduling interleavings. The timer-only fixture
also checks zero shared reference-count operations.
