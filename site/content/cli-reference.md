---
title: Command-line reference
description: Every ArcSharp compiler option, verify vs release builds, environment variables, output streams, exit codes, and reading generated LLVM IR.
---

# Command-line reference

When invoking the compiler directly (instead of through [`ArcSharp.Sdk`](/projects-and-tooling)), run:

```text Usage
dotnet bin/Release/net11.0/arcsharp.dll <input.cs> [more.cs ...] [options]
```

## Compiler options

| Option | Default | Meaning |
|---|---|---|
| `<input.cs> ...` | *(required)* | One or more `.cs` files merged into one compilation |
| `@<file>` | | Insert arguments from a response file in place. |
| `--origin <label>` | Unlabelled | Label subsequent files as library inputs. Declaring types in `System` or `System.*` in these files produces `ARC2018`. |
| `-o <base>` | First input's stem in current directory | Output path **without** extension (`.ll`, `.obj`/`.o`, `.exe`, `.pdb` added automatically) |
| `--target <name>` | `windows` | Target triple: `windows` (`x86_64-pc-windows-msvc`), `linux-x64` (`x86_64-pc-linux-gnu`), `linux-arm64` (`aarch64-unknown-linux-gnu`), or `macos-arm64` (`arm64-apple-macosx11.0.0`) |
| `--clang <path>` | `clang` on `PATH` | Clang driver used to compile the C runtime and link the native executable |
| `--runtime <path>` | `runtime/arc_runtime.c` | Path to `arc_runtime.c` (keep the `.inc` files beside it). Clang compiles the runtime once for each target, set of defines and optimisation level, then later links reuse the object. |
| `--run` | Off | Execute the native binary immediately after linking |
| `--verify` | Off | Compile the runtime with `-DARC_VERIFY`: enables the `[arc]` line, `ARC_CHECK`, `ARC_LEAKS`, `ARC_STATS`, and `ARC_SHARED_STATS` |
| `--lower-all` | Off | Lower every core library type, including unused ones |
| `-O0`, `-O1`, `-O2`, `-O3` | `-O0` | Optimisation level for both the LLVM object and the Clang-built runtime |
| `--no-bounds` | Off | Omit ordinary array bounds checks (pinned array pointer offsets still check bounds) |
| `--library` | Off | Compile a native shared library (`.dll`, `.so`, or `.dylib`) without requiring `Main` |
| `--emit-llvm` | Off | Write the unoptimised LLVM module to `<base>.ll` and stop |
| `--dump-ownership` | Off | Print lifetime pass ownership classifications and moves to stderr |
| `--nowarn <code>` | None | Suppress a warning across all inputs before `-Werror` applies. Repeat for multiple codes. |
| `-Werror` | Off | Treat compiler warnings (such as `ARC2100` and `ARC3100`) as errors |
| `--server` | Off | Keep the compiler alive and accept JSON compile requests on standard input; reuse embedded syntax trees and reference metadata across requests |
| `-h`, `--help` | | Print a one-line usage summary |

Missing option values, unknown targets, unknown optimisation levels, or a missing `clang` executable exit with code **2**.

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

## Files written

| Mode | Output files |
|---|---|
| `--emit-llvm` | `<base>.ll` |
| Native build (Windows) | `<base>.obj`, `<base>.exe`, and `<base>.pdb` |
| Native build (Linux / macOS) | `<base>.o` and `<base>` |

The linker drops runtime code that the program does not use. On Windows, a program without networking does not load the network and TLS libraries. Linux and macOS programs always depend on OpenSSL. See [Smaller native binaries](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/features/link-size.md).

## Verify vs release builds and environment variables

Use `--verify --emit-llvm` to inspect allocation frames and source sites. Release IR omits frame calls and passes null for diagnostic-only sites.

A release build (without `--verify`) compiles out all accounting counters, runtime checks, and leak tracking while keeping exact ARC destruction, finalisers, and language runtime exceptions.

