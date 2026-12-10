---
title: Troubleshooting
description: Fixing compiler build issues, Clang and linker errors, runtime exit code 70, leaks, and native debugging with PDBs.
---

# Troubleshooting

Find the symptom below and follow the steps to diagnose it.

## Building the compiler

### `dotnet build` says no compatible .NET SDK was found

`global.json` pins the repository to the newest installed **.NET 11 SDK** and does not roll forward to .NET 12 or later. Run `dotnet --list-sdks` and install a [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) if no `11.x` line appears.

### macOS ARM64 cannot load native LLVM

Install Homebrew's LLVM 22 and export `ARCSHARP_LLVM_LIBRARY`:

```bash Configure Homebrew LLVM on macOS ARM64
brew install llvm@22
export ARCSHARP_LLVM_LIBRARY="$(brew --prefix llvm@22)/lib/libLLVM.dylib"
```

## Building a program

### `error: could not run 'clang'`

The compiler exits with code `2` when it cannot launch `clang` or `--run`. Ensure `clang` is on `PATH` or pass its full path with `--clang` (or `-p:ArcSharpClangPath=...` with `ArcSharp.Sdk`). On Windows, `. tools\env.ps1` adds `C:\Program Files\LLVM\bin` to `PATH`.

### `clang` cannot find `link.exe` or C libraries on Windows

Clang relies on the Microsoft linker and C runtime libraries. Install [Visual Studio Build Tools](https://visualstudio.microsoft.com/visual-cpp-build-tools/) with the **"Desktop development with C++"** workload, then open a fresh terminal.

### `clang` cannot find `arc_runtime.c`

When using the CLI directly, `--runtime` defaults to `runtime/arc_runtime.c` relative to the current working directory. Run from the repository root or pass the full path to `arc_runtime.c` (keeping `arc_decimal.inc` and `arc_strings.inc` in the same folder).

### `ArcSharp.Sdk` fails because `ArcSharpCompilerPath` is not set

Set `ArcSharpCompilerPath` in your `.csproj` or on the command line:

```powershell Pass compiler path
dotnet run -p:ArcSharpCompilerPath=C:\tools\arcsharp\arcsharp.dll
```

## Running a program

### No `[arc]` accounting line is printed

The executable was built without `--verify` (for example, `dotnet build -c Release`). Release builds omit `[arc]` accounting and ignore `ARC_LEAKS`, `ARC_CHECK`, and `ARC_STATS`. Rebuild with `--verify` (or Debug configuration in `ArcSharp.Sdk`).

### Exit code `70` — `Unhandled exception. ...`

An exception reached the end of `Main` without a matching `catch` clause. The runtime prints the exception type and message (and `[arc]` in a `--verify` build, showing `live=0` if nothing leaked) and exits with code `70`.

Common runtime-raised exceptions:

| Message | Cause |
|---|---|
| `Object reference not set to an instance of an object.` | Member access, call, `.Length`, element access, or `throw null` on `null` |
| `Index was outside the bounds of the array.` | Out-of-range array or pinned array pointer index |
| `Unable to cast object of type 'A' to type 'B'.` | Failed class cast or unbox — use `is` or `as` first |
| `Attempted to divide by zero.` | Integer `/` or `%` by zero |
| `Arithmetic operation resulted in an overflow.` | Checked overflow, `int.MinValue / -1`, or negative/`> long.MaxValue` array length |
| `Attempted to access an element as a type incompatible with the array.` | Incompatible store into a covariant array |

### Exit code `70` — `ResurrectionException`

A finaliser stored `this` (or a reference derived from `this`) somewhere that outlived the finaliser via a helper method that bypassed the compile-time `ARC2016` check. Remove the store; copy plain data instead of keeping the dying object.

### Exit code `70` — `[arc-check]` violation

When running a `--verify` build with `ARC_CHECK=1`, the runtime detected an ARC invariant violation (such as retaining or releasing a dead object). This indicates a compiler or runtime bug—please report it with a minimal reproduction.

### A finaliser never runs

Finalisers run only when the strong count reaches zero:
- Check for a strong reference cycle (`ARC3100` or `ARC_LEAKS=1`) and break it with `WeakReference<T>`.
- Check whether a static field or long-lived collection still references the object.
- Check whether `GC.SuppressFinalize` was called on the object.

### The `[arc]` line appears before program stdout

When output is redirected to a file or pipe, stdout is buffered while stderr (`[arc]`) is unbuffered. The relative order of the two streams is not significant.

## Diagnosing leaks (`live > 0`)

Build with `--verify` and run with `ARC_LEAKS=1`:

```powershell Inspect surviving objects
$env:ARC_LEAKS = "1"
.\bin\Debug\app.exe
```

Look at each `[arc] survivor` line:
- `root=unreachable` indicates a real leak, and `[arc] cycle ...` traces the types forming the loop. Replace a back-edge with `WeakReference<T>`.
- `root=static` indicates an object still held by a static field at program exit. Clear the static field before exit if you want it reclaimed.

## Native debugging with PDBs

Windows native builds emit a `.pdb` file alongside the `.exe`, and Linux/macOS objects include DWARF line tables. Compile at `-O0` (the default for CLI and SDK Debug builds) and step through your C# source in LLDB or Visual Studio:

```powershell Step through C# source in LLDB on Windows
lldb .\bin\Debug\app.exe
# (lldb) b Program.cs:15
# (lldb) run
```

## Comparing behaviour with .NET

Because ArcSharp source is standard C#, you can run the same file under .NET to compare:

```powershell Run the same file under .NET
dotnet new console -o compare
Copy-Item app.cs compare\Program.cs -Force
dotnet run --project compare
```

Check [Differences from .NET](/language-reference/#differences-from-net) for intentional behavioural differences.

## Reporting a problem

When filing an issue, include:

1. The smallest `.cs` reproduction.
2. The exact command and platform (OS/architecture).
3. The complete stdout and stderr (including `[arc]` output from `--verify`).
4. `dotnet --version` and `clang --version`.
5. The `.ll` file generated with `--emit-llvm` if compilation succeeded.
