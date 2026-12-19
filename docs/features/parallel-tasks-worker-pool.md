# Parallel tasks: native worker pool and unwinding (M17.3)

M17 step 3 adds a portable native worker pool for `Task.Run` and `await`,
thread-local exception and destruction isolation, synchronised task completion,
and clean shutdown draining queued work.

## Supported APIs

- `Task.Run(Action action)`
- `Task.Run<T>(Func<T> function)`
- `Task.WhenAll(Task[] tasks)` and `Task.WhenAll(Task task1, Task task2)`
- `await` on tasks completed by worker threads, including exception propagation
  across threads.

## Runtime architecture (`runtime/arc_threads.inc`)

- **Lazy worker pool**: four OS worker threads (`CreateThread` / `SRWLOCK` /
  `CONDITION_VARIABLE` on Windows; `pthread_create` / `pthread_mutex_t` /
  `pthread_cond_t` on Linux and macOS) start on the first `arc_worker_enqueue`.
  Single-threaded programs spawn no threads and pay no synchronisation cost.
- **Publication before handoff**: starting the pool calls
  `arc_publish_all_roots()`, and every enqueued work delegate is published via
  `arc_publish` before being pushed to the work queue.
- **Per-worker isolation**:
  - `arc_exception` is `_Thread_local`, accessed from compiled code via
    `arc_get_exception()` and `arc_set_exception(void*)` so LLVM IR has no
    platform-specific TLS ABI dependency.
  - The iterative destruction worklist (`g_pending`, `g_pending_len`,
    `g_pending_cap`, `g_in_teardown`) is `_Thread_local` and freed when each
    worker exits.
- **Synchronised completion**: `AsyncScheduler` coordinates task completion,
  continuation registration, and `RunUntil` waiting under `arc_sched_lock` /
  `arc_sched_wait` / `arc_sched_notify_all`.
- **Clean shutdown**: `main` (and `arc_unhandled`) calls `arc_worker_shutdown()`
  before clearing the async scheduler and calling `arc_report()`. Shutdown
  waits until all queued and active work items finish, joins all worker
  threads, and frees thread-local worklist buffers.
- **M15 native library boundary**: `arc_library_begin` and `arc_library_end`
  remain unchanged; native library exports keep the existing single-thread
  entry contract.

## Verification

`samples/m17_worker_pool.cs` runs concurrent `Task.Run<T>` jobs, verifies
exception propagation from a worker thread, checks derived-before-base
finalisation on the last-releasing worker thread, and verifies clean shutdown
with `alloc == dead == freed` and `live=0` under `ARC_CHECK=1`.
