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

Function handles, function types, global handles and the opaque pointer type
are kept by the emitter for its current module and context. Direct and indirect
calls fill a span of LLVM values for the call instruction; ordinary calls use
stack storage for up to 16 operands and larger calls allocate an array.
String constants are created from contiguous data rather than a separate LLVM
integer constant per code unit. UTF-8 metadata remains null-terminated, while
C# string literals preserve their length-delimited UTF-16 code units, including
embedded nulls, supplementary characters and unpaired surrogates.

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
`DataLayoutObject`. LLVM copies the layout into the module, so the writer
disposes the independently created layout immediately after setting it.
The module owns its copy until disposal. See [LLVM data layout](https://llvm.org/doxygen/group__LLVMCCoreDataLayout.html).

### The optimisation level follows the requested `-O` level

The target machine uses the code generator level that matches `-O0` to `-O3`
(`None`, `Less`, `Default`, `Aggressive`) and the baseline CPU for x64 or
ARM64. The default is `-O0`, which is clang's default for IR input; with
`-O1` or above the writer first runs the
[optimisation pipeline](optimisation-pipeline.md). The writer emits
position-independent code for native linking, including when Linux links a
PIE by default.

### Each object emission owns a target machine

The writer calls `LLVM.DisposeTargetMachine` in a `finally` block, including
when optimisation, verification or object emission fails. Target registration
is process-wide, but target machines and their layouts are scoped to an object
emission. Unsafe code is limited to the LLVM interop calls that require raw
pointers. Both module verification passes are retained.

## Verification

`tools/verify.ps1` compiles every sample through the writer and checks the
output and the `[arc]` accounting, as before. The results are in
[Verification](../verification.md).

### Server emission measurements

The Windows x64 Release compiler (.NET SDK 11.0.101, LLVM 22.1.8) was
instrumented in temporary builds to record five warm `-O2` object emissions
of `bench/churn.cs` and `bench/types.cs`. The benchmark stopped after object
emission to exclude Clang and linking. The emission allocation measurement is
managed bytes allocated on the compiler thread, from `EmitProgram` through
entry-wrapper generation, after creating the module and builders and before
initial verification.

| Measurement | Before | After |
|---|---:|---:|
| Module construction median | 30.282 ms | 24.651 ms |
| Managed emission allocations | 14,359,976 bytes | 9,834,648 bytes |
| Named function lookups | 19,459 | 0 |
| Builder named global lookups | 4,595 | 1,700 |
| String byte/code-unit constant creations | 141,452 | 1,365 bulk or empty-array creations |
| Initial verification median | 9.710 ms | 7.989 ms |
| Optimisation passes median | 402.517 ms | 368.536 ms |
| Post-optimisation verification median | 8.884 ms | 7.082 ms |

The number of operand evaluations remained 66,631. The string data comprised
92,417 UTF-8 bytes and 49,035 UTF-16 code units in 1,365 arrays. Both
verification passes were measured separately and remained enabled.

Each instrumented server then emitted 40 additional objects, alternating all
five targets and four optimisation levels twice. The test checked COFF, ELF
and Mach-O machine headers after every request. A full managed collection
ran before each response. The table records process private commit and the
remainder after subtracting the GC-reported managed committed bytes. The
remainder estimates non-GC private memory and includes native allocator,
JIT and other process costs.

| Memory checkpoint (MiB) | Before | After |
|---|---:|---:|
| Warm private commit | 165.2 | 162.2 |
| Private commit after 40 objects | 215.4 | 162.9 |
| Private commit growth | 50.3 | 0.7 |
| Estimated non-GC private growth | 49.2 | -0.4 |

The full Windows x64 verification harness passed 389 checks, including a
mixed-target object emission sequence and the `literal_constants` sample.
The literal sample also ran successfully at each of `-O0` through `-O3`, with
`alloc=5 dead=5 freed=5 live=0`. A separate 17-argument direct and delegate call
probe exercised the larger operand buffer and reported `live=0`. Native
release and verify churn runs printed `checksum=7199100000`; verify reported
`alloc=1400360 dead=1400360 freed=1400360 live=0`. Cross-target measurements
checked object emission and headers on Windows x64. Native linking and
execution on the other platforms are covered by their CI runners.
