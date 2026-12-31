# Troubleshooting

Find the symptom you see, then follow the steps for it. If a program compiles
but behaves strangely, also check [Known issues](language-reference.md#known-issues).

## Building the compiler

### `dotnet build` reports that a compatible SDK was not found

`global.json` requires a .NET 11 SDK and rolls forward to the latest installed
11 release. It does not roll forward to .NET 12 or later. Run
`dotnet --list-sdks`. If no `11.` line appears, install the
[.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). Other SDKs can
stay installed alongside it.

## Building a program

### `compilation failed: N error(s)`

Start with the first error, since later diagnostics can follow from it. Roslyn
reports C# errors with `CS` codes. ArcSharp reports unsupported constructs with
`ARC3001`. See [Diagnostics](diagnostics.md) for ArcSharp's codes.

### `error: could not run 'clang'`

The compiler exits with code `2` if it cannot start Clang or the program
built with `--run`. The message includes the operating-system error.

Put `clang` on `PATH` or pass its full path with `--clang`. On Windows,
`. tools\env.ps1` adds the default LLVM folder to `PATH` if it exists.

### `error: option -o requires a value`

An option that takes a value was not followed by one. This covers `-o`,
`--target`, `--runtime` and `--clang`. Add the value. The
compiler exits with code `2`.

### `clang` cannot find `arc_runtime.c`

`--runtime` defaults to `runtime/arc_runtime.c` relative to the **current
directory**. Run the compiler from the repository root, or pass the full path.

### ArcSharp reports an LLVM verification error

The compiler verifies its LLVM module before writing the native object.
Include the complete diagnostic and a small C# reproduction when
[reporting the problem](#reporting-a-problem).

### `clang` reports that it cannot find `link.exe` or the C runtime libraries

`clang` uses the Microsoft linker and libraries on Windows. Install
[Visual Studio Build Tools](https://visualstudio.microsoft.com/visual-cpp-build-tools/)
with the "Desktop development with C++" workload, then open a new terminal.

### `clang` cannot find `-lssl` or OpenSSL headers

Linux and macOS builds need OpenSSL, even for a program that does not use
networking. Install the distribution
development package (`libssl-dev` on Debian and Ubuntu). On macOS, install
`openssl@3` with Homebrew. If OpenSSL is not in the default Homebrew prefix,
set `ARCSHARP_OPENSSL_PREFIX` to that prefix.

## Running a program

### The program prints no `[arc]` line

The program was built without `--verify`. A release build prints only its own
output, and the accounting line, `ARC_CHECK`, `ARC_LEAKS` and `ARC_STATS` do
nothing in it. Add `--verify` to the compiler command and build the program
again. See [Verify build mode](features/verify-build-mode.md).

### `Unhandled exception. System.IndexOutOfRangeException: ...`, exit code 70

An exception reached the end of `Main` without a `catch` clause that matched it.
The runtime prints the exception type and message, then the `[arc]` line, and
exits with code `70`. There is no stack trace. Find the `throw`, or the runtime
check that raised it, from the message, and either fix the cause or catch it.
The `[arc]` line appears only in a `--verify` build. It shows `live=0` for a
program with no leaks, because the unwind released everything.

The runtime raises these:

| Message starts with | Cause |
|---|---|
| `Index was outside the bounds of the array.` | An array index was outside the array. |
| `Object reference not set to an instance of an object.` | A member, call, `.Length`, or element access on `null`, or `throw null`. |
| `Unable to cast object of type 'A' to type 'B'.` | A class cast to the wrong type. Use `as` or `is` to test first. |
| `Attempted to divide by zero.` | `/` or `%` with a zero divisor. |
| `Arithmetic operation resulted in an overflow.` | The minimum `int` or `long` divided by -1. |
| `Attempted to access an element as a type incompatible with the array.` | A store into a covariant array: a `Dog[]` used as an `Animal[]` cannot hold a `Cat`. |

With `--no-bounds` the index check is gone, so a bad index is no longer an
exception. It reads or writes memory that the array does not own.

### `ResurrectionException: a finaliser of T kept a reference...`, exit code 70

A finaliser stored `this`, or a reference derived from it, somewhere that
outlives the finaliser, such as a static field or a list. The compiler rejects
the stores it can see (`ARC2016`), so this one was hidden behind a method call.
The runtime stops the program with exit code `70`, because keeping the object
would leave a reference to memory that is about to be freed. Remove the store.
If another object needs the data, copy the data in the finaliser instead of
keeping the object itself.

### A finaliser never runs

A finaliser runs when the last strong reference is released. These are the
usual reasons that never happens:

- The object is part of a strong cycle. `ARC3100` warns about a visible one.
  Make the back-reference a `WeakReference<T>`.
- A static field, or a collection that is never emptied, still holds the object.
  Objects held by static fields are never released, not even when `Main`
  returns.
- `GC.SuppressFinalize` was called on the object.

### The program exits with `-1073741819` and prints no `[arc]` line

That code is `0xC0000005`, an access violation. The usual cause is reading a
field or calling a method through a `null` reference. ArcSharp does not check
for `null`, so add an `if (x != null)` test where the value can be missing. An
invalid class cast can cause the same crash later; use `as` instead of `(T)x`.

### The program exits with `-1073741676`

That code is `0xC0000094`, integer division by zero. Check the divisor before
dividing.

### The `[arc]` line appears before the program's output

Standard output is buffered when it is redirected to a file or a pipe, and the
accounting line goes to standard error, which is not. The order of the two
streams is not meaningful. Run the program directly in a console to see them in
order.

## Wrong results

### `live` is greater than zero

Some objects were never destroyed. Build the program with `--verify`, then run
it again with the environment variable `ARC_LEAKS` set to `1`. Each surviving object is printed after the
accounting line. `root=unreachable` is a leak, and a following `[arc] cycle`
line names the types in a strong cycle. `root=static` is an object a static
field still holds; static fields are not cleared when `Main` returns. See
[Finding leaks](memory-model.md#finding-leaks).

### A field has the wrong starting value

Field initialisers such as `public int count = 5;` are ignored. Assign the
value in the constructor.

### Two strings that look equal are not `==`

String `==` compares references, not contents.

### A number prints with fewer digits than under .NET

`float` and `double` print with six significant digits.

## Comparing with .NET

ArcSharp source is meant to be valid C#. When behaviour surprises you, build
the same file with .NET and compare:

```powershell
dotnet new console -o compare
Copy-Item app.cs compare\Program.cs -Force
dotnet run --project compare
```

Results that should differ, such as when `WeakReference<T>.TryGetTarget`
returns `false`, are listed in
[Differences from .NET](language-reference.md#differences-from-net).

## Reporting a problem

Include:

1. The smallest source file that shows the problem.
2. The exact command you ran.
3. The full output, including standard error and the `[arc]` line.
4. The output of `dotnet --version` and `clang --version`.
5. If the program built, the generated `.ll` file. Create it with `--emit-llvm`.
