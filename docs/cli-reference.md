# Command-line reference

The compiler is a .NET 11 program. After `dotnet build -c Release`, run it with:

```text
dotnet bin/Release/net11.0/arcsharp.dll <input.cs> [more.cs ...] [options]
```

## Options

| Option | Default | Meaning |
|---|---|---|
| `<input.cs> ...` | Required | One or more source files. Their types are merged into one program. |
| `@<file>` | | Insert arguments from a response file in place. |
| `--origin <label>` | Unlabelled | Label subsequent files as library inputs. Declaring types in `System` or `System.*` in these files produces `ARC2018`. |
| `-o <base>` | The first input's name, in the current directory | Output path **without** an extension. The compiler adds `.ll`, `.exe`, `.pdb`, `.obj`, or `.o` as appropriate. |
| `--clang <path>` | `clang` on `PATH` | Select the Clang driver that compiles the C runtime and links the native executable. |
| `--run` | Off | Run the executable after building it. |
| `--runtime <path>` | `runtime/arc_runtime.c` | The C runtime source to compile into the program. When copying the bundled runtime, keep the `.inc` files beside `arc_runtime.c`. The compiler first looks in the current directory, then beside the compiler. Clang compiles that translation unit once for each target, set of defines and optimisation level, then later links reuse the object. See [Runtime object cache](features/runtime-object-cache.md). |
| `--target windows` | Yes | Emit IR for `x86_64-pc-windows-msvc`. |
| `--target linux-x64` | | Emit IR for `x86_64-pc-linux-gnu`. |
| `--target linux-arm64` | | Emit IR for `aarch64-unknown-linux-gnu`. |
| `--target macos-arm64` | | Emit IR for `arm64-apple-macosx11.0.0`. |
| `--library` | Off | Compile a native shared library (`.dll`, `.so`, or `.dylib`) without requiring `Main`. Cannot be used with `--run`. See [Native shared libraries](features/native-shared-libraries.md). |
| `--check` | Off | Check source files as a library without an entry point or output files. See [Checking source libraries](features/library-check.md). |
| `--emit-llvm` | Off | Print the assembled module to `.ll` using the native LLVM library, then stop. |
| `--dump-ownership` | Off | Print reference ownership classifications and moves to stderr. |
| `--no-bounds` | Off | Leave out array bounds checks. An out-of-range index then reads or writes arbitrary memory. |
| `--verify` | Off | Emit allocation frames and diagnostic source sites. Build the runtime with its accounting, checks and leak report (`-DARC_VERIFY`). The `[arc]` line, the `ARC_CHECK`, `ARC_LEAKS`, `ARC_STATS` and `ARC_SHARED_STATS` options, and the leak report exist only in such a build. The verification harness uses it. See [Verify build mode](features/verify-build-mode.md). |
| `--lower-all` | Off | Lower every core library type, including unused ones. The default lowers a core library type when the program or the runtime needs it. See [Reachable lowering](features/reachable-lowering.md). |
| `-O0`, `-O1`, `-O2`, `-O3` | `-O0` | The optimisation level for both the LLVM object and the Clang-built runtime. `-O1` and above run the LLVM optimisation pipeline in-process before the object is written. The `.ll` file contains the original IR. See [LLVM optimisation pipeline](features/optimisation-pipeline.md). |
| `--nowarn <code>` | None | Suppress a warning across all inputs before `-Werror` applies. Repeat for multiple codes. |
| `-Werror` | Off | Treat warnings as errors. |
| `--server` | Off | Keep the compiler process alive and accept JSON compile requests on standard input. See [Compiler server](features/compiler-server.md). |
| `-h`, `--help` | | Print a one-line usage summary. |

The options `-o`, `--target`, `--runtime`, `--clang`, `--nowarn` and `--origin` require values. A
missing value produces `error: option <name> requires a value` and exit code
`2`. An unknown target also exits with code `2`. An unknown optimisation
level, such as `-O4`, is reported as `error: unknown optimisation level '4',
expected 0, 1, 2 or 3` and also exits with code `2`.

If the compiler cannot start `clang` or the program built with `--run`, the compiler reports `error: could not run '<tool>': ...`
and exits with code `2`. On Windows, `. tools\env.ps1` adds the default LLVM
folder to `PATH` if it exists.

## Response files and origin labels

Pass `@<file>` to insert arguments where it appears on the command line.
Write one argument per line. The compiler trims surrounding whitespace and
skips blank lines and lines whose first non-whitespace character is `#`.
Put an option and its value on separate lines. Paths containing spaces go
on one line without quotes. Relative paths are resolved from the working
directory of the compiler. Response files cannot include other response
files. An unreadable response file or a nested reference exits with code `2`.

For example, save this as `inputs.rsp` at the repository root.

```text
# Application sources come first.
samples/mf_main.cs

--origin
Example.Library/1.0.0
samples/mf_lib.cs
```

Then run the compiler from the repository root.

```powershell
dotnet bin/Release/net11.0/arcsharp.dll '@inputs.rsp' --emit-llvm -o "$env:TEMP/multifile"
```

The compiler preserves source order after expansion. Each `--origin <label>`
applies to subsequent sources until the next `--origin`, including across a
response-file boundary. List the application's own files before the first
label. A label must contain a non-whitespace character and cannot begin with
`-`. Diagnostics and missing-file errors for labelled inputs end with `[from <label>]`.

## What the compiler writes

| Command | Files written |
|---|---|
| `--check` | None |
| `--emit-llvm` | `<base>.ll` |
| Native build | `<base>.obj`, `<base>.exe` and `<base>.pdb` on Windows, or `<base>.o` and `<base>` on Linux and macOS |

