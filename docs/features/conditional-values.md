# Conditional values

A conditional expression evaluates its condition and the selected operand.
A switch expression evaluates its input once and tests its arms and guards
in source order. If an input matches no arm, it raises
`System.Runtime.CompilerServices.SwitchExpressionException`.

The emitter joins scalar and reference results through LLVM's `phi`
instruction. A struct result is copied into a shared result slot. A
temporary acquired on one branch is tracked only on that branch and
released with the enclosing statement.

An overloaded `&&` tests its left operand with `operator false`. An overloaded
`||` uses `operator true`. A short-circuit returns the left operand, while the
other path calls the corresponding overloaded `&` or `|`.

The verification harness checks short-circuiting, struct results, selected
switch-arm strings and ARC cleanup after a non-exhaustive match.

## Scratch storage in loops

Built-in `&&` and `||` join their left and right values with an LLVM `phi`.
The skipped right operand contributes no owned temporary; the executed path
joins any owned temporary with a null value on the skipped path. The same
branches retain left-to-right evaluation, exceptions and statement cleanup.
This removes the scratch allocation formerly executed on each iteration.
Integer `TryParse` and the native numeric parsing helpers use fixed scratch
slots in the method prologue, with one slot for each call site. Explicit
`stackalloc` expressions retain their scoped allocation semantics.

On Windows x64 with the Release compiler, .NET SDK 11.0.101 and native
`--verify` builds, `samples/loop_scratch.cs` exercised nested short-circuit
expressions, side effects, integer and native numeric parsing and an
exception raised on the right operand. The unoptimised IR contained 30
method allocas outside prologues before the fix and zero afterwards.
The entry method contained 16 such allocas before and zero afterwards.
At 250,000 iterations, both original executables terminated with Windows
stack-overflow status `0xC00000FD`.

| Optimisation | Iterations | Before | After |
|---|---:|---:|---:|
| `-O0` | 2,000 | 13.32 ms | 12.96 ms |
| `-O2` | 2,000 | 13.61 ms | 13.28 ms |
| `-O0` | 250,000 | Stack overflow | 57.15 ms |
| `-O2` | 250,000 | Stack overflow | 36.99 ms |

Times are medians of five measured launches after one warm-up, including
process startup. Completed 250,000-iteration launches with an explicit
argument printed `loop scratch PASS sum=5125000` and reported
`alloc=14 dead=14 freed=14 live=0`. The harness tests the default iteration
count without an argument (13 allocations) and the unoptimised IR. All 387
full verification checks passed on Windows x64.
