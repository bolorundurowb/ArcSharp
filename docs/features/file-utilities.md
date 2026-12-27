# File and stream utilities

M19 step 4 extends the M16 file APIs with copy, move, append, path
normalisation, temporary files, current-directory access and extra stream
operations.

## Files and directories

| Member | Behaviour |
|---|---|
| `File.Copy(source, dest)` | Copies through streams. An existing destination raises `IOException`. |
| `File.Copy(source, dest, overwrite)` | Replaces the destination when `overwrite` is true. Copying onto the same file raises `IOException` before truncation. |
| `File.Move(source, dest)` | Renames the file. An existing destination raises `IOException`. |
| `File.Move(source, dest, overwrite)` | Replaces the destination when `overwrite` is true. |
| `File.AppendAllText` | Appends UTF-8 or the supplied encoding. Creates the file when it is missing. |
| `File.AppendAllBytes` | Appends the byte array. Creates the file when it is missing. |
| `Directory.Move` | Renames a directory on the same volume. |
| `Directory.GetCurrentDirectory` | Returns the process current directory. |
| `Directory.SetCurrentDirectory` | Changes the process current directory. |
| `Environment.CurrentDirectory` | Reads and writes the same current directory. |

On Windows, `File.Move` can cross volumes. On Unix, a cross-device rename
falls back to copy and delete. `Directory.Move` requires the same volume.
A missing source raises `FileNotFoundException`. Access failures raise
`UnauthorizedAccessException` or `IOException`.

## Paths

| Member | Behaviour |
|---|---|
| `Path.GetFullPath` | Combines a relative path with the current directory and collapses `.` and `..`. The result is lexical. Symbolic links are not resolved. |
| `Path.GetTempPath` | Returns the platform temporary directory, including a trailing separator. |
| `Path.GetRandomFileName` | Returns an 8.3 name from a new GUID. It does not create a file. |
| `Path.GetTempFileName` | Creates an empty file in the temporary directory and returns its path. |
| `Path.ChangeExtension` | Replaces the extension. A null path returns null. A null extension removes the extension. |
| `Path.GetRelativePath` | Returns a path from one location to another after `GetFullPath`. When the full paths do not share a prefix, the result is the full destination path. |

Windows paths use `\`. Unix paths use `/`. Comparisons follow the platform
path strings after `GetFullPath`.

## Streams

`Stream.SetLength` truncates or extends a stream. `FileStream` requires write
access. `MemoryStream` grows its buffer and clears new bytes.

`Stream.CopyTo(destination)` and `CopyTo(destination, bufferSize)` copy until
the source returns zero.

`Stream.ReadAsync(Memory<byte>[, CancellationToken])` returns `ValueTask<int>`.
`Stream.WriteAsync(ReadOnlyMemory<byte>[, CancellationToken])` returns
`ValueTask`. The default implementation copies through a scratch array. The
async helper keeps the `Memory<byte>` or `ReadOnlyMemory<byte>` alive until
the operation completes, including when the token is already cancelled.
A cancelled token raises `OperationCanceledException`.

`ValueTask<T>` can be awaited. Async methods still return `Task`, `Task<T>`
or `ValueTask`.

## Verification

`samples/m19_files.cs` copies, overwrites and moves files, appends text,
moves a directory, resolves relative and rooted paths, creates and deletes a
temporary file, truncates a stream, copies to a `MemoryStream`, reads and
writes `Memory<byte>`, checks EOF, cancels a memory read, and restores the
current directory. It prints `m19 files PASS`.
