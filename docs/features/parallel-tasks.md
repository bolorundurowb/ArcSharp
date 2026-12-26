# Parallel tasks and selective atomic reference counting (M17)

ArcSharp supports parallel `Task.Run` execution on a native worker pool while
preserving non-atomic reference counting for thread-confined objects, mutable
C# reference fields, weak references, and synchronous deterministic
finalisation.

## Components

1. **[Publication protocol](parallel-tasks-publication.md) (M17.1)**:
   Monotonic `ARC_FLAG_SHARED` header bit (bit 34 of `weak`), iterative graph
   publication (`arc_publish`), release-fence ordering, and pre-store write
   barriers for shared fields, arrays, `WeakReference<T>`, and static roots.
2. **[Safe reference acquisition](parallel-tasks-safe-acquisition.md) (M17.2)**:
   Selective atomic reference counts on shared objects, 256-entry striped slot
   locks for concurrent strong/weak slot reads and replacements, and ABA-free
   weak promotion during finalisation (`ARC_FINALISE_BIAS`).
3. **[Native worker pool and unwinding](parallel-tasks-worker-pool.md) (M17.3)**:
   Lazy 4-worker OS pool (`runtime/arc_threads.inc`), `_Thread_local` pending
   exceptions (`arc_get_exception` / `arc_set_exception`) and destruction
   worklists (`g_pending`), synchronised `AsyncScheduler`, `Task.Run`,
   `Task.WhenAll`, and clean shutdown draining queued work before `arc_report()`.
4. **Verification and synchronisation primitives (M17.4)**:
   `System.Threading.Interlocked` (`Increment`, `Decrement`, `Add`, `Exchange`,
   `CompareExchange`, `Read`), `Environment.CurrentManagedThreadId`, and
   `ARC_SHARED_STATS=1` (`[arc-shared] retain=... release=...`).

## Supported synchronisation API

`Task.Run(Action)`, `Task.Run<T>(Func<T>)`, `Task.WhenAll(Task[])` and `Task.WhenAll(Task, Task)` support parallel jobs. `Environment.CurrentManagedThreadId` identifies the executing thread. `System.Threading.Interlocked` supports `int` and `long` overloads of `Increment`, `Decrement`, `Add`, `Exchange` and `CompareExchange`, and `long` `Read`. Locks, waits and concurrent collections are in [Synchronisation](synchronisation.md).

`Interlocked` operations protect the indicated integer location. Compound changes to collections and mutable application state need application-level coordination, or the concurrent collections. Direct OS thread creation remains outside this subset.

## Verification

- `samples/m17_parallel_verify.cs` demonstrates:
  - Overlapping CPU jobs on two distinct OS worker threads via an atomic
    `Interlocked` rendezvous (`tid1 != tid2`, both distinct from main).
  - Forced concurrent interleavings across four workers for publication,
    shared field/array slot replacement, `WeakReference<T>` promotion, and
    final release under `ARC_CHECK=1`.
  - Isolated exception delivery from concurrent failing and succeeding workers.
  - Finaliser thread identity: derived-before-base finalisation runs exactly
    once on the last-releasing worker thread.
- `samples/m17_confined_nonatomic.cs` verifies with `ARC_SHARED_STATS=1` that
  thread-confined single-threaded programs execute `[arc-shared] retain=0 release=0`.

## Throughput and single-thread overhead

- **Parallel throughput (Windows x64, `-O2`)**: four independent 50M-iteration
  CPU kernels completed in **162 ms** sequentially and **41 ms** across four
  `Task.Run` workers (**3.95x** speedup, matching checksums).
- **Single-thread overhead**: see the
  [M17 closeout medians](gc-comparison.md#m17-closeout-medians-18-december-2026).
  Peak memory and retain/release counts are unchanged from M16, and confined
  objects perform zero atomic refcount operations.
