# Synchronisation and concurrent collections

M19 step 6 adds locks, scalar atomics, waits, task completion, cancellation
callbacks and lock-based concurrent collections on the M17 worker pool.

## Atomics

`Interlocked` now includes `long` overloads of `Exchange`, `CompareExchange`
and `Decrement`, as well as the earlier `int` operations and `long`
`Increment`, `Add` and `Read`.

`Volatile.Read` and `Volatile.Write` cover `int`, `long` and class or string
references. A volatile reference read retains its value under the same striped slot lock
used for ordinary shared reference access. A write publishes the new value
before transferring ownership and releases the displaced value after unlocking.

## Monitor and `lock`

`Monitor.Enter`, `Exit`, `TryEnter`, `Wait` and `Pulse` use a runtime table
keyed by object identity. A lock is re-entrant on the owning thread. `Exit`
or `Pulse` from a thread that does not own the lock raises
`SynchronizationLockException`. A null object raises `ArgumentNullException`.

The compiler lowers `lock (gate) { body }` to `Monitor.Enter`, then a
`try`/`finally` that calls `Monitor.Exit`. The `finally` runs on a normal
exit, a `return` and an exception. `Enter` publishes the lock object before
another thread can observe it.

`Monitor.Wait` releases the lock, waits for `Pulse`, and reacquires it. The
caller must own the lock exactly once. Waiters receive an explicit pulse,
so an ordinary lock release or spurious native wake-up cannot satisfy a wait.
The monitor entry is removed when its object is destroyed, including when a
caller has entered a monitor on a temporary object.

## Semaphore, completion and cancellation

`SemaphoreSlim` supports `Wait`, `WaitAsync`, `Release` and `Dispose`,
including a cancellation token. A waiter that is cancelled or disposed does
not consume a permit. `Release` completes waiting tasks after it drops the
semaphore lock.

`TaskCompletionSource<T>` completes its task once. The completion runs after
the source drops its own lock, so a continuation is not invoked while that
lock is held.

`CancellationToken.Register` returns a disposable
`CancellationTokenRegistration`. Callbacks run after the scheduler unlocks.
A callback registered on an already cancelled token runs immediately on the
registering thread. Disposing the registration removes a callback that has
not started.

## Concurrent collections

`ConcurrentQueue<T>`, `ConcurrentStack<T>` and `ConcurrentDictionary<TKey,TValue>`
live in `System.Collections.Concurrent` and use one `Monitor` lock per instance. `GetOrAdd` runs the factory outside that
lock. If two threads miss the same key, the factory can run more than once
and only one result is stored.

User callbacks, managed continuations and last releases do not run while a
non-reentrant internal lock is held.

## Verification

`samples/m19_sync.cs` exchanges 64-bit values, contends on `lock` from four
workers, checks re-entrancy, waits on a semaphore, cancels a wait, completes
a task, runs a cancellation callback, and moves items through the concurrent
collections. It prints `m19 sync PASS`. Worker timing can change the
allocation count, so the harness checks that `live` is 0 and that `dead`
and `freed` match `alloc`.