The compiler passes the target triple to `clang`. Native runs
use the platform's C toolchain and libraries. Building for another platform
requires its linker, headers and libraries. Windows builds need Winsock, Schannel
and CryptoAPI. Linux and macOS builds need OpenSSL (`libssl` and `libcrypto`). See
[Networking](features/networking.md) and [TLS client transport](features/tls.md).
The linker drops runtime code that the program does not use. On Windows, a
program without networking does not load these libraries. Linux and macOS
programs always depend on OpenSSL. See
[Smaller native binaries](features/link-size.md).

## Output streams

The compiler writes diagnostics and progress lines, such as
`[arcsharp] wrote hello.obj`, to **standard error**. A program run with `--run`
writes its own output to standard output. A program built with `--verify`
also writes its accounting line, `[arc] alloc=... live=...`, to standard error.
The accounting line is available only in verification builds. Run-time errors can still write to standard error in release builds.

In a program built with `--verify`, set the environment variable `ARC_LEAKS`
to `1` before running it to print each object still alive when `Main`
returns, with its allocation site and any ArcSharp method frames captured at
allocation time. See [Finding leaks](memory-model.md#finding-leaks).

In a program built with `--verify`, set `ARC_STATS` to `1` to print
`[arc-stats] retain=R release=S` on the next line. That count is the strong
retain and release traffic for the run. It is separate from the accounting
line, which keeps its format. See
[Retain and release statistics](features/arc-statistics.md).

If you call the compiler from a script, do not treat output on standard error
as a failure. Check the exit code instead. `tools/verify.ps1` shows one way to
capture both streams from PowerShell.

Set `ARC_SHARED_STATS=1` in a verification build to print `[arc-shared] retain=R release=S`, counting shared-object reference count operations. See [Parallel tasks](features/parallel-tasks.md).

## Exit codes

| Code | Meaning |
|---|---|
| `0` | Success. With `--run`, the program also exited with `0`. |
| `1` | Compilation failed because of errors, or because of warnings with `-Werror`. The LLVM C API could not build the object file. |
| `2` | A usage error: no input file, an input file that does not exist, an invalid response file, an unknown option, or an option with no value. Also a tool or program that could not be started (`clang` or `--run`). |
| `-532462766` (`0xE0434352`) | The compiler crashed with an unhandled .NET exception. |
| Other | `clang`'s exit code if the build failed. With `--run`, the program's own exit code. |

When the program is run, its exit codes include:

| Code | Meaning |
|---|---|
| `0` | A `void` or `Task` entry point finished normally, or an `int` or `Task<int>` entry point returned `0`. |
| Any value | The value from `Main` returning `int` or `Task<int>`, subject to the operating system's exit status conventions. |
| `70` | An [exception that nothing caught](features/exceptions.md#unhandled-exceptions) (including the ones the runtime raises, such as an array index out of range, a null reference, an invalid cast, an array type mismatch, or a division by zero), a finaliser that resurrected its object (`ResurrectionException`), an allocation that failed (`OutOfMemoryException`), or an [ARC checking mode](features/arc-checking-mode.md) violation. In a `--verify` build, the `[arc]` line is printed first, except after a failed allocation or a checking-mode violation. |
| `-1073741819` (`0xC0000005`) | Access violation. A null reference is now an exception, so this points at a defect or at `--no-bounds` with a bad index. |

## Examples

Compile and run one file, with the accounting line:

```powershell
dotnet bin/Release/net11.0/arcsharp.dll samples/inherit.cs -o $env:TEMP\inherit `
    --clang "C:/Program Files/LLVM/bin/clang.exe" `
    --runtime runtime/arc_runtime.c --verify --run
```

Compile and run one file, without the verification runtime:

```powershell
dotnet bin/Release/net11.0/arcsharp.dll samples/inherit.cs -o $env:TEMP\inherit `
    --clang "C:/Program Files/LLVM/bin/clang.exe" `
    --runtime runtime/arc_runtime.c --run
```

Compile several files into one program:

```powershell
dotnet bin/Release/net11.0/arcsharp.dll samples/mf_main.cs samples/mf_lib.cs `
    -o $env:TEMP\multifile --clang "C:/Program Files/LLVM/bin/clang.exe" `
    --runtime runtime/arc_runtime.c --verify --run
```

Write the LLVM IR only:

```powershell
dotnet bin/Release/net11.0/arcsharp.dll samples/inherit.cs -o $env:TEMP\inherit --emit-llvm
```

Fail on warnings:

```powershell
dotnet bin/Release/net11.0/arcsharp.dll app.cs -o app -Werror --emit-llvm
```

## Helper scripts

| Script | Purpose |
|---|---|
| `tools/build-windows.ps1 <file.cs> [-Out <base>] [-Run] [-Clang <path>]` | Build the compiler, then compile one file with `clang` |
| `tools/verify.ps1 [-Clang <path>] [-Jobs <n>] [-Scope Full\|Shared\|Native]` | Build the compiler and run the verification harness. The default `Full` scope runs every check. |
| `tools/env.ps1` | Dot-source it (`. tools\env.ps1`) to put the default LLVM folder on `PATH` and turn off .NET telemetry |

## Reading the generated IR

The `.ll` file is readable text. Symbols follow a fixed naming scheme:

| Symbol | What it is |
|---|---|
| `<Type>__<Method>__<n>` | A method with `n` parameters |
| `<Type>__ctor__<n>` | A constructor with `n` parameters |
| `@<Type>__sf__<Field>` | A static field |
| `@<Type>__ti` | The type descriptor |
| `@<Type>__deinit` | The generated destructor |

Calls to `arc_retain`, `arc_release`, and `arc_assign_take` are the reference
counting operations. [Architecture](architecture.md#4-the-arc-model-ownership-rules)
explains where each one comes from.