In a program built with `--verify`, these environment variables control diagnostics at run time:

| Variable | Effect (in `--verify` builds only) |
|---|---|
| `ARC_LEAKS=1` | Prints every surviving object (`root=static` or `root=unreachable`), its source site, allocation call stack, and any unreachable cycles |
| `ARC_CHECK=1` | Enables runtime ARC checking mode; traps retain/release of a dead object, negative counts, or weak loads of freed memory with `[arc-check]` and exit code `70` |
| `ARC_SHARED_STATS=1` | Prints `[arc-shared] retain=R release=S` for shared-object reference count operations in a verification build |
| `ARC_STATS=1` | Prints `[arc-stats] retain=R release=S` on stderr after the `[arc]` line |

For the compiler itself on macOS ARM64:

| Variable | Effect |
|---|---|
| `ARCSHARP_LLVM_LIBRARY` | Path to Homebrew's `libLLVM.dylib` (for example `$(brew --prefix llvm@22)/lib/libLLVM.dylib`) |

## Output streams

- Compiler progress lines (`[arcsharp] wrote ...`) and diagnostics go to **stderr**.
- Program output goes to **stdout**.
- The `[arc]` accounting line and runtime error reports go to **stderr**.

Scripts invoking the compiler must check the process exit code rather than treating stderr output as failure.

## Exit codes

### Compiler exit codes

| Code | Meaning |
|---|---|
| `0` | Compilation succeeded (and with `--run`, the program also exited with `0`) |
| `1` | Compilation failed due to errors, warnings under `-Werror`, or an LLVM object-writer failure |
| `2` | Usage error (missing input, unknown option/target/optimisation level) or failed to launch `clang` / `--run` |
| Other | `clang`'s exit code if linking failed, or the program's own exit code with `--run` |

### Compiled program exit codes

| Code | Meaning |
|---|---|
| `0` | `void`/`Task` `Main` finished normally, or `int`/`Task<int>` `Main` returned `0` |
| Any integer | Value from `Main` returning `int` or `Task<int>`, subject to the operating system's exit status conventions |
| `70` | Unhandled exception, finaliser resurrection (`ResurrectionException`), allocation failure (`OutOfMemoryException`), or an `ARC_CHECK=1` violation |

## Repository helper scripts

| Script | Purpose |
|---|---|
| `tools/verify.ps1 [-Target <t>] [-Clang <path>] [-OptLevel <0..3>] [-Jobs <n>] [-Scope Full\|Shared\|Native]` | Build the compiler and run the verification suite. The default `Full` scope runs every check. |
| `tools/build-windows.ps1 <file.cs> [-Out <base>] [-Run] [-Clang <path>]` | Build the compiler and compile one C# file on Windows |
| `tools/compare-gc.ps1 [-Runs 5] [-Workload <name>] [-Mode Both\|Verify\|Release]` | Benchmark ArcSharp release and verification builds against .NET on `bench/` workloads (Windows x64) |
| `tools/env.ps1` | Dot-source (`. tools\env.ps1`) on Windows to add default LLVM to `PATH` |

## Reading generated LLVM IR

Pass `--emit-llvm` to inspect `<base>.ll`. Emitted symbols follow a predictable naming scheme:

| Symbol pattern | Meaning |
|---|---|
| `<Type>__<Method>__<n>` | Method with `n` parameters |
| `<Type>__ctor__<n>` | Constructor with `n` parameters |
| `@<Type>__sf__<Field>` | Static field |
| `@<Type>__ti` | `TypeInfo` descriptor |
| `@<Type>__deinit` | Generated teardown function |
| `<Type>__$finaliser__0` / `@<Type>__finalisers` | User `~T()` body and derived-to-base chain |

Calls to `arc_retain`, `arc_release`, `arc_assign_take`, and `arc_store_strong` show every reference-counting operation the lifetime pass kept.
