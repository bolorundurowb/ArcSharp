# Overlapped file operations

M18.3 and M18.4 add the byte-array asynchronous stream methods, asynchronous
disposal, stream copying and file convenience helpers:

- `ReadAsync(byte[], int, int)` and `ReadAsync(byte[], int, int, CancellationToken)`
- `WriteAsync(byte[], int, int)` and `WriteAsync(byte[], int, int, CancellationToken)`
- `FlushAsync()` and `FlushAsync(CancellationToken)`
- `CopyToAsync(Stream[, int][, CancellationToken])`
- `DisposeAsync()` through `IAsyncDisposable` on `Stream`, `FileStream` and `MemoryStream`
- `File.ReadAllBytesAsync`, `WriteAllBytesAsync`, `ReadAllTextAsync` and `WriteAllTextAsync` with cancellation-token overloads

They return ordinary tasks and are available through `Stream`, `FileStream`
and `MemoryStream`. Memory streams perform the operation synchronously and
return a completed, faulted or cancelled task. File-stream flush follows the
existing unbuffered synchronous flush behaviour.

## Ownership and scheduling

A lazy executor with two native threads services at most 64 outstanding
requests, including completed requests that have yet to be consumed. The
executor is independent of the four CPU task workers. When capacity is
exhausted, submission raises `IOException`. A synchronous application starts
no I/O workers.

Each file stream reserves its handle for one operation at a time. Conflicting
reads, writes, seeks, length or position accesses and flushes raise
`InvalidOperationException` while the stream is busy. Independent streams
can overlap. Calling `Dispose()` or `DisposeAsync()` while an operation is
pending marks the stream disposed for new submissions (`ObjectDisposedException`),
cancels queued work and keeps the native handle open until any active native
call finishes. `Dispose()` waits on the scheduler condition variable without
holding the lock; `DisposeAsync()` returns a `ValueTask` that completes when
the handle is closed. Both close the native handle exactly once.

Writes take a native copy of the selected byte range before submission. Reads
use native staging storage and copy only the bytes actually read into the
requested slice when the scheduler applies completion. The caller must avoid
concurrent accesses to a read destination until completion. A write buffer may
be reused after the submission returns. The task, stream, buffer and
cancellation token are retained by the scheduler's pending-operation list.
Workers never access managed objects.

The scheduler mutex serialises request submission, worker claims, queued
cancellation and completion publication. A worker releases it before making
an OS call. Worker completion wakes the scheduler's condition variable. The
scheduler copies read results, sets the task outcome and releases the
operation's roots after unlocking. Synchronous I/O errors are thread-local
and native asynchronous requests carry their own error code.

Cancellation received before submission produces a cancelled task. Cancellation
of a queued request removes it from the queue and completes its task as
cancelled. After a worker claims a request, cancellation permits the native
call to finish. Reads return their actual byte count, including short reads
and zero at EOF. Writes continue until the requested range is written or an
error occurs. Previously written bytes can remain after a failure.
Shutdown cancels queued requests and joins workers before freeing their
staging records and managed roots.

## Verification

The `async_files` sample exercises independent streams, buffer slices,
short reads, EOF, flush, cancellation and memory streams. A verification-only
gate holds the first native worker claims until three requests have been
submitted, allowing the fixture to check a pending write, timer progress,
busy-stream rejection and queued cancellation deterministically. The normal
native verification harness checks that all allocation, destruction and free counts agree, with zero
live objects and `ARC_CHECK=1`. Continuation allocations vary with native
completion timing.

The `async_files_workers` fixture keeps all four CPU task workers occupied
while a file write and read complete, and checks the write snapshot.
