# Release allocation sites and verification costs

Release emission skips the allocation-frame alloca and both frame calls.
Diagnostic-only site arguments become null. Reflection and type initialisation
exceptions still need their names. With `--emit-llvm`, the inherit sample had
76 frame calls before the change and zero afterwards in release mode.
With `--verify` it kept all 76.

On Windows x64, five process runs of churn at `-O2` gave median release times
of 116.9 ms before and 116.2 ms after. Verification with `ARC_STATS=1` went
from 228.1 to 226.6 ms. Both verification builds counted 1,400,360 allocations,
9,200,856 retains and 10,601,216 releases with zero live objects.

## Isolating verification costs

With the same verification object code, a temporary runtime build with
`ARC_ACCOUNT` disabled took 144.9 ms. A single-thread experiment using
thread-local counters with plain increments on the hot paths took 153.5 ms
and reproduced the churn totals. These experiments estimate the counter
cost on one thread. Separately, enabling only `ARC_LEAKS` alongside statistics
took 545.6 ms and enabling only `ARC_CHECK` alongside statistics took 658.3 ms.
These modes share registry work, so their costs overlap.

The runtime keeps process-wide atomic counters. Flushing local counts at
worker exit would miss active workers during a resurrection abort and live
shared-count queries. Reliable aggregation would require registering each
thread, synchronising snapshots with updates and folding retired counters
exactly once, including threads entering through a native library.

The unhandled exception sample exited with 70, four allocations, seven
retains and eleven releases in both builds. A single awaited worker returning
42 balanced all 13 allocations. Scheduling varied the operation counts
between 193/206 and 194/207 retains/releases. The full Windows suite passed
404 checks, including worker shutdown, leak reports and quiet release exits.
