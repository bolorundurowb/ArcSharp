# LLVM C API backend

This feature is step 1 of [M12, the production backend](../roadmap.md#m12--production-backend).
The compiler builds and verifies the complete module with LLVMSharp. LLVM
emits a native object from that module. Clang compiles the C runtime and links
it with the object.

## What changed

- `src/CodeGen/Emitter.cs` lowers bound methods and generated helpers to
  LLVMSharp builder operations. It also declares the runtime and creates
  type descriptors, dispatch tables, literals and static fields.
- `src/CodeGen/Emitter.Module.cs` owns module construction and verification.
  It builds the entry wrapper, static-root table and exception-type table.
- `src/CodeGen/Emitter.Debug.cs` creates source locations and line-table metadata
  with LLVM's debug info builder.
- `src/CodeGen/LlvmObjectWriter.cs` runs the selected optimisation pipeline
  and writes an object file with `LLVMTargetMachineEmitToFile`.
- `src/Driver/Compilation.cs` calls the writer for native builds. The
  object is `<base>.obj` for `--target windows` and `<base>.o` for
  Linux and macOS targets. The driver passes the selected triple to `clang`
  for the runtime compile and link.
- `ArcSharp.csproj` references `LLVMSharp.Interop` 22.1.8. That version
  matches the LLVM 22.1.8 release, so the C API and the native library agree.

With `--emit-llvm`, the driver prints the verified, unoptimised module and exits.
LLVM prints its canonical syntax, including `ptr` for opaque pointers.

## Module construction

Function declarations and type descriptor globals are created before the
emitter fills in bodies and constant initialisers. Forward references therefore
point to existing LLVM values. A method's prologue holds local and temporary
storage so even slots discovered while lowering its body dominate all uses.
The instruction builder attaches source locations while emitting each method.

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

The writer sets the module's data layout from the target machine with
`DataLayoutObject`. This gives the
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

## Verification

`tools/verify.ps1` compiles every sample through the writer and checks the
output and the `[arc]` accounting, as before. The results are in
[Verification](../verification.md).
