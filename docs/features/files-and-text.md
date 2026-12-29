# Files and text

ArcSharp supports portable file I/O, path composition, directory enumeration,
UTF-8 encoding, integer `TryParse`, and ordinal string comparisons. These APIs
are delivered as part of M16 step 2.

## Supported APIs

### Path composition (`System.IO.Path`)

- `Path.DirectorySeparatorChar`, `Path.AltDirectorySeparatorChar`
- `Path.Combine` (2, 3, 4 arguments and `params string[]`)
- `Path.GetFileName`, `Path.GetFileNameWithoutExtension`, `Path.GetExtension`,
  `Path.GetDirectoryName`, `Path.IsPathRooted`

### Directory enumeration and management (`System.IO.Directory`)

- `Directory.Exists`, `Directory.CreateDirectory`, `Directory.Delete(string)`
  and `Directory.Delete(string, bool)`
- `Directory.GetFiles`, `Directory.GetDirectories`,
  `Directory.GetFileSystemEntries`
- `Directory.EnumerateFiles`, `Directory.EnumerateDirectories`,
  `Directory.EnumerateFileSystemEntries`

### File streams, readers and writers (`System.IO`)

- `FileMode`, `FileAccess`, `SeekOrigin`
- `Stream` (abstract, `IDisposable`) and `FileStream`
  (`Read`, `Write`, `Seek`, `Length`, `Position`, `Flush`, `Close`, `Dispose`)
- `StreamReader` (`Read`, `ReadLine`, `ReadToEnd`, `EndOfStream`, `Close`,
  `Dispose`, configurable buffer size and `leaveOpen`)
- `StreamWriter` (`Write`, `WriteLine`, `Flush`, `AutoFlush`, `Close`,
  `Dispose`, configurable buffer size and `leaveOpen`)
- `File` (`Exists`, `Open`, `OpenRead`, `OpenWrite`, `Create`, `OpenText`,
  `CreateText`, `AppendText`, `ReadAllBytes`, `WriteAllBytes`, `ReadAllText`,
  `WriteAllText`, `ReadAllLines`, `Delete`)

### UTF-8 encoding (`System.Text`)

- `Encoding.UTF8`, `Encoding`, and `UTF8Encoding`
- `GetByteCount`, `GetBytes`, `GetCharCount`, `GetString`
- `new UTF8Encoding(bool encoderShouldEmitUTF8Identifier, bool throwOnInvalidBytes)`

### Integer `TryParse` and ordinal string comparison (`System`)

- `TryParse(string s, out T result)` on `sbyte`, `byte`, `short`, `ushort`,
  `int`, `uint`, `long`, and `ulong`
- `StringComparison.Ordinal` and `StringComparison.OrdinalIgnoreCase`
- `string.CompareOrdinal`, `string.Compare(string, string, StringComparison)`,
  `Equals`, `StartsWith`, `EndsWith`, `IndexOf`, and `Contains` overloads
  accepting `StringComparison`

## Encoding errors and file exceptions

Native file and directory operations reject paths containing a NUL code unit.
The runtime checks buffer ranges before passing lengths to the operating
system or copying bytes into managed arrays.

- `UTF8Encoding` replaces invalid UTF-8 byte sequences and unpaired UTF-16
  surrogates with `U+FFFD` by default. When constructed with
  `throwOnInvalidBytes: true`, decoding invalid bytes throws
  `System.Text.DecoderFallbackException` and encoding unpaired surrogates
  throws `System.Text.EncoderFallbackException`.
- File and directory operations map operating system errors to
  `System.IO.FileNotFoundException`, `System.IO.DirectoryNotFoundException`,
  `System.UnauthorizedAccessException`, or `System.IO.IOException`.
- Accessing a disposed `FileStream`, `StreamReader`, or `StreamWriter` throws
  `System.ObjectDisposedException`.
- An idle `FileStream.Dispose()` closes the native file descriptor immediately and
  suppresses finalisation. A `~FileStream()` finaliser also closes the
  descriptor if a stream is released without an explicit `Dispose()`.

The [asynchronous stream operations](async-files.md) use a separate native
executor. Conflicting operations on a busy file stream raise
`InvalidOperationException`. M19 adds copy, move, append, path helpers and
extra stream operations. See [File and stream utilities](file-utilities.md).

## Verification

`samples/files_and_text.cs` exercises path composition, directory enumeration,
`StreamWriter` and `StreamReader` across 32-byte buffer boundaries with
multi-byte UTF-8 text, replacement and strict UTF-8 decoding, integer
`TryParse`, ordinal and case-insensitive string comparisons, file and directory
exceptions, and handle closure on both normal `using` exit and exception
unwinding with `live=0`.
