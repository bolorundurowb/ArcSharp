# Command-line reference

The compiler is a .NET 11 program. After `dotnet build -c Release`, run it with:

```text
dotnet bin/Release/net11.0/arcsharp.dll <input.cs> [more.cs ...] [options]
```

## Options

| Option | Default | Meaning |
|---|---|---|
| `<input.cs> ...` | Required | One or more source files. Their types are merged into one program. |
| `-o <base>` | The first input's name, in the current directory | Output path **without** an extension. The compiler adds `.ll`, `.exe`, `.pdb`, `.obj`, or `.o` as appropriate. |
| `--clang <path>` | Not set | Build the executable in one step. The compiler writes the object file through the LLVM C API, then `clang` links it with the C runtime. Pass a `clang` that can link for the selected target. |
| `--run` | Off | Run the executable after building it. Has no effect on Windows unless `--clang` is also given. |
| `--runtime <path>` | `runtime/arc_runtime.c` | The C runtime source to compile into the program. The default is relative to the current directory, so pass it explicitly when you run the compiler from elsewhere. |
| `--target windows` | Yes | Emit IR for `x86_64-pc-windows-msvc`. |
| `--target linux-x64` | | Emit IR for `x86_64-pc-linux-gnu`. |
| `--target linux-arm64` | | Emit IR for `aarch64-unknown-linux-gnu`. |
| `--target macos-arm64` | | Emit IR for `arm64-apple-macosx11.0.0`. |
| `--target host` | | Legacy alias for `linux-x64`. |
| `--emit-llvm` | Off | Stop after writing the `.ll` file. |
| `--dump-ownership` | Off | Print reference ownership classifications and moves to stderr. |
| `--no-bounds` | Off | Leave out array bounds checks. An out-of-range index then reads or writes arbitrary memory. |
| `-O0`, `-O1`, `-O2`, `-O3` | `-O0` | The LLVM optimisation level for the object file on the `--clang` path. `-O1` and above run the LLVM optimisation pipeline in-process before the object is written. The `.ll` file and the `--llc` path are unaffected. See [LLVM optimisation pipeline](features/optimisation-pipeline.md). |
| `-Werror`, `--warn-as-error` | Off | Treat warnings as errors. |
| `--llc <name>` | `llc` | The LLVM static compiler to use when `--clang` is not given. |
| `--cc <name>` | `gcc` | The C compiler and linker for Linux and macOS when `--clang` is not given. |
| `-h`, `--help` | | Print a one-line usage summary. |

Every option that takes a value needs that value. If it is missing, the
compiler reports `error: option <name> requires a value` and exits with code
`2`. An unknown target also exits with code `2`. This covers `-o`, `--target`, `--runtime`, `--llc`, `--cc`, and `--clang`. An unknown optimisation
level, such as `-O4`, is reported as `error: unknown optimisation level '4',
expected 0, 1, 2 or 3` and also exits with code `2`.

If `clang`, `llc`, the `--cc` compiler, or the program started by `--run`
cannot be started, the compiler reports `error: could not run '<tool>': ...`
and exits with code `2`. Without `--clang`, it needs `llc` on `PATH`;
`. tools\env.ps1` adds the default LLVM folder.

## What the compiler writes

| Command | Files written |
|---|---|
| `--emit-llvm` | `<base>.ll` |
| `--clang <path>` | `<base>.ll`, then `<base>.obj`, `<base>.exe` and `<base>.pdb` on Windows, or `<base>.o` and `<base>` on Linux and macOS |
| Neither, with `--target windows` | `<base>.ll` and `<base>.obj`, then a message that shows how to link the object |
| Neither, targeting Linux or macOS | `<base>.ll`, `<base>.o`, and the executable `<base>` |

With `--clang`, the compiler passes the target triple to `clang`. Native runs
use the platform's C toolchain and libraries. Building for another platform
requires its linker, headers and libraries. On the `llc` path, select a `--cc`
that targets the same platform as the object file.

## Output streams

The compiler writes diagnostics and progress lines, such as
`[arcsharp] wrote hello.ll`, to **standard error**. A program run with `--run`
writes its own output to standard output, and the runtime writes its
accounting line, `[arc] alloc=... live=...`, to standard error.

Set the environment variable `ARC_LEAKS` to `1` before running a program to
print each object still alive when `Main` returns, with its allocation site
and any ArcSharp method frames captured at allocation time.
See [Finding leaks](memory-model.md#finding-leaks).

Set `ARC_STATS` to `1` to print `[arc-stats] retain=R release=S` on the next
line. That count is the strong retain and release traffic for the run. It is
separate from the accounting line, which keeps its format. See
[Retain and release statistics](features/arc-statistics.md).

If you call the compiler from a script, do not treat output on standard error
as a failure. Check the exit code instead. `tools/verify.ps1` shows one way to
capture both streams from PowerShell.

## Exit codes

| Code | Meaning |
|---|---|
| `0` | Success. With `--run`, the program also exited with `0`. |
| `1` | Compilation failed because of errors, or because of warnings with `-Werror`. With `--clang`, the LLVM C API could not build the object file. |
| `2` | A usage error: no input file, an input file that does not exist, an unknown option, or an option with no value. Also a tool or program that could not be started (`clang`, `llc`, the `--cc` compiler, or `--run`). |
| `-532462766` (`0xE0434352`) | The compiler crashed with an unhandled .NET exception. |
| Other | With `--clang`, `clang`'s exit code if the build failed. With `--run`, the program's own exit code. |

When the program is run, its exit codes include:

| Code | Meaning |
|---|---|
| `0` | A `void` or `Task` entry point finished normally, or an `int` or `Task<int>` entry point returned `0`. |
| Any value | The value from a parameterless `Main` returning `int` or `Task<int>`. |
| `70` | An [exception that nothing caught](features/exceptions.md#unhandled-exceptions) (including the ones the runtime raises, such as an array index out of range, a null reference, an invalid cast, an array type mismatch, or a division by zero), a finaliser that resurrected its object (`ResurrectionException`), an allocation that failed (`OutOfMemoryException`), or an [ARC checking mode](features/arc-checking-mode.md) violation. The `[arc]` line is printed first, except after a failed allocation or a checking-mode violation. |
| `-1073741819` (`0xC0000005`) | Access violation. A null reference is now an exception, so this points at a defect or at `--no-bounds` with a bad index. |

## Examples

Compile and run one file:

```powershell
dotnet bin/Release/net11.0/arcsharp.dll samples/inherit.cs -o $env:TEMP\inherit `
    --clang "C:/Program Files/LLVM/bin/clang.exe" `
    --runtime runtime/arc_runtime.c --run
```

Compile several files into one program:

```powershell
dotnet bin/Release/net11.0/arcsharp.dll samples/mf_main.cs samples/mf_lib.cs `
    -o $env:TEMP\multifile --clang "C:/Program Files/LLVM/bin/clang.exe" `
    --runtime runtime/arc_runtime.c --run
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
| `tools/verify.ps1 [-Clang <path>]` | Build the compiler and run every sample through the test harness |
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
