# Comparing ArcSharp with the .NET garbage collector

ArcSharp's claim is that reference counting gives a program a smaller memory
footprint and no collector pauses. This page records a measurement of that
claim against the ordinary .NET runtime, on source that both compilers accept.
It also records where the claim does not hold.

The original run used one machine on 20 November 2026. The
[release and verify medians](#windows-x64-at-e7724d1-31-december-2026)
compare both ArcSharp build modes on the same machine after M20. Repeat the comparison with
`tools\compare-gc.ps1` at the end of every milestone in the roadmap, and add
the new medians here. The script is not part of
`tools\verify.ps1`. The numbers move with the machine, and the runs are longer
than the sample suite.

## Windows x64 at e7724d1 (31 December 2026)

After the [full verification run](../verification.md#windows-x64-at-e7724d1-31-december-2026), we ran
`tools\compare-gc.ps1 -Runs 5 -Mode Both` on Windows 10.0.26300 with 20 logical
processors, .NET SDK 11.0.101 and Clang 22.1.8. Each combination had two
warm-ups and five measured launches. All 45 launches succeeded with matching
checksums per workload. All 15 verification launches reported `live=0`.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp release | 19.8 ms | 3.8 MiB | 0.6 MiB |
| baseline | ArcSharp verify | 20.4 ms | 3.8 MiB | 0.6 MiB |
| baseline | .NET | 59.6 ms | 22.9 MiB | 6.3 MiB |
| retained | ArcSharp release | 52.7 ms | 25.0 MiB | 23.4 MiB |
| retained | ArcSharp verify | 88.8 ms | 25.1 MiB | 23.4 MiB |
| retained | .NET | 73.9 ms | 35.2 MiB | 18.7 MiB |
| churn | ArcSharp release | 118.7 ms | 35.8 MiB | 34.8 MiB |
| churn | ArcSharp verify | 235.3 ms | 35.8 MiB | 34.8 MiB |
| churn | .NET | 107.0 ms | 60.8 MiB | 44.2 MiB |

ArcSharp release had the lower peak working set on all three workloads.
It finished sooner on startup and the retained graph. .NET finished sooner
on churn and used less private commit on the retained graph.

The .NET baseline and retained runs recorded no collections. Each churn run recorded two collections. The sampler captured both in two runs (20.867 ms and 18.165 ms total suspension) and missed one in each of the other three. The traces cannot establish a five-run median for total suspension.

## What was compared

Three programs in `bench/` are compiled in ArcSharp release and verification
modes and with `dotnet build -c Release` against the .NET 11 runtime. The
.NET build is a normal console program. It uses workstation
concurrent GC, which is the console default. Tiered compilation and dynamic
PGO were switched off so each run pays for one compilation of the methods.
Server GC was left off. Native AOT was not used: that would remove the JIT and
keep the garbage collector, which is a different comparison.

The original run used `clang -O2` for the emitted IR and C runtime. The
current script invokes ArcSharp at `-O2` with and without `--verify`. LLVM
optimises the ArcSharp module before it emits an object file, and Clang compiles
the C runtime at the requested level before linking the executable. The .NET program is a
Release build.

The .NET process includes `bench/dotnet/GcReport.cs`, which ArcSharp does not
compile. A background thread polls `GC.GetGCMemoryInfo` once a millisecond and
records each collection's suspension. The thread is part of the measured .NET
process.

All builds print the same checksum. The script fails for differing checksums,
non-zero exit codes, missing process memory readings, missing .NET GC reports,
non-zero `live` or missing accounting in verification builds, or unexpected
accounting output in ArcSharp release builds.

## The workloads

`baseline` prints a line and returns. It is the cost of starting the process.

`retained` builds 50 buckets of 8,000 nodes and holds them until `Main`
returns. Each node is a class with one `int` field. A bucket's array stays
under the .NET large-object threshold of 85,000 bytes, so the arrays are
ordinary objects. The nodes are independent of one another.

`churn` keeps that same set, then builds and drops a further batch five times.
Each batch is 25 buckets of 8,000 nodes. Storing the next batch releases the
previous one. On ArcSharp that release is immediate. On .NET the previous
batch becomes garbage and waits for a collection.

The checksum reads every stored value, so a compiler that deleted the objects
would produce a different number. Both runtimes agreed:

| Workload | Checksum |
|---|---|
| baseline | 0 |
| retained | 3199600000 |
| churn | 7199100000 |

## How a number was taken

The script discards two launches of each executable, then records five. The
table is the median. Wall time is the whole process, including startup. For
.NET that includes JIT. Peak working set and peak private commit come from
`GetProcessMemoryInfo` after the process has exited, while its handle is still
open. Working set includes shared libraries mapped into the process. Private
commit is the process's own pagefile usage, which is the closer figure for
"how much memory this program added".

Historical ArcSharp medians used `-DARC_VERIFY` and `ARC_STATS=1` to read
the `[arc-stats]` line and `live` count. The additional counters contribute
to elapsed time. The current comparison runs both ArcSharp modes in the same
session. Release omits verification instrumentation while retaining ordinary
ARC and runtime language checks. See
[Verify build mode](verify-build-mode.md#compare-gc-measures-the-verify-build).

`ARC_STATS=1` is set for verification runs. The counters increment on every
verification run; the variable turns on the extra line. `ARC_CHECK` and
`ARC_LEAKS` are off, because checking mode keeps a registry of live objects
and would raise the peak.

## Original verification-mode results

Windows NT 10.0.26300, 20 processors, .NET SDK 11.0.100, clang 22.1.8.
Equivalent command with the current script:

```powershell
powershell -ExecutionPolicy Bypass -File tools\compare-gc.ps1 -Runs 5 -Mode Verify
```

A MiB here is 1,048,576 bytes. The range is the minimum and maximum of the
five recorded runs.

| Workload | Runtime | Wall time | Peak working set | Peak private commit |
|---|---|---|---|---|
| baseline | ArcSharp | 14.7 ms (14.4–16.6) | 4,038,656 (3.9 MiB) | 663,552 (0.6 MiB) |
| baseline | .NET | 61.0 ms (57.5–62.4) | 24,211,456 (23.1 MiB) | 6,582,272 (6.3 MiB) |
| retained | ArcSharp | 60.2 ms (59.5–63.0) | 26,181,632 (25.0 MiB) | 24,489,984 (23.4 MiB) |
| retained | .NET | 59.7 ms (58.6–74.2) | 37,093,376 (35.4 MiB) | 19,554,304 (18.6 MiB) |
| churn | ArcSharp | 138.3 ms (137.8–147.4) | 37,466,112 (35.7 MiB) | 36,356,096 (34.7 MiB) |
| churn | .NET | 91.3 ms (90.5–92.6) | 64,016,384 (61.1 MiB) | 46,317,568 (44.2 MiB) |

ArcSharp accounting was the same on every run. `release = retain + dead`, and
`live` was 0, so the run neither leaked nor freed an object twice.

| Workload | alloc | retain | release |
|---|---|---|---|
| baseline | 4 | 0 | 4 |
| retained | 400,105 | 3,600,502 | 4,000,607 |
| churn | 1,400,360 | 9,601,132 | 11,001,492 |

The .NET baseline and the retained set did not collect. `GC.CollectionCount`
stayed 0. The retained set allocated about 13,438,448 managed bytes and the
heap absorbed it. The churn program collected twice on every run, one of those
a generation 1 collection, and the sampler saw both (`missed=0`). Each
collection reported a single suspension:

| Run | First pause | Second pause | Total |
|---|---|---|---|
| 1 | 4.143 ms | 14.601 ms | 18.744 ms |
| 2 | 4.261 ms | 15.173 ms | 19.434 ms |
| 3 | 4.078 ms | 15.450 ms | 19.528 ms |
| 4 | 4.301 ms | 15.066 ms | 19.367 ms |
| 5 | 3.600 ms | 14.957 ms | 18.557 ms |

The median of the first pauses is 4.1 ms and the median of the second is
15.1 ms. The median of the two pauses added together is 19.4 ms, inside a
process whose median wall time was 91.3 ms. After the last collection the
managed heap was 18,243,040 bytes, with 40,128,512 bytes committed and 12,528
bytes fragmented. The process had allocated 45,444,208 managed bytes in total.
ArcSharp has no collector, so it has no suspension to report.

## M2 medians (21 November 2026)

The same command completed five measured runs per workload and runtime on
Windows x64 with .NET SDK 11.0.100 and clang 22.1.8. All checksums matched,
and all ArcSharp runs ended with `live=0`. The ARC accounting totals matched
the original run.

| Workload | Runtime | Wall time | Peak working set | Peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 16.0 ms | 3.9 MiB | 0.6 MiB |
| baseline | .NET | 59.1 ms | 23.1 MiB | 6.3 MiB |
| retained | ArcSharp | 58.5 ms | 25.0 MiB | 23.4 MiB |
| retained | .NET | 61.3 ms | 35.3 MiB | 18.7 MiB |
| churn | ArcSharp | 137.0 ms | 35.7 MiB | 34.7 MiB |
| churn | .NET | 91.2 ms | 61.0 MiB | 44.2 MiB |

The .NET churn sampler recorded both pauses in all five runs. The median
first and second pauses were 4.012 ms and 15.142 ms. The median total pause
per run was 19.231 ms.

## M3 medians (22 November 2026)

The five-run comparison completed on Windows x64 with .NET SDK 11.0.100
and clang 22.1.8. All checksums matched and every ArcSharp run reported
`live=0`.

| Workload | Runtime | Wall time | Peak working set | Peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 17.8 ms | 3.8 MiB | 0.6 MiB |
| baseline | .NET | 58.9 ms | 23.1 MiB | 6.3 MiB |
| retained | ArcSharp | 57.7 ms | 25.0 MiB | 23.4 MiB |
| retained | .NET | 76.5 ms | 35.4 MiB | 18.6 MiB |
| churn | ArcSharp | 148.0 ms | 35.7 MiB | 34.7 MiB |
| churn | .NET | 105.8 ms | 61.0 MiB | 44.2 MiB |

The churn sampler observed both .NET pauses in three of the five runs. The
median total for those three complete traces was 20.490 ms. The ArcSharp
churn workload recorded 9,200,856 retains and 10,601,216 releases per run.

## M4 medians (23 November 2026)

The five-run comparison completed on Windows x64 with .NET SDK 11.0.100
and clang 22.1.8, after the deterministic finalisers landed. All checksums
matched and every ArcSharp run reported `live=0`.

| Workload | Runtime | Wall time | Peak working set | Peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 18.3 ms | 3.9 MiB | 0.6 MiB |
| baseline | .NET | 59.0 ms | 23.2 MiB | 6.3 MiB |
| retained | ArcSharp | 63.9 ms | 25.1 MiB | 23.4 MiB |
| retained | .NET | 75.0 ms | 35.4 MiB | 18.6 MiB |
| churn | ArcSharp | 147.4 ms | 35.8 MiB | 34.8 MiB |
| churn | .NET | 105.1 ms | 61.0 MiB | 44.1 MiB |

The ARC traffic did not change. The churn workload recorded 9,200,856 retains
and 10,601,216 releases per run, as in M3, and the retained workload recorded
3,200,351 retains and 3,600,456 releases. None of the three workloads declares a
finaliser.

The churn sampler saw both .NET pauses in one of the five runs, where they
were 5.525 ms and 17.306 ms. The other four runs saw only the second pause,
between 15.771 ms and 17.767 ms. The median of the longest pause in each run
was 16.896 ms. ArcSharp has no collector, so it has no pause to report.

Compared with M3, the ArcSharp wall time was 0.5 ms higher on the baseline,
6.2 ms higher on the retained set, and 0.6 ms lower on the churn program. The
retained set is the workload that destroys 400,000 objects in one go at exit,
which now goes through the worklist and a flag check on every object. That is
a plausible cause of the retained difference, but it was not isolated, and the
machine shows run-to-run differences of a few milliseconds. Memory use is within
0.1 MiB of M3 on every row.

## M5 medians (23 November 2026)

The five-run comparison completed on Windows x64 with .NET SDK 11.0.100
and clang 22.1.8, after exceptions landed. All checksums matched and every
ArcSharp run reported `live=0`.

| Workload | Runtime | Wall time | Peak working set | Peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 19.1 ms | 3.9 MiB | 0.6 MiB |
| baseline | .NET | 59.0 ms | 23.1 MiB | 6.3 MiB |
| retained | ArcSharp | 62.9 ms | 25.1 MiB | 23.4 MiB |
| retained | .NET | 74.3 ms | 35.4 MiB | 18.7 MiB |
| churn | ArcSharp | 149.0 ms | 35.8 MiB | 34.8 MiB |
| churn | .NET | 107.4 ms | 61.1 MiB | 44.2 MiB |

The ARC traffic did not change. The churn workload recorded 9,200,856 retains
and 10,601,216 releases per run, and the retained workload recorded 3,200,351
retains and 3,600,456 releases, the same counts as M4. None of the three
workloads throws, so none of them takes an unwind path.

What did change is the compiled code. Every call, and every null, bounds and
division check, is now followed by a load and a compare of the pending-exception
flag. Compared with M4, the ArcSharp wall time was 0.8 ms higher on the
baseline, 1.0 ms lower on the retained set, and 1.6 ms higher on the churn
program. The machine shows run-to-run differences of a few milliseconds, so
these differences are not evidence of a cost or of a gain. Memory use is within
0.1 MiB of M4 on every row.

The churn sampler saw both .NET pauses in three of the five runs, and the median
total for those three was 21.517 ms. The other two runs saw only the second
pause, at 15.448 ms and 15.491 ms. The median of the longest pause in each run
was 16.153 ms. ArcSharp has no collector, so it has no pause to report.

## M6 medians (23 November 2026)

The five-run comparison completed on Windows x64 with .NET SDK 11.0.100
and clang 22.1.8, after the ordinary C# milestone landed. All checksums
matched and every ArcSharp run reported `live=0`.

| Workload | Runtime | Wall time | Peak working set | Peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 20.4 ms | 3.9 MiB | 0.6 MiB |
| baseline | .NET | 59.0 ms | 23.1 MiB | 6.3 MiB |
| retained | ArcSharp | 66.6 ms | 25.1 MiB | 23.3 MiB |
| retained | .NET | 74.8 ms | 35.4 MiB | 18.7 MiB |
| churn | ArcSharp | 165.6 ms | 35.8 MiB | 34.7 MiB |
| churn | .NET | 121.0 ms | 61.0 MiB | 44.2 MiB |

The ARC traffic did not change. The churn workload recorded 9,200,856 retains
and 10,601,216 releases per run, and the retained workload recorded 3,200,351
retains and 3,600,456 releases, the same counts as M5. None of the three
workloads uses a feature that M6 added.

The script was run twice, and the two runs disagree by more than the
differences between milestones. In the first run the ArcSharp medians were
21.7 ms, 69.7 ms and 159.8 ms, and the .NET medians were 72.9 ms, 103.5 ms and
104.5 ms. The table above is the second run. Compared with M5, its ArcSharp wall
time was 1.3 ms higher on the baseline, 3.7 ms higher on the retained set and
16.6 ms higher on the churn program. The .NET churn median moved by 13.6 ms
in the same direction, and the .NET retained median moved by 29 ms in the
first run, so the machine was noisier than during M5. The extra ArcSharp time
was not isolated and is not evidence of a cost. Memory use is within 0.1 MiB of
M5 on every row.

The churn sampler saw both .NET pauses in all five runs. The median of the
longest pause in each run was 18.049 ms, and the median total was 23.239 ms.
ArcSharp has no collector, so it has no pause to report.
## M7 medians (25 November 2026)

The five-run comparison used Windows x64, .NET SDK 11.0.100 and clang
22.1.8. All checksums matched and all ArcSharp runs reported `live=0`.

| Workload | Runtime | Wall time | Peak working set | Peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 25.5 ms | 3.8 MiB | 0.6 MiB |
| baseline | .NET | 62.5 ms | 23.1 MiB | 6.2 MiB |
| retained | ArcSharp | 99.9 ms | 25.1 MiB | 23.4 MiB |
| retained | .NET | 89.8 ms | 35.4 MiB | 18.6 MiB |
| churn | ArcSharp | 175.3 ms | 35.8 MiB | 34.7 MiB |
| churn | .NET | 120.5 ms | 61.1 MiB | 44.1 MiB |

ARC traffic matched M6. Retained recorded 3,200,351 retains and 3,600,456
releases per run. Churn recorded 9,200,856 retains and 10,601,216 releases.
The workloads do not exercise nested closures or local functions.

The .NET churn sampler observed two pauses in each run. Across the five runs,
the median longest pause was 18.447 ms and the median total was 23.716 ms.

## M8 medians (28 November 2026)

The five-run comparison used Windows x64, .NET SDK 11.0.100 and clang
22.1.8, after the core library, iterators and LINQ landed. All checksums
matched and all ArcSharp runs reported `live=0`.

| Workload | Runtime | Wall time | Peak working set | Peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 25.5 ms | 3.9 MiB | 0.6 MiB |
| baseline | .NET | 59.0 ms | 23.1 MiB | 6.3 MiB |
| retained | ArcSharp | 67.8 ms | 25.1 MiB | 23.4 MiB |
| retained | .NET | 75.0 ms | 35.4 MiB | 18.7 MiB |
| churn | ArcSharp | 150.8 ms | 35.8 MiB | 34.8 MiB |
| churn | .NET | 105.9 ms | 61.1 MiB | 44.2 MiB |

ARC traffic matched M7. Retained recorded 3,200,351 retains and 3,600,456
releases per run. Churn recorded 9,200,856 retains and 10,601,216 releases. The
workloads use neither the collections nor LINQ, so the library does not change
these numbers. The ArcSharp wall time is the same as in the M7 run on the
baseline, and 32 ms and 25 ms lower on the retained and churn rows. The .NET
rows moved by up to 15 ms in the same direction, so the machine differs between
runs and the change is not evidence of a gain.

The .NET churn sampler observed two pauses in each run. Across the five runs,
the median first pause was 4.612 ms, the median longest pause was 15.644 ms and
the median total was 20.256 ms. ArcSharp has no collector, so it has no pause
to report.

## M9 medians (29 November 2026)

The five-run comparison used Windows x64, .NET SDK 11.0.100 and clang
22.1.8. The checksums matched, and every ArcSharp run reported `live=0`.
These workloads exercise the existing synchronous baseline.

| Workload | Runtime | Wall time | Peak working set | Peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 22.3 ms | 3.9 MiB | 0.6 MiB |
| baseline | .NET | 75.5 ms | 23.1 MiB | 6.3 MiB |
| retained | ArcSharp | 65.2 ms | 25.1 MiB | 23.4 MiB |
| retained | .NET | 76.1 ms | 35.4 MiB | 18.6 MiB |
| churn | ArcSharp | 150.7 ms | 35.8 MiB | 34.7 MiB |
| churn | .NET | 106.1 ms | 61.0 MiB | 44.1 MiB |

## M10 medians (3 December 2026)

Five runs on a four-processor Windows x64 GitHub Actions runner used .NET SDK
11.0.100 and clang 20.1.8. Checksums matched and every ArcSharp run reported
`live=0`. The workloads measure the synchronous baseline.
[Windows benchmark and verification run](https://github.com/bolorundurowb/ArcSharp/actions/runs/46999098833)

| Workload | Runtime | Wall time | Peak working set | Peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 10.8 ms | 3.5 MiB | 0.6 MiB |
| baseline | .NET | 60.5 ms | 22.6 MiB | 6.1 MiB |
| retained | ArcSharp | 56.7 ms | 24.8 MiB | 23.4 MiB |
| retained | .NET | 63.3 ms | 35.0 MiB | 18.4 MiB |
| churn | ArcSharp | 143.5 ms | 35.5 MiB | 34.9 MiB |
| churn | .NET | 93.1 ms | 62.5 MiB | 45.9 MiB |

## M11 medians (3 December 2026)

Five runs on a 20-logical-processor Windows x64 workstation used .NET SDK
11.0.100 and clang 22.1.8. Checksums matched and every ArcSharp run reported
`live=0`. These workloads measure the synchronous baseline.

| Workload | Runtime | Wall time | Peak working set | Peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 15.5 ms | 3.9 MiB | 0.6 MiB |
| baseline | .NET | 60.1 ms | 23.1 MiB | 6.3 MiB |
| retained | ArcSharp | 56.0 ms | 25.1 MiB | 23.4 MiB |
| retained | .NET | 61.0 ms | 35.4 MiB | 18.7 MiB |
| churn | ArcSharp | 158.9 ms | 35.8 MiB | 34.7 MiB |
| churn | .NET | 122.6 ms | 61.0 MiB | 44.2 MiB |

## M12 interim medians (6 December 2026)

Five runs on a 20-logical-processor Windows x64 workstation used .NET SDK
11.0.100 and Clang 22.1.8. Checksums matched and every ArcSharp run reported
`live=0`. The benchmark at this point compiled the emitted text with Clang.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 20.7 ms | 3.9 MiB | 0.6 MiB |
| baseline | .NET | 73.1 ms | 23.1 MiB | 6.3 MiB |
| retained | ArcSharp | 66.1 ms | 25.1 MiB | 23.3 MiB |
| retained | .NET | 74.7 ms | 35.4 MiB | 18.6 MiB |
| churn | ArcSharp | 147.7 ms | 35.8 MiB | 34.7 MiB |
| churn | .NET | 105.2 ms | 61.0 MiB | 44.1 MiB |

## M12 direct backend medians (6 December 2026)

Five runs on the same Windows x64 workstation used .NET SDK 11.0.100 and
Clang 22.1.8. The benchmark built ArcSharp executables with the native driver
at `-O2 --verify`. The driver then used Clang's default optimisation level for
the C runtime. The interim run used `clang -O2` for the runtime too, so the
elapsed times reflect different build settings. Checksums matched and every
ArcSharp run reported `live=0`.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 17.9 ms | 4.0 MiB | 0.6 MiB |
| baseline | .NET | 59.1 ms | 23.1 MiB | 6.3 MiB |
| retained | ArcSharp | 75.3 ms | 25.2 MiB | 23.4 MiB |
| retained | .NET | 74.6 ms | 35.4 MiB | 18.6 MiB |
| churn | ArcSharp | 183.5 ms | 35.9 MiB | 34.7 MiB |
| churn | .NET | 104.6 ms | 61.0 MiB | 44.1 MiB |

## M12 closeout medians (9 December 2026)

`tools\compare-gc.ps1 -Runs 5` used .NET SDK 11.0.101 and Clang 22.1.8
on Windows x64. ArcSharp workloads ran at `-O2 --verify`. Checksums
matched for each workload, and every ArcSharp run reported `live=0`.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 16.9 ms | 4.0 MiB | 0.6 MiB |
| baseline | .NET | 59.5 ms | 22.9 MiB | 6.3 MiB |
| retained | ArcSharp | 72.1 ms | 25.2 MiB | 23.4 MiB |
| retained | .NET | 60.9 ms | 35.1 MiB | 18.7 MiB |
| churn | ArcSharp | 181.2 ms | 35.9 MiB | 34.7 MiB |
| churn | .NET | 91.2 ms | 60.8 MiB | 44.2 MiB |

---

## M13 closeout medians (10 December 2026)

`tools\compare-gc.ps1 -Runs 5` used .NET SDK 11.0.101 and Clang 22.1.8
on Windows x64. Checksums matched for each workload, and every ArcSharp run
reported `live=0`.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 20.3 ms | 4.0 MiB | 0.6 MiB |
| baseline | .NET | 59.3 ms | 22.9 MiB | 6.2 MiB |
| retained | ArcSharp | 76.1 ms | 25.2 MiB | 23.4 MiB |
| retained | .NET | 75.2 ms | 35.1 MiB | 18.6 MiB |
| churn | ArcSharp | 188.7 ms | 35.9 MiB | 34.7 MiB |
| churn | .NET | 107.3 ms | 60.8 MiB | 44.1 MiB |

---

## M14 closeout medians (16 December 2026)

`tools/compare-gc.ps1 -Runs 5` ran on Windows x64 with .NET SDK 11.0.101
and Clang 22.1.8. All 15 native runs ended with `live=0`. The .NET pause
observer missed one collection in three churn runs, so the table reports
elapsed time and memory only.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 27.6 ms | 4.6 MiB | 0.7 MiB |
| baseline | .NET | 75.8 ms | 24.6 MiB | 6.3 MiB |
| retained | ArcSharp | 85.7 ms | 25.8 MiB | 23.5 MiB |
| retained | .NET | 87.6 ms | 36.9 MiB | 18.7 MiB |
| churn | ArcSharp | 193.8 ms | 36.5 MiB | 34.8 MiB |
| churn | .NET | 120.9 ms | 62.5 MiB | 44.2 MiB |

---

## M15.3 runtime boundary medians (16 December 2026)

`tools/compare-gc.ps1 -Runs 5` ran on Windows x64 with .NET SDK 11.0.101
and Clang 22.1.8. Checksums matched for all three workloads, and all 15
ArcSharp runs reported `live=0`. The .NET pause observer missed a collection
in one churn run. The table reports elapsed time and memory.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 20.4 ms | 4.1 MiB | 0.6 MiB |
| baseline | .NET | 71.1 ms | 23.7 MiB | 6.3 MiB |
| retained | ArcSharp | 81.7 ms | 25.3 MiB | 23.4 MiB |
| retained | .NET | 76.1 ms | 36.1 MiB | 18.7 MiB |
| churn | ArcSharp | 197.3 ms | 36.0 MiB | 34.7 MiB |
| churn | .NET | 108.1 ms | 61.7 MiB | 44.2 MiB |

---

## M15 closeout medians (16 December 2026)

`tools/compare-gc.ps1 -Runs 5` ran on Windows x64 with .NET SDK 11.0.101
and Clang 22.1.8. Checksums matched across both runtimes for all three
workloads, and all 15 ArcSharp runs reported `live=0`. The .NET pause
observer missed one collection in two churn runs. The table reports elapsed
time and memory.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 20.0 ms | 4.1 MiB | 0.6 MiB |
| baseline | .NET | 73.0 ms | 23.8 MiB | 6.3 MiB |
| retained | ArcSharp | 85.6 ms | 25.3 MiB | 23.4 MiB |
| retained | .NET | 75.6 ms | 35.9 MiB | 18.6 MiB |
| churn | ArcSharp | 235.5 ms | 36.0 MiB | 34.7 MiB |
| churn | .NET | 120.9 ms | 61.7 MiB | 44.2 MiB |

---

## M16.1 process and console medians (16 December 2026)

`tools/compare-gc.ps1 -Runs 5` completed on Windows x64. Checksums
matched across both runtimes for all three workloads.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 13.4 ms | 3.9 MiB | 0.6 MiB |
| baseline | .NET | 59.7 ms | 22.8 MiB | 6.3 MiB |
| retained | ArcSharp | 67.1 ms | 25.1 MiB | 23.4 MiB |
| retained | .NET | 60.5 ms | 35.0 MiB | 18.6 MiB |
| churn | ArcSharp | 174.4 ms | 35.8 MiB | 34.7 MiB |
| churn | .NET | 90.6 ms | 60.7 MiB | 44.1 MiB |

---

## M16 closeout medians (18 December 2026)

`tools/compare-gc.ps1 -Runs 5` ran on Windows x64 with .NET SDK 11.0.101
and Clang 22.1.8. Checksums matched across both runtimes for all three
workloads, and all 15 ArcSharp runs reported `live=0`.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 24.2 ms | 4.7 MiB | 0.7 MiB |
| baseline | .NET | 90.2 ms | 24.7 MiB | 6.4 MiB |
| retained | ArcSharp | 82.0 ms | 25.9 MiB | 23.5 MiB |
| retained | .NET | 77.0 ms | 36.9 MiB | 18.7 MiB |
| churn | ArcSharp | 196.0 ms | 36.5 MiB | 34.8 MiB |
| churn | .NET | 107.8 ms | 62.5 MiB | 44.2 MiB |

---

## M17 closeout medians (18 December 2026)

`tools/compare-gc.ps1 -Runs 5` ran on Windows x64 with .NET SDK 11.0.101
and Clang 22.1.8. Checksums matched across both runtimes for all three
workloads, all 15 ArcSharp runs reported `live=0`, and confined objects
performed zero atomic refcount operations.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 24.2 ms | 4.6 MiB | 0.7 MiB |
| baseline | .NET | 73.1 ms | 24.6 MiB | 6.4 MiB |
| retained | ArcSharp | 111.4 ms | 25.9 MiB | 23.5 MiB |
| retained | .NET | 76.7 ms | 36.9 MiB | 18.7 MiB |
| churn | ArcSharp | 286.5 ms | 36.6 MiB | 34.8 MiB |
| churn | .NET | 105.9 ms | 62.6 MiB | 44.2 MiB |

## M18 closeout medians (26 December 2026)

`tools/compare-gc.ps1 -Runs 5` ran on Windows x64 with .NET SDK 11.0.101
and Clang 22.1.8. Checksums matched across both runtimes for all three
workloads and all 15 ArcSharp runs reported `live=0`.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 18.1 ms | 4.0 MiB | 0.7 MiB |
| baseline | .NET | 58.8 ms | 22.9 MiB | 6.3 MiB |
| retained | ArcSharp | 346.3 ms | 47.7 MiB | 47.0 MiB |
| retained | .NET | 63.1 ms | 35.1 MiB | 18.7 MiB |
| churn | ArcSharp | 1,025.7 ms | 151.4 MiB | 156.6 MiB |
| churn | .NET | 92.5 ms | 60.8 MiB | 44.2 MiB |

## M19 closeout medians (26 December 2026)

`tools/compare-gc.ps1 -Runs 5` ran on Windows x64 with .NET SDK 11.0.101
and Clang 22.1.8. Checksums matched across both runtimes for all three
workloads and all 15 ArcSharp runs reported `live=0`.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 18.9 ms | 4.1 MiB | 0.7 MiB |
| baseline | .NET | 59.3 ms | 22.9 MiB | 6.3 MiB |
| retained | ArcSharp | 102.8 ms | 25.2 MiB | 23.4 MiB |
| retained | .NET | 58.9 ms | 35.2 MiB | 18.7 MiB |
| churn | ArcSharp | 275.1 ms | 35.9 MiB | 34.9 MiB |
| churn | .NET | 92.5 ms | 60.8 MiB | 44.2 MiB |

## Runtime and ownership review medians (29 December 2026)

The five-run comparison on Windows x64 (.NET SDK 11.0.101, Clang 22.1.8)
produced matching checksums across both runtimes. All 15 ArcSharp runs
reported `live=0`. ArcSharp peak working set and private commit matched the
previous recorded medians at the displayed precision.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 22.3 ms | 5.2 MiB | 0.9 MiB |
| baseline | .NET | 59.2 ms | 22.9 MiB | 6.3 MiB |
| retained | ArcSharp | 105.6 ms | 26.2 MiB | 23.8 MiB |
| retained | .NET | 74.7 ms | 35.1 MiB | 18.6 MiB |
| churn | ArcSharp | 283.0 ms | 36.9 MiB | 35.0 MiB |
| churn | .NET | 105.9 ms | 60.8 MiB | 44.1 MiB |

## M20 closeout medians (29 December 2026)

`tools/compare-gc.ps1 -Runs 5` ran on Windows x64 with .NET SDK 11.0.101
and Clang 22.1.8. Checksums matched across both runtimes for all three
workloads and all 15 ArcSharp runs reported `live=0`. The empty process is
larger than the M19 baseline because every executable now links the socket
and TLS runtime.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp | 20.1 ms | 5.2 MiB | 0.9 MiB |
| baseline | .NET | 60.1 ms | 22.9 MiB | 6.3 MiB |
| retained | ArcSharp | 103.8 ms | 26.2 MiB | 23.8 MiB |
| retained | .NET | 74.6 ms | 35.1 MiB | 18.6 MiB |
| churn | ArcSharp | 278.7 ms | 36.9 MiB | 35.0 MiB |
| churn | .NET | 92.1 ms | 60.8 MiB | 44.2 MiB |

---

## Release and verify medians (29 December 2026)

The same-session run on Windows x64 used Windows NT 10.0.26300, 20 logical
processors, .NET SDK 11.0.101 and Clang 22.1.8. The command was
`tools/compare-gc.ps1 -Runs 5 -Mode Both`. All 45 measured launches succeeded;
all checksums matched, and all 15 ArcSharp verification launches reported
`live=0`. Release output contained no ARC accounting lines. Both ArcSharp
modes used LLVM `-O2` and the same default Clang C runtime optimisation.
The .NET Release process included the GC pause sampler described above.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp release | 21.3 ms | 5.1 MiB | 0.9 MiB |
| baseline | ArcSharp verify | 21.9 ms | 5.2 MiB | 0.9 MiB |
| baseline | .NET | 59.7 ms | 22.9 MiB | 6.3 MiB |
| retained | ArcSharp release | 72.9 ms | 26.2 MiB | 23.8 MiB |
| retained | ArcSharp verify | 102.5 ms | 26.2 MiB | 23.8 MiB |
| retained | .NET | 62.2 ms | 35.1 MiB | 18.7 MiB |
| churn | ArcSharp release | 180.9 ms | 36.9 MiB | 35.1 MiB |
| churn | ArcSharp verify | 319.0 ms | 36.9 MiB | 35.0 MiB |
| churn | .NET | 106.6 ms | 60.8 MiB | 44.2 MiB |

Removing verification instrumentation reduced median elapsed time by 29%
for the retained workload and 43% for churn. The release build retained
lower peak working set on all three workloads; .NET completed the retained
and churn workloads faster and used less private commit for the retained
set. Peak memory remains broadly unchanged between ArcSharp modes.

The .NET baseline and retained runs had no collections. Churn recorded two
collections on each run. The GC sampler observed both collections on four
of five runs, with a median total pause of 21.982 ms across those complete
traces. The remaining trace missed one collection. ArcSharp has no tracing
collector suspensions, but allocation and last-release destruction can still
contribute latency. These runs measure whole-process elapsed time rather than
per-operation latency.

## Release and verify medians (31 December 2026)

Re-run on Windows x64 after the performance work through #137 (`Windows NT 10.0.26300`, 20 logical processors, .NET SDK 11.0.101, Clang 22.1.8, `tools\compare-gc.ps1 -Runs 5`). All 45 measured launches succeeded with matching checksums and `live=0` on all 15 verification launches.

| Workload | Runtime | Median elapsed | Median peak working set | Median peak private commit |
|---|---|---:|---:|---:|
| baseline | ArcSharp release | 20.3 ms | 5.1 MiB | 1.0 MiB |
| baseline | ArcSharp verify | 21.7 ms | 5.1 MiB | 1.0 MiB |
| baseline | .NET | 58.7 ms | 22.9 MiB | 6.3 MiB |
| retained | ArcSharp release | 67.4 ms | 26.2 MiB | 23.8 MiB |
| retained | ArcSharp verify | 91.4 ms | 26.2 MiB | 23.8 MiB |
| retained | .NET | 74.5 ms | 35.2 MiB | 18.7 MiB |
| churn | ArcSharp release | 125.2 ms | 36.9 MiB | 35.1 MiB |
| churn | ArcSharp verify | 234.2 ms | 36.9 MiB | 35.1 MiB |
| churn | .NET | 105.0 ms | 60.8 MiB | 44.2 MiB |

Compared with the 29 December 2026 medians, ArcSharp release elapsed time fell
from 72.9 ms to 67.4 ms on `retained` and from 180.9 ms to 125.2 ms on `churn`
(with verify falling from 102.5 ms to 91.4 ms and 319.0 ms to 234.2 ms).
The .NET churn runs recorded two collections per run, with complete sampler
traces observing 18.438 ms and 18.935 ms of total pause time.

## What the original numbers support

**The empty process is smaller.** The ArcSharp baseline commits 0.6 MiB and
touches 3.9 MiB of working set. The .NET baseline commits 6.3 MiB and touches
23.1 MiB. Most of that is the runtime and its libraries. It also finishes later
(61 ms against 15 ms), because it has to start the runtime and JIT the
method. This is a property of shipping a small native runtime. It is already
true before any object is allocated.

**Peak working set was lower for ArcSharp on all three programs.** The gap is
19 MiB on the empty program, 10 MiB on the retained set, and 25 MiB on the
churn program.

**Private commit tells a more careful story.** Subtracting the baseline, the
retained set costs ArcSharp about 22.7 MiB and .NET about 12.4 MiB. A live
object is more expensive under ArcSharp: the header is 24 bytes and every
field occupies an 8-byte slot, and the C allocator adds its own overhead. The
.NET object is smaller, and 400,000 of them fitted in the heap without a
collection. Holding a large stable graph uses less private memory on .NET.

**Dropping objects promptly is where ArcSharp's peak stays down.** From the
retained set to the churn program, ArcSharp's private commit rises by 11.3
MiB, which is one batch living beside the retained set. .NET's private commit
rises by 25.5 MiB. The collector kept the heap committed after the batches
became garbage: at exit it still reported 38.3 MiB committed for a heap of
17.4 MiB. Absolute peak commit on the churn program is 34.7 MiB for ArcSharp
and 44.2 MiB for .NET.

**ArcSharp has no tracing collection pauses.** Two
suspensions, the longer of them about 15 ms, fell inside a 91 ms process.
That is the latency claim, and this run supports it. It does not, by itself,
make the program faster. The churn program still finished in 138 ms under
ArcSharp and 91 ms under .NET. The retained set was a tie, at about 60 ms.
The original churn run performed 9.6 million retains. The
[M3 lifetime pass](../roadmap.md#m3--lifetime-pass) reduced that to 9.2
million in the five-run comparison above.

## Other consequences, not measured here

These follow from the memory model. This run does not add evidence for them.

- **Destruction is tied to the last release.** For an acyclic object that is
  already true: the batch dies when the local is overwritten, on that thread,
  and the accounting line reaches `live=0`. A user finaliser (`~T()`) now runs
  at that point, as [M4](../roadmap.md#m4--deterministic-finalisers) specifies.
  The workloads here declare none, so the M4 table above measures only the
  cost of the new destruction path.
- **A cycle leaks.** The workloads are acyclic on purpose. `ARC3100` warns, the
  program stays legal, and an ignored warning leaks. The .NET collector would
  reclaim the same cycle. There is no backup collector.
- **The heap is not compacted.** `malloc` returns blocks to its free list and
  does not slide live objects together. A long-running program can keep a high
  resident size after its live set has shrunk. A short run will not show that.
  The .NET collector can compact, which is an advantage in the other direction
  over a long run.
- **The comparison workloads are single-threaded.** The pauses here are workstation pauses on one heap. Server GC and parallel programs are outside this comparison. M17 separately verifies parallel execution and measures worker throughput.
- **Finalisers and `using`.** `Dispose()` runs when a `using` block completes
  normally. That is already deterministic. It is a different mechanism from a
  finaliser, and this run does not exercise it.

## Repeating the run

```powershell
powershell -ExecutionPolicy Bypass -File tools\compare-gc.ps1 -Runs 5
```

`-Workload baseline`, `retained`, or `churn` runs one program. The script
needs Windows x64, the .NET 11 SDK and `clang`. It defaults to `-Mode Both`,
building ArcSharp with `-O2` and `-O2 --verify` alongside .NET Release.
Use `-Mode Release` or `-Mode Verify` to select a single ArcSharp mode.

At the end of every milestone in the [roadmap](../roadmap.md), run the same
command and record the new medians beside the table above. A slower result does not
fail those milestones. The milestones fail or pass on their own definitions
of done. The comparison only says whether the memory and pause claims still
hold, and whether the retain traffic has come down.
