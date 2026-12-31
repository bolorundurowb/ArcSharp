# LLVM optimisation pipeline

This feature is step 3 of [M12, the production
backend](../roadmap.md#m12--production-backend). With `-O1`, `-O2` or `-O3`,
the compiler runs the LLVM optimisation pipeline on its in-memory module
before writing the object file. Each native object emission owns and disposes
its target machine and temporary data layout. Clang also compiles the cached
C runtime object at the selected level. The CLI defaults to `-O0`. The verification
harness defaults to `-O2` and also exercises unoptimised builds.
[Verification](../verification.md)

## What changed

- `arcsharp` accepts `-O0`, `-O1`, `-O2`, and `-O3`. An unknown level, such
  as `-O4`, is a usage error with exit code `2`.
- `src/CodeGen/LlvmObjectWriter.cs` runs the pipeline through
  `LLVMRunPasses`, the LLVM C API entry to the new pass manager, with the
  pass string `default<O1>`, `default<O2>`, or `default<O3>`. The passes run
  on the verified in-memory module before writing the object.
- The target machine's code generator level follows the requested level
  (`None`, `Less`, `Default`, `Aggressive`), so instruction selection matches
  the IR-level pipeline.
- `tools/verify.ps1` accepts `-OptLevel <0|1|2|3>`, defaulting to `2`, and
  passes it to the main set of samples. It also compiles two samples without
  an optimisation flag each run to exercise the compiler's default.

## Why ARC survives optimisation

The ARC runtime functions are emitted as plain `declare` lines with no
memory or side-effect attributes. The only attribute in use is `cold`, on the
[failure helpers](inline-runtime-checks.md#attributes), which affects placement
alone. The optimiser must therefore treat `arc_retain`, `arc_release`,
`arc_assign_take`, and every other runtime call as a call with unknown side
effects. It cannot delete such a call, and it cannot reorder two of them,
because it cannot prove either is safe to move past.

That is the property the milestone requires: LLVM cannot move or delete a
release the lifetime pass kept, and that release is what runs a finaliser.
The same holds for the release the emitter inserted because it could *not*
prove a lifetime. No IR attribute may be added to a runtime `declare` that
would let the optimiser drop or speculate the call, such as `readnone`,
`speculatable`, or `willreturn` on a release.

The harness is the evidence that the property holds in practice, not just in
theory. It runs every sample under `-O2` with ARC checking enabled, asserts
the exact `alloc`, `dead`, `freed`, and `live` counts, and checks the
destruction-point samples that observe, through `WeakReference<T>`, that an
object dies at a specific statement. Those samples pass optimised and
unoptimised with the same numbers.

## Decisions

### The pipeline runs after the data layout is set

The writer sets the module's data layout from the target machine before
running the passes. Vectorisation and loop passes use the layout to decide
which transformations are legal.

### The module is verified again after the passes

The emitter verifies the module after construction. The writer verifies it
again after the pipeline runs. LLVM's own passes verify their inputs in debug builds
only; a release build can propagate a miscompile to the object file. A
second verify is cheap next to the pipeline itself and turns a broken
optimised build into a compiler error instead of a broken program.

### The `.ll` file stays unoptimised

With `--emit-llvm`, the compiler prints LLVM's rendering of the unoptimised
module and exits. The `-O` flags apply to native object emission, which
optimises the module in memory and writes the object directly.

### The default stays `-O0`

Native builds default to `-O0`. The verification harness selects `-O2`.

## Verification

`tools\verify.ps1` compiles and runs every sample with `-O2` by default and
checks the same output, exit codes, and `[arc]` accounting as at `-O0`,
including the leak-report, runtime-abort, and destruction-timing samples.
Run it with `-OptLevel 0` to verify the unoptimised build alone. The results
are recorded in [Verification](../verification.md).
