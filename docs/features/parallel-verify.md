# Parallel verification

`tools/verify.ps1` still runs every sample, must-fail program, leak check,
release build and warning check. After the SDK checks, independent compiler
invocations run together, up to the processor count or `-Jobs`.

## Why

Each sample used to wait for the previous compile and run to finish. The
checks do not share output files, so waiting only added wall-clock time.

## Behaviour

- SDK, installer-style and other order-dependent checks stay sequential.
- Native samples, leak checks, must-fail compiles, runtime aborts, release
  builds and warning checks start as soon as a worker slot is free.
- The harness waits for the in-flight group before a later section that
  reads those results, and again before the final summary.
- `-Jobs 1` restores fully sequential execution.
- Pass, fail, output and `[arc]` checks are unchanged.

Timing-sensitive samples still run, and they still have to meet the same
output and accounting checks. They may overlap with unrelated compiles.
