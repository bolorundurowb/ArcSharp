---
title: Verification and benchmarks
description: The end-to-end verification harness, four-platform native CI matrix, M2 to M3 retain/release reductions, and M20 closeout .NET GC comparison medians.
---

# Verification and benchmarks

ArcSharp's single test gate is `tools/verify.ps1`, which builds the compiler, compiles and executes every sample natively, checks exact stdout, exit codes, and `[arc]` accounting, verifies must-fail diagnostics, runs the Roslyn analyser and language server xUnit suites, checks `ref/ArcSharp.References.Check`, and tests `ArcSharp.Sdk` (including incremental builds and release builds). It also runs one `--check --lower-all` build so unused core library types still lower. After the SDK checks, independent samples compile together using a pool of compiler servers. Native links reuse a cached runtime object when the C sources, target and defines match.

Library checks cover [diagnostic origins](/diagnostics), duplicate types, cross-library cycles and warning suppression under `-Werror`. The harness checks `ARC2018` on labelled declarations and runs a multi-file program that calls an `internal` library method.

The [local source reference](/projects-and-tooling#local-source-references) checks build a library with the .NET SDK, run the native application, compare LLVM IR and exercise incremental builds across a shared dependency.

## Verification harness and CI matrix

GitHub Actions runs `tools/verify.ps1` on every pull request targeting `master` across all four native targets. Platform-independent checks run once on Linux x64. A later push to the same pull request cancels the previous matrix run.

| Platform | Target flag | Runner |
|---|---|---|
| **Windows x64** | `--target windows` | `windows-2025` |
| **Linux x64** | `--target linux-x64` | `ubuntu-24.04` |
| **Linux ARM64** | `--target linux-arm64` | `ubuntu-24.04-arm` |
| **macOS ARM64** | `--target macos-arm64` | `macos-26` (Homebrew LLVM 22) |

### Latest recorded runs

- **Runtime and ownership review (29 December 2026, Windows x64, .NET SDK 11.0.101, Clang 22.1.8):** **382 passed, 0 failed**, including the expanded `m19_sync` sample (`m19 sync PASS`, `alloc=267 dead=267 freed=267 live=0`) and TLS hostname mismatch checks. Clang static analysis reported no findings, and targeted AddressSanitizer and undefined-behaviour trapping checks passed. Linux and macOS were not run on this machine.

- **M20 networking integration (29 December 2026, Windows x64, .NET SDK 11.0.101, Clang 22.1.8):** **382 passed, 0 failed** across the native and shared scopes, including `m20_http_json` (`m20 http json PASS`, `[arc] alloc=3623 dead=3620 freed=3620 live=3`), `m20_dotnet_client` (`m20 dotnet client PASS`, `[arc] alloc=878 dead=865 freed=865 live=13`) and `m20/dotnet-server` (`m20 arc server PASS`, `[arc] alloc=528 dead=515 freed=515 live=13`). Concurrent HTTP allocation counts can vary, so the harness checks `live` for those samples. Linux and macOS were not run on this machine. Five-run GC comparison medians are recorded on this page. The native CI matrix covers all four targets.

- **M20 HTTP server (28 December 2026, Windows x64, .NET SDK 11.0.101, Clang 22.1.8):** **379 passed, 0 failed**, including `m20_http` (`m20 http PASS`, `[arc] alloc=10503 dead=10500 freed=10500 live=3`). The surviving objects are the Unicode tables used by URI parsing. Linux and macOS were not run on this machine.

- **M20 HTTP client (28 December 2026, Windows x64, .NET SDK 11.0.101, Clang 22.1.8):** **378 passed, 0 failed**, including `m20_http_client` (`m20 http client PASS`, `[arc] alloc=14140 dead=14137 freed=14137 live=3`) and `m20_https` (`m20 https PASS`, `[arc] alloc=1028 dead=1025 freed=1025 live=3`). The surviving objects are the Unicode tables used by URI parsing. Request timing can change the HTTP client allocation count, so the harness checks `live=3`. Linux and macOS were not run on this machine.

- **M20 URI and TLS (28 December 2026, Windows x64, .NET SDK 11.0.101, Clang 22.1.8):** **374 passed, 0 failed**, including `m20_uri` (`m20 uri PASS`, `[arc] alloc=191 dead=188 freed=188 live=3`) and `m20_tls` (`m20 tls PASS`, `[arc] alloc=357 dead=357 freed=357 live=0`). The URI sample leaves the Unicode tables used by URI parsing. Linux and macOS were not run on this machine.

- **M19 correctness regressions (Windows x64):** `m19_regressions` printed
  `m19 regressions PASS` with `alloc=316 dead=316 freed=316 live=0`. The harness
  checks balanced accounting for the Base64, regex, list and file-copy regressions.

- **M19.7 data transformation closeout (26 December 2026, Windows x64, .NET SDK 11.0.101, Clang 22.1.8):** **366 passed, 0 failed**, including `m19_transform` (`m19 transform PASS sum=50`, `[arc] alloc=844 dead=844 freed=844 live=0`). Worker timing can change the allocation count; the harness checks that the run is balanced. The same source also ran under .NET. A subsequent Windows x64 native run using distinct temporary files reported `alloc=1098 dead=1098 freed=1098 live=0`. Five-run GC comparison medians are recorded on this page.

- **M19.6 synchronisation and concurrent collections (26 December 2026, Windows x64, .NET SDK 11.0.101, Clang 22.1.8):** **365 passed, 0 failed**, including `m19_sync` (`m19 sync PASS`, `[arc] alloc=254 dead=254 freed=254 live=0`). Worker timing can change the allocation count; the harness checks that the run is balanced. A subsequent Windows x64 run with monitor ownership regressions reported `alloc=267 dead=267 freed=267 live=0`.

- **M19.5 JSON documents and typed serialisation (26 December 2026, Windows x64, .NET SDK 11.0.101, Clang 22.1.8):** **364 passed, 0 failed**, including `m19_json` (`m19 json PASS`, `[arc] alloc=728 dead=728 freed=728 live=0`). A subsequent Windows x64 run with the duplicate-property regression reported `alloc=796 dead=796 freed=796 live=0`.

- **M19.4 file and stream utilities (26 December 2026, Windows x64, .NET SDK 11.0.101, Clang 22.1.8):** **363 passed, 0 failed**, including `m19_files` (`m19 files PASS`, `[arc] alloc=643 dead=643 freed=643 live=0`). The harness checks balanced accounting because host paths and asynchronous completion timing can change the allocation count.

- **M19.3 arrays, memory and collection contracts (26 December 2026, Windows x64, .NET SDK 11.0.101, Clang 22.1.8):** **362 passed, 0 failed**, including `m19_collections` (`m19 collections PASS`, `[arc] alloc=96 dead=96 freed=96 live=0`).

- **M19.2 strings and text (26 December 2026, Windows x64, .NET SDK 11.0.101, Clang 22.1.8):** **361 passed, 0 failed**, including `m19_strings` (`m19 strings PASS`, `[arc] alloc=692 dead=689 freed=689 live=3`). The surviving objects are the Unicode classification and case tables.

- **M19.1 numerics (26 December 2026, Windows x64, .NET SDK 11.0.101, Clang 22.1.8):** **360 passed, 0 failed**, including `m19_numerics` (`m19 numerics PASS`, `[arc] alloc=51 dead=50 freed=50 live=1`). The surviving object is the `Random.Shared` static root.

- **0.4.1 agent skills (22 December 2026, macOS ARM64, .NET SDK 11.0.100):** **354 passed, 0 failed**, including both NuGet skill restoration checks. Separate local installations of the exact 0.4.1 packages verified SDK execution, analyser diagnostics and skill installation.

- **M17 closeout (18 December 2026, Windows x64, .NET SDK 11.0.101, Clang 22.1.8):** **348 passed, 0 failed**, including `m17_publication`, `m17_safe_acquisition`, `m17_worker_pool`, `m17_parallel_verify` (overlapping OS-worker rendezvous, concurrent slot replacement and weak promotion, isolated exceptions, finaliser thread identity, `live=0`), and `m17_confined_nonatomic` (`[arc-shared] retain=0 release=0`).
- **M16 closeout (18 December 2026, Windows x64, .NET SDK 11.0.101, Clang 22.1.8):** **343 passed, 0 failed**, including `files_and_text`, `time_and_json`, and the `m16_cli_report` success and handled-failure fixtures (UTF-8 input larger than the 64-byte read buffer, report on stdout, diagnostics on stderr, handle cleanup, and `live=0`).
- **Incremental SDK build verification (9 December 2026, Windows x64, .NET SDK 11.0.101):** **275 passed, 0 failed**, including 119 sample programs, 5 leak-report checks (`ARC_LEAKS=1`), 111 must-fail diagnostics, runtime abort and CLI checks, cycle and `ARC3200` diagnostics, analyser unit tests, reference surface checks, `ArcSharp.Sdk` incremental build checks, and 5 release-mode (non-`--verify`) checks.
- **Four-platform CI matrix (M12 closeout):** all four native targets passed in the `-O2` verification harness, and LLDB source-level stepping was verified against emitted PDBs on Windows x64 and DWARF line tables on Linux x64.

Run the suite locally from the repository root:

```powershell Windows
powershell -ExecutionPolicy Bypass -File tools\verify.ps1
```

```bash Linux / macOS
pwsh -NoProfile -File tools/verify.ps1
```

### Headline ARC check: cycle vs `WeakReference<T>`

`samples/cycle_strong.cs` and `samples/cycle_weak.cs` build the exact same parent/child graph, differing only in the back-reference type:

```arc-output Strong cycle leaks; WeakReference<T> reclaims everything
cycle_strong:  public Parent owner;                 -> [arc] alloc=3 dead=1 freed=1 live=2
cycle_weak:    public WeakReference<Parent> owner;  -> [arc] alloc=4 dead=4 freed=4 live=0
```

Deliberate leak samples (`cycle_strong`, `cycle_struct`, `finaliser_cycle`, `lambda_cycle`, `event_cycle`) are explicitly asserted to leak and to emit `ARC3100`, documenting the cycle contract rather than hiding it.

## Lifetime pass impact (M2 → M3)

With `ARC_STATS=1`, the M3 lifetime pass reduced total strong retains across the original 34 baseline samples from **418 to 369** and releases from **799 to 750** while keeping identical output, identical `[arc]` accounting, and identical destruction timing observed via `WeakReference<T>`.

| Sample | M2 retains | M3 retains | M2 releases | M3 releases |
|---|---:|---:|---:|---:|
| `inherit` | 17 | 12 | 22 | 17 |
| `refarray` | 26 | 18 | 33 | 25 |
| `properties` | 11 | 7 | 13 | 9 |
| `multifile` | 1 | 0 | 5 | 4 |
| `generics` | 141 | 123 | 213 | 195 |

---

## Comparing with the .NET garbage collector

`tools/compare-gc.ps1` compiles three shared workloads (`bench/`) with both ArcSharp (`-O2 --verify`) and `.NET 11` (`dotnet build -c Release`, workstation concurrent GC, tiered compilation and dynamic PGO disabled) and checks that both runtimes produce identical checksums and `live=0` on ArcSharp:

- **`baseline`:** prints a line and exits (startup and empty runtime footprint).
- **`retained`:** allocates 50 buckets of 8,000 objects (400,000 live objects) and holds them until `Main` returns.
- **`churn`:** holds the retained set, then allocates and replaces 5 successive batches of 25 buckets × 8,000 objects (1,400,360 total allocations).

### Runtime and ownership review medians (29 December 2026)

Windows x64, .NET SDK 11.0.101, Clang 22.1.8, five measured runs after two warm-ups. Checksums matched and all 15 ArcSharp runs reported `live=0`.

| Workload | Runtime | Median elapsed | Peak working set | Peak private commit |
|---|---|---:|---:|---:|
| `baseline` | ArcSharp | 22.3 ms | 5.2 MiB | 0.9 MiB |
| `baseline` | .NET | 59.2 ms | 22.9 MiB | 6.3 MiB |
| `retained` | ArcSharp | 105.6 ms | 26.2 MiB | 23.8 MiB |
| `retained` | .NET | 74.7 ms | 35.1 MiB | 18.6 MiB |
| `churn` | ArcSharp | 283.0 ms | 36.9 MiB | 35.0 MiB |
| `churn` | .NET | 105.9 ms | 60.8 MiB | 44.1 MiB |

### M20 closeout medians (29 December 2026)

Windows x64, .NET SDK 11.0.101, Clang 22.1.8, 5 measured runs after 2 warm-ups (`tools\compare-gc.ps1 -Runs 5`). Checksums matched and all 15 ArcSharp runs reported `live=0`. The empty process is larger than the M19 baseline because every executable now links the socket and TLS runtime.

The separate loopback workload `bench/networking.cs` measured 802 requests/s with one outstanding request and 508 requests/s with eight, with mean request latencies of 1.20 ms and 14.20 ms respectively. The median peak working set was 27.0 MiB. An idle accept used a median of 15.6 ms of process CPU over 2,036 ms, including startup and shutdown.

| Workload | Runtime | Median elapsed | Peak working set | Peak private commit |
|---|---|---:|---:|---:|
| `baseline` | ArcSharp | 20.1 ms | 5.2 MiB | 0.9 MiB |
| `baseline` | .NET | 60.1 ms | 22.9 MiB | 6.3 MiB |
| `retained` | ArcSharp | 103.8 ms | 26.2 MiB | 23.8 MiB |
| `retained` | .NET | 74.6 ms | 35.1 MiB | 18.6 MiB |
| `churn` | ArcSharp | 278.7 ms | 36.9 MiB | 35.0 MiB |
| `churn` | .NET | 92.1 ms | 60.8 MiB | 44.2 MiB |

### What the M20 numbers show

- **Lower peak working set across all three workloads.** ArcSharp used 5.2 MiB at baseline, 26.2 MiB for the retained graph and 36.9 MiB under churn. The corresponding .NET medians were 22.9 MiB, 35.1 MiB and 60.8 MiB.
- **Deterministic reclamation.** ArcSharp has no tracing collector, and all 15 M20 benchmark runs reported `live=0`. Reclamation and finalisation still contribute to elapsed time at the last strong release.
- **Throughput and memory trade-offs.** ArcSharp's retained graph used 23.8 MiB of peak private commit compared with 18.6 MiB for .NET. Under churn, ArcSharp used 35.0 MiB compared with 44.2 MiB for .NET, with median elapsed times of 278.7 ms and 92.1 ms respectively. These measurements include verification counters in the ArcSharp build.

### M19 closeout medians (26 December 2026)

Windows x64, .NET SDK 11.0.101, Clang 22.1.8, 5 measured runs after 2 warm-ups (`tools\compare-gc.ps1 -Runs 5`). Checksums matched and all 15 ArcSharp runs reported `live=0`.

| Workload | Runtime | Median elapsed | Peak working set | Peak private commit |
|---|---|---:|---:|---:|
| `baseline` | ArcSharp | 18.9 ms | 4.1 MiB | 0.7 MiB |
| `baseline` | .NET | 59.3 ms | 22.9 MiB | 6.3 MiB |
| `retained` | ArcSharp | 102.8 ms | 25.2 MiB | 23.4 MiB |
| `retained` | .NET | 58.9 ms | 35.2 MiB | 18.7 MiB |
| `churn` | ArcSharp | 275.1 ms | 35.9 MiB | 34.9 MiB |
| `churn` | .NET | 92.5 ms | 60.8 MiB | 44.2 MiB |

### M12 closeout medians (9 December 2026)

Windows x64, .NET SDK 11.0.101, Clang 22.1.8, 5 measured runs after 2 warm-ups (`tools\compare-gc.ps1 -Runs 5`):

| Workload | Runtime | Median elapsed | Peak working set | Peak private commit |
|---|---|---:|---:|---:|
| `baseline` | ArcSharp | 16.9 ms | 4.0 MiB | 0.6 MiB |
| `baseline` | .NET | 59.5 ms | 22.9 MiB | 6.3 MiB |
| `retained` | ArcSharp | 72.1 ms | 25.2 MiB | 23.4 MiB |
| `retained` | .NET | 60.9 ms | 35.1 MiB | 18.7 MiB |
| `churn` | ArcSharp | 181.2 ms | 35.9 MiB | 34.7 MiB |
| `churn` | .NET | 91.2 ms | 60.8 MiB | 44.2 MiB |

## M14 shared libraries

The [shared library sample](/projects-and-tooling#shared-library-sample)
compares native output and ARC counts for project and package references.
The analyser tests also check that a diagnostic points to the unsupported
statement in the library file.

The five-run Windows x64 comparison on 16 December 2026 used .NET SDK
11.0.101 and Clang 22.1.8. All 15 native runs finished with `live=0`.

| Workload | Median elapsed, ArcSharp / .NET | Median peak working set, ArcSharp / .NET |
|---|---|---|
| Baseline | 27.6 / 75.8 ms | 4.6 / 24.6 MiB |
| Retained | 85.7 / 87.6 ms | 25.8 / 36.9 MiB |
| Churn | 193.8 / 120.9 ms | 36.5 / 62.5 MiB |

## M15 native library exports

The [native shared library sample](/projects-and-tooling#native-shared-libraries)
runs the same scalar exports from C and .NET. Both hosts recover after an
exported call raises an exception, and the verification build reports
`[arc] alloc=4 dead=4 freed=4 live=0` at shutdown. The harness passed on
Windows x64, Linux x64, Linux ARM64 and macOS ARM64 for the merged
[runtime boundary change](https://github.com/bolorundurowb/ArcSharp/actions/runs/49851178557).

## M18.1 timers

The macOS ARM64 harness recorded 349 passed, 0 failed. The timer fixtures checked finite, zero and infinite delays, invalid arguments, and timer progress while all CPU workers were occupied, with balanced ARC accounting.

## M18.2 cancellation and composition

The macOS ARM64 verification harness recorded 352 passed, 0 failed. The cancellation and task composition fixtures verified pre-cancellation, timer cancellation, concurrent completion races, winning task identity, and waiting for all inputs after a fault, with balanced ARC accounting.

## M17 parallel tasks

The M17 fixtures cover graph publication, atomic reference acquisition, worker scheduling, concurrent faults and finalisation, and zero shared-count operations for confined objects. The recorded Windows x64 closeout is 348 passed, 0 failed. See the [parallel tasks guide](/delegates-and-async#parallel-tasks).

## M16.1 process and console

The redirected child process checks argument quoting, UTF-8 input,
environment lookup, independent stdout and stderr, and exit code 23.
On Windows x64 the sample reported `[arc] alloc=26 dead=26 freed=26 live=0`.
The async entry sample verified the empty argument array. See
[Process and console](/core-library#process-and-console).

- **M18.3 file operations (23 December 2026, macOS ARM64, 356 passed, 0 failed):** the `async_files` fixture checks buffer slices,
  EOF, cancellation and timer progress while workers are held by a verification
  gate. On macOS ARM64 it reported `alloc=99 dead=99 freed=99 live=0`.
- The `async_files_workers` fixture completed file I/O while all four CPU workers were occupied, with `alloc=48 dead=48 freed=48 live=0` on macOS ARM64. Continuation allocation counts vary with completion timing.
