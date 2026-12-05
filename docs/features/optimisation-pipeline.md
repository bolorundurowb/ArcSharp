# LLVM optimisation pipeline

This feature is step 3 of [M12, the production
backend](../roadmap.md#m12--production-backend). With `-O1`, `-O2` or `-O3`,
the compiler runs the LLVM optimisation pipeline on the parsed module before
it writes the object file. The default is `-O0`, which keeps the previous
unoptimised output. The verification harness compiles every sample with
`-O2` (see [Verification](../verification.md)).

## What changed

- `arcsharp` accepts `-O0`, `-O1`, `-O2`, and `-O3`. An unknown level, such
  as `-O4`, is a usage error with exit code `2`.
- `src/CodeGen/LlvmObjectWriter.cs` runs the pipeline through
  `LLVMRunPasses`, the LLVM C API entry to the new pass manager, with the
  pass string `default<O1>`, `default<O2>`, or `default<O3>`. The passes run
  only on the `--clang` path, where the module is already parsed in-process
  for the object step.
- The target machine's code generator level follows the requested level
  (`None`, `Less`, `Default`, `Aggressive`), so instruction selection matches
  the IR-level pipeline.
- `tools/verify.ps1` accepts `-OptLevel <0|1|2|3>`, defaulting to `2`, and
  passes it to the main set of samples. It also compiles two samples without
  an optimisation flag each run to exercise the compiler's default.

## Why ARC survives optimisation

The ARC runtime functions are emitted as plain `declare` lines with no
attributes. The optimiser must therefore treat `arc_retain`, `arc_release`,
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

The emitter's IR text has no `datalayout` line. The writer sets the module's
data layout from the target machine before running the passes, because the
vectorisation and loop passes read the layout to decide legal
transformations.

### The module is verified again after the passes

The writer verified the module as parsed, and it verifies once more after
the pipeline runs. LLVM's own passes verify their inputs in debug builds
only; a release build can propagate a miscompile to the object file. A
second verify is cheap next to the pipeline itself and turns a broken
optimised build into a compiler error instead of a broken program.

### The `.ll` file stays unoptimised

The `.ll` file the compiler writes is the emitter's text, which is what
`--emit-llvm` stops at. Optimisation happens in memory, after the file is
written, so the readable IR on disk always shows what the emitter produced,
and `--emit-llvm` is unaffected by `-O`. An optimised `.ll` would remove the
one artefact that shows the compiler's own output before LLVM touches it.

### The `llc` path does not optimise

The `--llc` path passes the `.ll` file to an external tool. `llc -O2`
optimises instruction selection only; it does not run the IR-level
pipeline, so a program built that way stays unoptimised whatever `-O` says.
The roadmap keeps that path unchanged. To build optimised, use `--clang`.

### The default stays `-O0`

Existing behaviour does not change unless the level is asked for. The
harness opts in at `-O2`, which satisfies the milestone's requirement that
the harness pass with optimisation switched on.

## Verification

`tools\verify.ps1` compiles and runs every sample with `-O2` by default and
checks the same output, exit codes, and `[arc]` accounting as at `-O0`,
including the leak-report, runtime-abort, and destruction-timing samples.
Run it with `-OptLevel 0` to verify the unoptimised build alone. The results
are recorded in [Verification](../verification.md).
