# Process arguments, console and environment

An executable can declare `static Main()` or `static Main(string[] args)`
and return `void`, `int`, `Task` or `Task<int>`. The operating system
passes the arguments to the process. ArcSharp puts them in an ordinary
`string[]`, excluding the executable name. An `int` result supplies the
exit code, subject to the operating system's exit status conventions.
Run the generated executable directly to pass arguments.

| API | Behaviour |
|---|---|
| `Console.ReadLine()`, `Console.In.ReadLine()` | Read a line from standard input. LF, CR and CRLF terminate a line. An empty line returns an empty string, and end of input returns null. |
| `Console.Write(value)`, `Console.WriteLine(value)`, `Console.WriteLine()` | Write to standard output using the existing scalar overloads. |
| `Console.Out.Write(string)`, `Console.Error.Write(string)` | Write text to the corresponding stream. |
| `Console.Out.WriteLine(string)`, `Console.Error.WriteLine(string)` | Write text followed by a line ending. The parameterless forms write an empty line. |
| `Environment.GetEnvironmentVariable(string)` | Read a variable in the current process. A missing variable returns null. A null name raises `ArgumentNullException`. Empty names and names containing an equals sign or a NUL character return null. Name matching follows the platform. |
| `Environment.CurrentDirectory` | Read or write the process current directory. See [File and stream utilities](file-utilities.md). |

Call the stream methods directly through `Console.In`, `Console.Out` and
`Console.Error`. The supported surface covers these operations on the
process streams. Redirect them when launching the executable to connect
files or pipes.

## Implementation

Roslyn selects the managed entry point. The native wrapper constructs the
argument array from the Windows wide-character argument vector or the Unix
UTF-8 argument vector and releases its reference after the managed call
returns. The async entry wrapper forwards the same array into the task.
Windows environment lookup uses wide strings. On Unix the runtime encodes
the variable name and decodes the value as UTF-8.

Console streams use UTF-8 on the C standard I/O streams. The line reader
grows its byte buffer as needed and decodes the complete line into UTF-16
after reading it. The runtime's UTF-8 decoder substitutes replacement
characters for malformed sequences. The buffer is released before the
owned string is handed to the caller.

## Verification

The harness launches [the process fixture](../../samples/process_console.cs)
with spaces, quotes, an empty argument, a trailing backslash and Unicode.
It sends UTF-8 input containing a long line, an empty line and an
unterminated final line, and checks environment lookup, separate stdout and
stderr, exit code 23 and zero live ARC objects. The
[async fixture](../../samples/process_async_args.cs) checks that an async
entry point receives an empty argument array when launched without
arguments.
