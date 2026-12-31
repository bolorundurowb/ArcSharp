---
title: Verification and benchmarks
description: Windows x64 results and native CI coverage, ARC correctness checks, and measured release and verification builds compared with .NET.
---

# Verification and benchmarks

**410 passed, 0 failed** in the [full Windows x64 suite](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/verification.md#windows-x64-at-e7724d1-31-december-2026) on 31 December 2026 at `e7724d1`. This count covers one host. The [CI matrix](#verification-harness-and-ci-matrix) defines five native targets.

The [31 December comparison](#comparing-with-the-net-garbage-collector) found a lower peak working set for ArcSharp release on all three workloads. ArcSharp finished sooner on startup and the retained graph. .NET finished sooner under allocation churn.

## Verification harness and CI matrix

The suite runs on pull requests targeting `master`.

| Platform | CI runner | Target |
|---|---|---|
| Windows x64 | `windows-2025` | `windows` |
| Windows ARM64 | `windows-11-arm` | `windows-arm64` |
| Linux x64 | `ubuntu-24.04` | `linux-x64` |
| Linux ARM64 | `ubuntu-24.04-arm` | `linux-arm64` |
| macOS ARM64 | `macos-26` (LLVM 22) | `macos-arm64` |

A separate Linux x64 job runs shared checks once. A local full run covers both the shared checks and the native checks for that host.

### What the suite checks

| Area | What success means |
|---|---|
| Native execution | Expected program output and exit status |
| Memory ownership | Expected allocation, destruction, freeing and live-object counts, with use-after-free and other ARC violations checked |
| Diagnostics | Unsupported constructs are rejected; visible strong cycles are warned about |
| Tooling | Analyser and language server tests, reference assembly checks, SDK builds and source library integration |
| Release mode | Selected native samples preserve output and exit status with verification instrumentation compiled out |

Run the full suite from the repository root:

::: code-group

```powershell [Windows]
powershell -ExecutionPolicy Bypass -File tools\verify.ps1
```

```bash [Linux / macOS]
pwsh -NoProfile -File tools/verify.ps1
```

:::

### How a weak reference breaks a cycle

The same parent/child object graph has different outcomes depending on the back-reference type.

| Back-reference | Objects allocated | Objects destroyed | Live at exit |
|---|---:|---:|---:|
| Strong (`Parent`) | 3 | 1 | **2** |
| Weak (`WeakReference<Parent>`) | 4 | 4 | **0** |

The strong cycle deliberately leaks. Using a weak back-reference allows the graph to be reclaimed. The compiler warns about visible strong cycles with `ARC3100`. In a verification build, `[arc] alloc=4 dead=4 freed=4 live=0` reports the outcome of the weak-reference sample. See the [memory model](/memory-model#why-cycles-leak).

For complete accounting, diagnostic fixtures and historical runs, see the [verification records](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/verification.md).

## Comparing with the .NET garbage collector

The [31 December 2026 Windows x64 run](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/features/gc-comparison.md#windows-x64-at-e7724d1-31-december-2026) used the same revision (`e7724d1`). All 45 measured launches produced matching checksums. All 15 ArcSharp verification launches reported `live=0`.

Release and verification builds both use ARC and deterministic finalisation. Verification also tracks allocations and counts ARC operations in this test. Select a metric to compare the five-run medians.

<BenchmarkComparison />

### What the results show

- **Startup and exit** took 19.8 ms for ArcSharp release and 59.6 ms for .NET. These times include process startup and shutdown, including JIT compilation for .NET.
- **Retaining 400,000 nodes** took 52.7 ms for ArcSharp release and 73.9 ms for .NET. ArcSharp used less resident memory (25.0 versus 35.2 MiB) but more private commit (23.4 versus 18.7 MiB).
- **Allocation churn** took 118.7 ms for ArcSharp release and 107.0 ms for .NET. Peak working set was 35.8 versus 60.8 MiB. ArcSharp verification took 235.3 ms.

### Garbage collection and latency

The .NET baseline and retained runs recorded no collections. Each churn run recorded two collections. The sampler captured both in two runs (20.867 ms and 18.165 ms total suspension) and missed one in each of the other three. The traces cannot establish a five-run median for total suspension.

ArcSharp has no tracing collection suspensions. Its elapsed time includes allocation, reference counting, synchronous destruction and any finalisation work. These benchmarks measure whole-process wall time and peak memory. They do not measure real-time deadlines or per-operation tail latency.

### Workloads and measurement method

| Workload | What it measures |
|---|---|
| `baseline` | Print a line and exit, isolating startup and empty process footprint |
| `retained` | Build 50 buckets of 8,000 nodes and retain all 400,000 nodes until exit |
| `churn` | Keep the retained set and replace five 200,000-node batches (1,400,360 allocations in the ArcSharp verification build) |

Peak working set includes resident shared pages. Peak private commit measures committed memory attributable to the process. Both metrics are Windows process counters.

::: details Benchmark configuration and reproducibility
- Windows x64, Windows NT 10.0.26300, 20 logical processors, .NET SDK 11.0.101 and Clang 22.1.8.
- Two warm-up launches followed by five measured launches per workload and runtime; medians shown. Elapsed time includes process startup and shutdown.
- Both ArcSharp modes used `-O2` for LLVM and the C runtime. `ARC_CHECK` and `ARC_LEAKS` are off. Verification mode enables `ARC_STATS=1` and checks `live=0`; release mode checks matching checksums and the absence of accounting output.
- The .NET build uses Release, workstation concurrent GC, tiered compilation and dynamic PGO disabled. It includes a background GC pause sampler whose work is part of the measured process. This is a comparison with ordinary .NET JIT execution and the sampler enabled.

```powershell
powershell -ExecutionPolicy Bypass -File tools\compare-gc.ps1 -Runs 5
```

Pass `-Mode Release` or `-Mode Verify` to measure one ArcSharp mode alongside .NET, or `-Workload churn` to run a single workload. The script currently measures Windows x64. It writes individual run results and GC traces to its reported temporary summary directory.
:::

## Compiler and runtime measurements

These experiments compare individual changes. Each uses its own baseline. The check counts refer to the suite at the time of each change.

### Teardown helpers and interface tables

The [churn-only test](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/features/empty-teardown.md) measured 118.5 ms for release and 225.2 ms for verification after #140. Removing empty helpers reduced teardown definitions from 17 to 15 without a consistent speed-up. This test did not repeat the three-way comparison.

### LLVM emitter and server resources

The Windows x64 full verification harness passed 389 checks for the LLVM
emitter changes and native resource disposal. Separate instrumented Release
compiler runs measured five warm `-O2` churn object emissions.

| Measurement | Before | After |
|---|---:|---:|
| Module construction | 30.282 ms | 24.651 ms |
| Managed emission allocation | 14,359,976 bytes | 9,834,648 bytes |
| Named function lookups | 19,459 | 0 |
| Initial module verification | 9.710 ms | 7.989 ms |
| Post-optimisation verification | 8.884 ms | 7.082 ms |

Each server subsequently emitted 40 objects across all five targets and four
optimisation levels, checking the object machine headers. Private commit grew
by 50.3 MiB before the change and 0.7 MiB afterwards. Estimated non-GC private
memory growth (private commit less managed committed bytes) was 49.2 MiB
before and -0.4 MiB afterwards. Cross-target object emission was isolated from
linking; native execution and ARC verification ran on the Windows x64 host.

### Loop scratch storage

The Windows x64 full verification harness passed 387 checks. In unoptimised IR,
method allocas outside prologues fell from 30 to zero. Five warm launches of
`loop_scratch` in verification builds produced the following medians.

| Optimisation | Iterations | Before | After |
|---|---:|---:|---:|
| `-O0` | 2,000 | 13.32 ms | 12.96 ms |
| `-O2` | 2,000 | 13.61 ms | 13.28 ms |
| `-O0` | 250,000 | Stack overflow | 57.15 ms |
| `-O2` | 250,000 | Stack overflow | 36.99 ms |

The fixed large loops printed the expected checksum and reported `live=0`.

### Scheduler cleanup discovery

On Windows x64, the full verification harness passed 384 checks, including
synchronous and indirect-async IR checks. A separate native library shutdown
probe finalised a suspended async method's saved object with `live=0`.

For the churn benchmark, five warm `-O2` native compiles gave the following
medians, using the same runtime optimisation settings before and after.

| Measurement | Before | After |
|---|---:|---:|
| Release compile time | 2,767.0 ms | 1,360.3 ms |
| Verify compile time | 2,993.1 ms | 1,400.7 ms |
| LLVM IR lines | 75,294 | 2,556 |
| LLVM function definitions | 942 | 54 |
| Release executable | 1,442,816 bytes | 851,968 bytes |
| Verify executable | 1,453,568 bytes | 863,744 bytes |

Both builds returned the same checksum, and verification reported `live=0`.

### Roslyn input reuse

On Windows x64, the full verification harness passed 387 checks. Alternating
executable, library, invalid and edited requests produced matching diagnostics
and LLVM IR in cold CLI and warm server mode. The reference cache also detected
same-size, same-timestamp replacements and missing assemblies.

Five `samples/inherit.cs --check` requests gave median cold CLI times of
1,336.9 ms before and 1,267.1 ms after the change. Warm server medians fell
from 287.7 ms to 188.0 ms. Separate phase measurements showed compilation input
creation falling from 62.206 ms to 1.689 ms and export discovery from 23.205 ms
to 0.025 ms.

## Historical results

### Lifetime pass impact (M2 → M3)

Across the original 34 baseline samples, the M3 lifetime pass eliminated 49 retains and 49 releases while preserving program output, accounting and destruction timing.

| Operation | M2 | M3 | Reduction |
|---|---:|---:|---:|
| Strong retains | 418 | 369 | 12% |
| Releases | 799 | 750 | 6% |

### M20 closeout medians (29 December 2026)

The earlier M20 and runtime ownership review benchmark runs used verification mode. The [complete benchmark history](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/features/gc-comparison.md#m20-closeout-medians-29-december-2026) preserves their elapsed time, memory and GC pause measurements alongside other milestone results. Separate networking throughput and idle-CPU measurements are in the [networking guide](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/features/networking.md#loopback-measurements).

### Milestone verification highlights

| Milestone | Recorded result | Highlights |
|---|---|---|
| Runtime and ownership review (29 Dec) | 382 passed | Synchronisation, native boundaries and TLS mismatch |
| M20 networking (29 Dec) | 382 passed | TCP/UDP, TLS, HTTP, .NET interoperability |
| M19 data transformation (26 Dec) | 366 passed | JSON, collections, files and parallel processing |
| M18 file operations (23 Dec) | 356 passed | Asynchronous I/O while workers are occupied |
| M17 parallel tasks (18 Dec) | 348 passed | Publication, safe acquisition, scheduling and finalisation |
| M16 core library (18 Dec) | 343 passed | Process, file, console and JSON APIs |

M18 file-operation verification was on macOS ARM64. The other results in this table were recorded on Windows x64. All reported zero failures.

### M15 native library exports

The C and .NET hosts recover after an exported call raises an exception. Library shutdown reports `alloc=4 dead=4 freed=4 live=0`. This runtime boundary passed the [four-platform CI matrix](https://github.com/bolorundurowb/ArcSharp/actions/runs/49851178557). See [native shared libraries](/projects-and-tooling#native-shared-libraries).

### M17 parallel tasks

The fixtures verify graph publication, shared reference acquisition, worker scheduling, concurrent faults, finalisation and zero shared-count operations for confined objects. See the [parallel tasks guide](/delegates-and-async#parallel-tasks).

Full test records for each milestone, including sample output and ARC counts, remain in the [verification records](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/verification.md). Historical benchmark tables are in the [GC comparison guide](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/features/gc-comparison.md).

## Runtime cost investigation

The [runtime cost investigation](/runtime-costs) records the five-run scheduler, allocation and binary I/O measurements and temporary runtime experiments. The Windows x64 full verification suite passed all 410 checks.

The [runtime optimisation follow-ups](/runtime-cost-followups) document wider benchmarks, the six-configuration stress matrix (126 successful processes), and the repeated full Windows x64 verification result of 410 passed and zero failed.
