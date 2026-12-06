# LLVM C API object writer

This feature is step 1 of [M12, the production backend](../roadmap.md#m12--production-backend).
The compiler builds the native `main` wrapper, its runtime tables and debug
information with the LLVM C API. It parses textual IR for the rest of the
module, verifies the assembled module and writes the object file. Clang
compiles the C runtime and links it with that object.

## What changed

- `src/CodeGen/Emitter.Module.cs` parses the remaining IR with
  `LLVMParseIRInContext` and builds the entry wrapper, static-root table and
  runtime exception-type table with LLVMSharp.
- `src/CodeGen/Emitter.Debug.cs` creates source locations and line-table metadata
  with LLVM's debug info builder.
- `src/CodeGen/LlvmObjectWriter.cs` verifies the assembled module and writes an
  object file with `LLVMTargetMachineEmitToFile`.
- `src/Driver/Compilation.cs` calls the writer for native builds. The
  object is `<base>.obj` for `--target windows` and `<base>.o` for
  Linux and macOS targets. The driver passes the selected triple to `clang`
  for the runtime compile and link.
- `ArcSharp.csproj` references `LLVMSharp.Interop` 22.1.8. That version
  matches the LLVM 22.1.8 release, so the C API and the native library agree.

The driver prints the assembled module to `.ll` before optimisation and object
emission. `--emit-llvm` stops after printing the module. It uses the native LLVM
library and prints LLVM's canonical syntax, including `ptr` for opaque pointers.

## Module construction

The entry wrapper uses the parsed module's runtime declarations and program
entry method. Its static-root and exception-type tables reference globals in
that module. Both the `.ll` output and the object writer use the assembled module.

The textual method bodies carry temporary source-position markers. The debug
info builder replaces those markers with LLVM debug locations after parsing.

Method bodies, declarations and the other globals still originate as text.
Migrating those parts remains within M12 step 1.

The CI matrix runs the object writer and Clang on each verified native host.

## Decisions

### The native library comes from NuGet

The `LLVMSharp.Interop` package depends on `libLLVM` and `libLLVMSharp`. Those
packages supply a native library for each platform. On Windows x64, the native
library is `LLVM-C.dll`. The package restores with the compiler, so the
developer can use it for the object step on Windows and Linux. On macOS ARM64,
the verification job selects a Homebrew dylib using `ARCSHARP_LLVM_LIBRARY`.
See [Native LLVM on macOS ARM64](native-targets.md#native-llvm-on-macos-arm64).
`clang` is needed for the link step on every platform.

A pinned NuGet version also keeps the object output the same on every machine.
Using whatever `LLVM-C.dll` was installed beside `clang` would tie the output to
the developer's LLVM install.

### The runtime identifier is set per host

NuGet copies native assets into the output folder only when a project has a
runtime identifier. The project therefore sets `RuntimeIdentifier` from the
.NET SDK's portable host RID. `AppendRuntimeIdentifierToOutputPath`
is `false`, so the output stays in `bin/<Configuration>/net11.0`, where the
harness expects `arcsharp.dll`.

### LLVMSharp owns the library lookup

LLVMSharp registers its own library resolver when its static constructor runs.
A second resolver registered earlier throws `A resolver is already set for the
assembly`. The compiler therefore does not install a resolver. The package
finds `LLVM-C.dll` beside `arcsharp.dll`.

### The data layout comes from the target machine

The emitter's IR text has no `datalayout` line. The writer sets the module's
data layout from the target machine with `DataLayoutObject`. This gives the
code generator the layout for the selected target.

### The optimisation level follows the requested `-O` level

The target machine uses the code generator level that matches `-O0` to `-O3`
(`None`, `Less`, `Default`, `Aggressive`) and the baseline CPU for x64 or
ARM64. The default is `-O0`, which is clang's default for IR input; with
`-O1` or above the writer first runs the
[optimisation pipeline](optimisation-pipeline.md). The writer emits
position-independent code for native linking, including when Linux links a
PIE by default.

### The target machine is not disposed

LLVMSharp does not wrap `LLVMDisposeTargetMachine`. Calling it directly needs
pointer types, and the compiler has no unsafe code. The compiler writes one
object per process and then exits, so the machine lives until the process ends.

## A pitfall: the parser owns the buffer

`LLVMParseIRInContext` takes ownership of the memory buffer and frees it, on
success and on failure. The first version disposed the buffer after parsing,
so the buffer was freed twice. The heap was corrupted, and the compiler crashed
at exit with an access violation in `LLVM-C.dll`. The crash appeared only for
some samples, which made it hard to trace. The emitter leaves the buffer to the parser.

## Verification

`tools/verify.ps1` compiles every sample through the writer and checks the
output and the `[arc]` accounting, as before. The results are in
[Verification](../verification.md).
