# ArcSharp — Verification Results

## Windows x64 at e7724d1 (31 December 2026)

**410 passed, 0 failed** in the full suite (shared and native checks) with
.NET SDK 11.0.101 and Clang 22.1.8. We ran
`powershell -ExecutionPolicy Bypass -File tools\verify.ps1` at the default
`-O2` level. Both `runtime_checks` and `runtime_checks_no_opt` reported
`alloc=131 dead=131 freed=131 live=0`. The IR check found no runtime check
helpers on success paths. See the [five-run benchmark medians](features/gc-comparison.md#windows-x64-at-e7724d1-31-december-2026).

The scheduler and allocation investigation repeated the full Windows x64 suite with 410 passed and zero failed. See the [runtime cost investigation](features/runtime-costs.md) for five-run benchmark medians, experimental variants and limitations.

The [runtime optimisation follow-ups](features/runtime-cost-followups.md) repeated the Windows x64 full suite (410 passed, zero failed) and passed 126 final stress processes across the baseline and five temporary candidates, including ARC checking mode.

## Running the suite

Run `pwsh -NoProfile -File tools/verify.ps1` on a supported host. After the
SDK checks, independent samples compile together using a pool of compiler servers; pass `-Jobs 1` to keep the
old sequential order. The harness
selects the native target by default. CI passes `-Target` explicitly for each
runner. `-Clang <path>` overrides the default, which is
`C:/Program Files/LLVM/bin/clang.exe` on Windows and `clang` on `PATH` elsewhere.
See [Getting started](getting-started.md) for the prerequisites.

The harness builds the compiler with the .NET 11 SDK selected by `global.json`,
starts compiler servers on demand, checks cold CLI and warm server diagnostics and IR for alternating executable, library and edited inputs,
checks one `--check --lower-all` build so unused core library types still lower,
checks scheduler omission in synchronous churn IR and scheduler presence in an indirect async program,
builds each sample's LLVM module in memory, writes the object file through the LLVM C API
after running the [LLVM optimisation pipeline](features/optimisation-pipeline.md)
(`-O2` by default; pass `-OptLevel 0` for the unoptimised build, which the
harness also exercises by omitting the optimisation flag for two samples each
run), and uses `clang` to link it
with `runtime/arc_runtime.c` into a native executable. The compiler reuses a
cached runtime object when the sources, target, defines and optimisation level match,
runs it, and checks program output, exit status,
and ARC accounting. It checks that native sample builds leave no `.ll` file
and that the emit-only warning checks produce one. It runs every sample with [ARC checking](features/arc-checking-mode.md)
enabled. It also compiles the must-fail samples, checks the `ARC3100` cycle
warnings, runs the analyser and [language server](features/language-server.md)
unit tests, and checks the reference assembly
surface, including the exception, delegate and task APIs from `corelib/`. The
CI matrix includes Windows x64, Windows ARM64, Linux x64, Linux ARM64 and macOS ARM64.
A separate Linux x64 job runs the platform-independent checks once: analyser
and language-server tests, the reference surface, must-fail diagnostics,
command-line errors, and cycle warnings. Each native job still compiles and
runs every sample. Local `tools/verify.ps1` runs both sets by default.
Pass `-Scope Shared` or `-Scope Native` to run one set.
A later push to the same pull request cancels the previous matrix run.
All four jobs passed for the M13 closeout on
[PR #66](https://github.com/bolorundurowb/ArcSharp/actions/runs/48599624389).
The tables below record the earlier Windows x64 baseline.

Each run prints `[arc] alloc=A dead=D freed=F live=L` to stderr:
`alloc` = objects created, `dead` = objects whose strong count hit 0 (destructor
ran), `freed` = allocations whose weak count reached zero, `live` = `alloc − dead` (objects
still retained at exit). **`live=0` means no leaks.**

Peak memory and collector pauses are a separate measurement. The programs in
`bench/` are compiled with ArcSharp and with the ordinary .NET runtime by
`tools\compare-gc.ps1`. The [GC comparison](features/gc-comparison.md) records the original results,
milestone medians and the latest
[release and verification comparison](features/gc-comparison.md#release-and-verify-medians-29-december-2026).
The latter completed 45 measured runs on Windows x64 with matching checksums;
all 15 ArcSharp verification runs reported `live=0`. Release measurements
exclude ARC verification counters.
The script is not part of this harness, and GitHub Actions does not run it.
The numbers depend on the machine.

## Runtime and ownership review (29 December 2026)

The full Windows x64 verification harness reported **382 passed, 0 failed**
with .NET SDK 11.0.101 and Clang 22.1.8. The synchronisation sample now
exercises volatile reference replacement and clearing, integer atomic wraparound,
monitor timeout and pulse behaviour, and destruction of an entered monitor.

| Sample | Output | Accounting |
|---|---|---|
| `m19_sync` | `m19 sync PASS` | `alloc=267 dead=267 freed=267 live=0` |
| `async_files` | `async files PASS` | `alloc=111 dead=111 freed=111 live=0` |
| `m18_cli_async` | `m18 cli async PASS bytes=35` | `alloc=314 dead=314 freed=314 live=0` |
| `m20_tls` | `m20 tls PASS` | `alloc=349 dead=349 freed=349 live=0` |
| `m20_tls_mismatch` | `m20 tls reject PASS` | `alloc=63 dead=63 freed=63 live=0` |

Clang static analysis reported no findings in either runtime build mode.
AddressSanitizer checks passed for synchronisation, shared reference
acquisition, deep finalisation, exception unwinding and file I/O. The two
concurrency samples passed ten repeated runs each. Undefined-behaviour
trapping also passed for the synchronisation, decimal, numeric and
shared-reference samples. A native boundary test exercised invalid byte
ranges, embedded NULs, an oversized TLS input and monitor entry reclamation.
Linux and macOS were not run on this machine.

## M20 networking integration (29 December 2026)

Windows x64 verification reported **382 passed, 0 failed** across the
native (228) and shared (154) scopes (.NET SDK 11.0.101, Clang 22.1.8).
The URI sample was also rerun after its final parser correction. Linux and
macOS were not run on this machine. The M20 samples printed:

| Sample | Output | Accounting |
|---|---|---|
| `m20_net_foundations` | `m20 net foundations PASS` | `alloc=185 dead=175 freed=175 live=10` |
| `m20_sockets` | `m20 sockets PASS` | `alloc=278 dead=268 freed=268 live=10` |
| `m20_uri` | `m20 uri PASS` | `alloc=469 dead=466 freed=466 live=3` |
| `m20_http_client` | `m20 http client PASS` | `alloc=13865 dead=13862 freed=13862 live=3` |
| `m20_http` | `m20 http PASS` | `alloc=10595 dead=10592 freed=10592 live=3` |
| `m20_http_json` | `m20 http json PASS` | `alloc=3623 dead=3620 freed=3620 live=3` |
| `m20_tls` | `m20 tls PASS` | `alloc=349 dead=349 freed=349 live=0` |
| `m20_tls_reject` | `m20 tls reject PASS` | `alloc=61 dead=61 freed=61 live=0` |
| `m20_https` | `m20 https PASS` | `alloc=1024 dead=1021 freed=1021 live=3` |
| `m20_https_reject` | `m20 https reject PASS` | `alloc=152 dead=149 freed=149 live=3` |
| `m20_tls_mismatch` | `m20 tls reject PASS` | `alloc=61 dead=61 freed=61 live=0` |
| `m20_https_mismatch` | `m20 https reject PASS` | `alloc=152 dead=149 freed=149 live=3` |
| `m20_dotnet_client` | `m20 dotnet client PASS` | `alloc=878 dead=865 freed=865 live=13` |
| `m20/dotnet-server` | `m20 arc server PASS` | `alloc=528 dead=515 freed=515 live=13` |

The surviving objects are the `IPAddress` constants, their address buffers,
and the Unicode tables used by URI parsing. Concurrent HTTP allocation
counts can vary, so the harness checks `live` for those samples.

`tools/compare-gc.ps1 -Runs 5` recorded the medians in
[GC comparison](features/gc-comparison.md). The native CI matrix covers all four targets. Loopback network measurements are recorded in [Networking](features/networking.md#loopback-measurements).

## M20 HTTP server (28 December 2026)

The full Windows x64 verification harness reported **379 passed, 0 failed**
(.NET SDK 11.0.101, Clang 22.1.8). Linux and macOS were not run on this
machine. `m20_http` printed `m20 http PASS` and
`alloc=10503 dead=10500 freed=10500 live=3`. The surviving objects are the
Unicode tables used by URI parsing. The harness checks `live=3`.

## M20 HTTP client (28 December 2026)

The full Windows x64 verification harness reported **378 passed, 0 failed**
(.NET SDK 11.0.101, Clang 22.1.8). Linux and macOS were not run on this
machine. The HTTP client samples printed:

| Sample | Output | Accounting |
|---|---|---|
| `m20_http_client` | `m20 http client PASS` | `alloc=14140 dead=14137 freed=14137 live=3` |
| `m20_https` | `m20 https PASS` | `alloc=1028 dead=1025 freed=1025 live=3` |
| `m20_https_reject` | `m20 https reject PASS` | `alloc=125 dead=122 freed=122 live=3` |
| `m20_https_mismatch` | `m20 https reject PASS` | `alloc=125 dead=122 freed=122 live=3` |

The surviving objects are the Unicode tables used by URI parsing. Request
timing can change the HTTP client allocation count, so the harness checks
`live=3` for `m20_http_client`.

## M20 URI and TLS (28 December 2026)

The full Windows x64 verification harness reported **374 passed, 0 failed**
(.NET SDK 11.0.101, Clang 22.1.8). Linux and macOS were not run on this
machine. The networking samples printed:

| Sample | Output | Accounting |
|---|---|---|
| `m20_net_foundations` | `m20 net foundations PASS` | `alloc=185 dead=175 freed=175 live=10` |
| `m20_sockets` | `m20 sockets PASS` | `alloc=278 dead=268 freed=268 live=10` |
| `m20_uri` | `m20 uri PASS` | `alloc=191 dead=188 freed=188 live=3` |
| `m20_tls` | `m20 tls PASS` | `alloc=357 dead=357 freed=357 live=0` |
| `m20_tls_reject` | `m20 tls reject PASS` | `alloc=61 dead=61 freed=61 live=0` |
| `m20_tls_mismatch` | `m20 tls reject PASS` | `alloc=61 dead=61 freed=61 live=0` |

The surviving foundation and socket objects are the `IPAddress` constants and
their address buffers. The URI sample leaves the Unicode tables used by URI
parsing.

## M19 correctness regressions

A native Windows x64 run of `samples/m19_regressions.cs` with ARC checking
enabled printed `m19 regressions PASS` and
`alloc=316 dead=316 freed=316 live=0`. It checks Base64 padding and whitespace,
empty regular-expression repetitions, self-addition to a list and preservation
of a file when a self-copy is rejected. Path-dependent allocations may vary.

## M19.7 data transformation closeout (26 December 2026)

The full Windows x64 verification harness reported **366 passed, 0 failed**
(.NET SDK 11.0.101, Clang 22.1.8). `samples/m19_transform.cs` printed
`m19 transform PASS sum=50` with `alloc=844 dead=844 freed=844 live=0`.
Worker timing can change the allocation count, so the harness checks that
the run is balanced and `live` is 0. The same source also printed
`m19 transform PASS sum=50` under the ordinary .NET runtime.
A subsequent Windows x64 native run using distinct temporary files reported
`alloc=1098 dead=1098 freed=1098 live=0`.

`tools/compare-gc.ps1 -Runs 5` recorded the medians in
[GC comparison](features/gc-comparison.md).

## M19.6 synchronisation and concurrent collections (26 December 2026)

The full Windows x64 verification harness reported **365 passed, 0 failed**
(.NET SDK 11.0.101, Clang 22.1.8). `samples/m19_sync.cs` printed
`m19 sync PASS` with `alloc=254 dead=254 freed=254 live=0`. Worker timing can
change the allocation count, so the harness checks that the run is balanced
and `live` is 0. A subsequent Windows x64 native run with monitor ownership
regressions printed the same output with `alloc=267 dead=267 freed=267 live=0`.

## M19.5 JSON documents and typed serialisation (26 December 2026)

The full Windows x64 verification harness reported **364 passed, 0 failed**
(.NET SDK 11.0.101, Clang 22.1.8). `samples/m19_json.cs` printed
`m19 json PASS` with `alloc=728 dead=728 freed=728 live=0`.
A subsequent Windows x64 native run with the duplicate-property regression
printed the same output with `alloc=796 dead=796 freed=796 live=0`.

## M19.4 file and stream utilities (26 December 2026)

The full Windows x64 verification harness reported **363 passed, 0 failed**
(.NET SDK 11.0.101, Clang 22.1.8). `samples/m19_files.cs` printed
`m19 files PASS` with `alloc=643 dead=643 freed=643 live=0`.
Host-dependent paths and asynchronous completion timing can change the
allocation count. The harness requires all allocations to be freed and
`live` to be 0.

## M19.3 arrays, memory and collection contracts (26 December 2026)

The full Windows x64 verification harness reported **362 passed, 0 failed**
(.NET SDK 11.0.101, Clang 22.1.8). `samples/m19_collections.cs` printed
`m19 collections PASS` with `alloc=96 dead=96 freed=96 live=0`. Distinct now
uses a list scan so comparer overloads can share one iterator, which changed
the `linq_basic`, `linq_grouping_joins` and `linq_query` accounting.

## M19.2 strings and text (26 December 2026)

The full Windows x64 verification harness reported **361 passed, 0 failed**
(.NET SDK 11.0.101, Clang 22.1.8). `samples/m19_strings.cs` printed
`m19 strings PASS` with `alloc=692 dead=689 freed=689 live=3`. The surviving
objects are the Unicode classification and case tables.

## M19.1 numerics (26 December 2026)

The full Windows x64 verification harness reported **360 passed, 0 failed**
(.NET SDK 11.0.101, Clang 22.1.8). `samples/m19_numerics.cs` printed
`m19 numerics PASS` with `alloc=51 dead=50 freed=50 live=1`. The surviving
object is the `Random.Shared` static root. The harness now writes redirected
standard input without a UTF-8 preamble, so `process-console` stays valid
under Windows PowerShell 5.1 when the console input code page is 65001.

## M18.4 & M18.5 closeout (26 December 2026)

Direct `--verify --run` runs with `ARC_CHECK=1` on Windows x64 (.NET SDK
11.0.101, Clang 22.1.8) reported balanced ARC accounting with `live=0` for the
new M18.4 and M18.5 fixtures:

| Sample | Output | Accounting |
|---|---|---|
| `m18_async_disposal` | `m18 async disposal PASS` | `alloc=297 dead=297 freed=297 live=0` (interleaving-dependent) |
| `m18_shutdown_unhandled` | `Unhandled exception.` (exit 70) | `alloc=27 dead=27 freed=27 live=0` (interleaving-dependent) |
| `m18_cli_async` | `m18 cli async PASS bytes=35` | `alloc=302 dead=302 freed=302 live=0` (interleaving-dependent) |

See the [M18 closeout medians](features/gc-comparison.md#m18-closeout-medians-26-december-2026)
for the five-run GC comparison results.

## 0.4.1 agent skills (22 December 2026)

The full macOS ARM64 verification harness reported **354 passed, 0 failed**
with the .NET SDK 11.0.100. Both package checks confirmed that the restored
skill files match their repository copies. Separate local installs of the
0.4.1 packages ran the SDK sample with `alloc=6 dead=6 freed=6 live=0`,
reported `ARC3100` from the analyser for a strong cycle, and copied both
skill directories from each package into a temporary agent skills directory.

## M18.1 timers (22 December 2026)

The full macOS ARM64 verification harness reported **349 passed, 0 failed**.
Direct runs of the new fixtures with `ARC_CHECK=1` reported:

| Sample | Output | Accounting |
|---|---|---|
| `m18_timers` | `m18 timers PASS` | `alloc=31 dead=31 freed=31 live=0` |
| `m18_timer_workers` | `m18 busy workers PASS` | `alloc=47 dead=47 freed=47 live=0` (interleaving-dependent) |

## M18.3 overlapped file operations (23 December 2026)

The full macOS ARM64 verification run reported **356 passed, 0 failed**.
The two new fixtures reported balanced ARC accounting with zero live objects.
Continuation allocation counts vary with native completion timing.

## M18.2 cancellation and composition (22 December 2026)

The full macOS ARM64 verification harness reported **352 passed, 0 failed**.
Direct runs of the new fixtures under `ARC_CHECK=1` reported:

| Sample | Output | Accounting |
|---|---|---|
| `m18_cancellation` | `m18 cancellation PASS` | `alloc=75 dead=75 freed=75 live=0` |
| `m18_task_composition` | `m18 composition PASS` | `alloc=106 dead=106 freed=106 live=0` |
| `m18_cancellation_race` | `m18 cancellation race PASS` | `alloc=344 dead=344 freed=344 live=0` |

Allocation counts depend on scheduler interleavings. The harness checks balanced
counts for each fixture.

## M17 parallel tasks and selective atomic reference counting (18 December 2026)

The M17 verification suite exercises `m17_publication`, `m17_safe_acquisition`,
`m17_worker_pool`, `m17_parallel_verify`, and `m17_confined_nonatomic` under
`ARC_CHECK=1` and `ARC_SHARED_STATS=1`. The parallel rendezvous ran overlapping
CPU jobs on distinct OS worker threads, forced concurrent publication, shared
slot replacement, weak promotion during finalisation, isolated worker
exceptions, and derived-before-base finalisation on the last-releasing worker
thread, all with `alloc == dead == freed` and `live=0`. The single-threaded
`m17_confined_nonatomic` fixture reported `[arc-shared] retain=0 release=0`.
On four workers, four 50M-iteration CPU kernels ran in 41 ms versus 162 ms
sequentially (3.95x speedup). The full Windows x64 suite reported **348 passed,
0 failed**. See [Parallel tasks (M17)](features/parallel-tasks.md) and the
[M17 closeout medians](features/gc-comparison.md#m17-closeout-medians-18-december-2026).

## M16 extended base class library (18 December 2026)

The M16 closeout fixture `m16_cli_report` streams a UTF-8 JSON file larger
than its 64-byte read buffer, aggregates records in `Dictionary<string, int>`,
measures elapsed time with `Stopwatch`, formats a UTC timestamp with
`DateTimeOffset.UtcNow`, and emits a JSON report to stdout with diagnostics on
stderr. Both the success run (`exit=0`) and the malformed-input failure run
(`exit=2`) reported `live=0` and closed their file handles before exit. The
full Windows x64 suite reported **343 passed, 0 failed**. See the
[M16 closeout medians](features/gc-comparison.md#m16-closeout-medians-18-december-2026),
[Files and text](features/files-and-text.md), and
[Time and JSON](features/time-and-json.md).

## M16.1 process and console

The harness launches `process_console` as a redirected child process. The
argument vector includes spaces, quotes, an empty argument, a trailing
backslash and Unicode. The child reads a 302-code-unit line, an empty line
and an unterminated final line, checks present and missing environment
variables, and returns exit code 23. On Windows x64, stdout was
`process ok`, stderr included `process diagnostic`, and the report was
`[arc] alloc=26 dead=26 freed=26 live=0`. The async entry fixture printed
`async arguments=0` and reported `[arc] alloc=7 dead=7 freed=7 live=0`.
The full Windows x64 suite reported **339 passed, 0 failed**.
See [Process arguments, console and environment](features/process-and-console.md).

## M15 native library exports

The [native shared library sample](features/native-shared-libraries.md#run-the-c-and-net-hosts)
uses the same exported functions from C and from .NET via `DllImport`. The
harness checks the mixed-width integer and floating-point results, repeated
calls, rejection of a call from a different thread, recovery after an escaped
divide-by-zero exception and finalisation of a value held in a static struct.
Both hosts emit `[arc] alloc=4 dead=4 freed=4 live=0` at shutdown.
The matrix passed on Windows x64, Linux x64, Linux ARM64 and macOS ARM64 for
the merged [runtime boundary change](https://github.com/bolorundurowb/ArcSharp/actions/runs/49851178557).
The closeout run on Windows x64 on 16 December 2026 reported
**337 passed, 0 failed**, including both host checks.
See the [M15 closeout medians](features/gc-comparison.md#m15-closeout-medians-16-december-2026)
for the separate five-run GC comparison.

## Installer checks

On 10 December 2026, `tools/verify.ps1 -Target macos-arm64` reported
**274 passed, 0 failed** with .NET SDK 11.0.100. The installer smoke test
also passed on macOS ARM64 with PolyInstall v3.0.0. It built and ran the CLI sample from outside the install
directory, ran the same sample through the matching SDK using `ARCSHARP_HOME`,
and confirmed that uninstall removed the runtime, compiler and added shell
settings while preserving an existing shell setting. Pull requests run the
installer check on Windows x64 and Linux x64 using a local CI package. The
tagged workflow runs the check on each installer host before uploading the
setup binary.
See [Installer](features/installer.md#build-and-verify).

## Windows verification with language server tests

On 11 December 2026, `tools\verify.ps1` reported **276 passed, 0 failed**
on Windows x64 with .NET SDK 11.0.101. This run includes the language
server unit test check.

## Incremental SDK build checks

On 9 December 2026, `tools\verify.ps1` reported **275 passed, 0 failed**
on Windows x64 with .NET SDK 11.0.101.

The SDK checks exercise two successive builds of the same project, then edit,
add and remove a source file, change an option, and delete the executable.
Windows also checks that deleting the PDB triggers a rebuild. The harness
checks whether each build invokes the compiler.

## M14 shared library closeout

On 16 December 2026 the Windows x64 harness reported **330 passed, 0 failed** with .NET SDK 11.0.101.

The [two applications](features/shared-library-sample.md) use the same
`Labels.cs` and `Scale.cs`. The harness compares their standard output
and complete accounting lines, then recompiles the package response file.
The package tests also check the file and origin on unsupported syntax,
a missing BCL namespace, a reserved namespace, duplicate types and a
strong cycle. The cycle fails under `-Werror` and succeeds with
`--nowarn ARC3100`.

| Check | Input | ARC accounting | Output |
|---|---|---|---|
| `sdk/source-app` | Project reference | alloc=3 dead=3 freed=3 **live=0** | `twice=42` |
| `sdk/package-app` | Local NuGet feed | alloc=3 dead=3 freed=3 **live=0** | `twice=42` |
| `package_response` | Replayed package response file | alloc=3 dead=3 freed=3 **live=0** | `twice=42` |

See the [five-run comparison](features/gc-comparison.md#m14-closeout-medians-16-december-2026)
for peak memory and elapsed time.

## NuGet source packages

On 15 December 2026 the Windows x64 harness reported **322 passed, 0 failed**.
The [package checks](features/source-packages.md) include a stale lock file,
a missing assets file and dependency order through a metapackage. The native
package application printed `twice=42` with `alloc=3 dead=3 freed=3 live=0`.

## Local source references

On 14 December 2026 the full Windows x64 harness reported **313 passed, 0 failed** with .NET SDK 11.0.101.

The [source project sample](features/local-source-references.md) builds
`TextTools` with the .NET SDK. The native application references only
`TextTools`, which references `Numbers`. The harness checks that a second
reference to `Numbers` preserves source order and produces identical LLVM
IR. It also checks incremental builds, exclusions, diagnostic origins,
missing opt-in and circular project references.

| Sample | What it checks | ARC accounting | Output |
|---|---|---|---|
| `sdk/source-app` | The packed SDK compiles the application and both libraries. | alloc=3 dead=3 freed=3 **live=0** | `twice=42` |
| `source_shuffled` | The CLI compiles the same files in a different order. | alloc=3 dead=3 freed=3 **live=0** | `twice=42` |

## Library check mode

On 12 December 2026 the full Windows x64 harness reported **287 passed, 0 failed** with .NET SDK 11.0.101.

The harness checks a library without an entry point, compares diagnostics for
open and closed generic code, and checks a strong cycle with and without
`-Werror`. Each case checks that the output directory stays empty. See
[Checking source libraries](features/library-check.md).

## Library diagnostics

On 14 December 2026 the full Windows x64 harness reported **296 passed, 0 failed** with .NET SDK 11.0.101.

The [library diagnostics](features/library-diagnostics.md) checks cover
duplicate owners, a cycle spanning two libraries, and selective suppression
of Roslyn and ArcSharp warnings under `-Werror`. The harness also checks
that errors and informational diagnostics survive suppression.

## Source library boundaries

On 14 December 2026 the full Windows x64 harness reported **302 passed, 0 failed** with .NET SDK 11.0.101.

The [boundary checks](features/library-boundaries.md) reject labelled types
in `System` and child namespaces, including an escaped file-scoped name
and a partial type shared with the application. They accept unlabelled
application declarations, imports and similarly named namespaces. Both
multi-file runs printed `twice=42` with `alloc=4 dead=4 freed=4 live=0`.

## Response-file and origin checks

On 11 December 2026, `tools/verify.ps1` reported **281 passed, 0 failed**
on Windows x64 with .NET SDK 11.0.101.

| Sample | What it checks | ARC accounting | Output |
|---|---|---|---|
| `multifile_response` | An application calls an `internal` method on an `internal` type in a labelled source file whose path contains spaces | alloc=4 dead=4 freed=4 **live=0** | `twice=42` |

The usage checks also exercise a missing origin value, a missing response
file, a nested response-file reference, and an origin change that takes
effect across a response-file boundary. See
[Response files and input origins](features/response-files.md).

## Results (119 samples, Windows x64, 7 December 2026)

`tools\verify.ps1` reported **267 passed, 0 failed** with the .NET 11.0.100 SDK.
Every sample was compiled through the [LLVM optimisation
pipeline](features/optimisation-pipeline.md) at `-O2`. The harness ran two
further samples without an optimisation flag to exercise the compiler's
default. The run used the
[LLVM C API object writer](features/llvm-c-api.md) for every
sample and checked [PDB output and allocation stacks](features/debug-information.md).
The harness covers 119 sample programs, 5 leak-report checks (`ARC_LEAKS=1`),
111 must-fail diagnostics, run-time abort and command-line checks, cycle and
`ARC3200` diagnostics, analyser tests, the reference surface, the [ArcSharp SDK](features/arcsharp-sdk.md) (5 checks), and 5 release
checks. The sample, leak and abort checks build with `--verify`. The release
checks build five samples without it, with the verification environment
variables set, and require the same exit codes and output with no accounting
lines. See [Verify build mode](features/verify-build-mode.md).
`live=0` means every object was reclaimed.
`byref` allocates nothing because it uses only value types, and `numerics` allocates only the strings of one concatenation check.
`cycle_strong`, `cycle_struct`, `finaliser_cycle`, `lambda_cycle` and `event_cycle` are the leaks the harness
asserts on purpose.

| Sample | Exercises | ARC accounting | Output |
|---|---|---|---|
| `inherit` | single inheritance, `virtual`/`override`, `: base(...)`, arrays, `for`, string concat | alloc=5 dead=5 freed=5 **live=0** | `25`, `sum=42` |
| `interface` | interface declaration and dispatch through an interface-typed variable (itable) | alloc=8 dead=8 freed=8 **live=0** | `rect=12`, `circle=75` |
| `refarray` | `T[]` of reference elements; per-element release on array teardown | alloc=7 dead=7 freed=7 **live=0** | `refarray sum=5` |
| `statics` | static fields and static methods, `int Main()` returns exit code 3 | alloc=3 dead=3 freed=3 **live=0** | `count=3` |
| `fib` | recursion, `long` return, `while`, `Console.Write` | alloc=22 dead=22 freed=22 **live=0** | `fib(10)=55` |
| `floats` | `float`/`double` literals, arithmetic, comparisons including NaN, and string concatenation | alloc=7 dead=7 freed=7 **live=0** | `area=19.6349` |
| `weak_null` | a `WeakReference<T>` whose target is destroyed, so `TryGetTarget` returns false | alloc=4 dead=4 freed=4 **live=0** | `weak-after-death is null: PASS` |
| `cycle_weak` | parent/child graph broken with `WeakReference<T>` | alloc=4 dead=4 freed=4 **live=0** | `done (weak cycle)` |
| `cycle_weakref` | the same cycle, also broken with `WeakReference<T>` | alloc=4 dead=4 freed=4 **live=0** | `done (WeakReference cycle)` |
| `weakref_get` | `WeakReference<T>.TryGetTarget(out var)` after the target died | alloc=4 dead=4 freed=4 **live=0** | `false (PASS under ARC)` |
| `cycle_strong` | the same graph with a **strong** back-reference | alloc=3 dead=1 freed=1 **live=2** | `done (strong cycle)` |
| `lambdas` | Shared local and parameter capture, escaping receiver, static lambda and catchable null invocation | alloc=14 dead=14 freed=14 **live=0** | `lambdas PASS` |
| `nested_closures` | Escaping nested lambdas, fresh iteration cells, mutual recursion, generic specialisation, `ref` arguments and local-function delegate equality and removal | alloc=43 dead=43 freed=43 **live=0** | `nested closures ok` |
| `event_cycle` | An event handler captures its publisher. `ARC3100` warns about the intentional leak | alloc=4 dead=1 freed=1 **live=3** | `event capture cycle` |
| `lambda_cycle` | A delegate field holds a lambda that captures the same receiver. `ARC3100` warns about the intentional leak | alloc=4 dead=1 freed=1 **live=3** | `lambda capture cycle` |
| `cycle_struct` | a **strong** cycle that runs through an inline struct field | alloc=3 dead=1 freed=1 **live=2** | `done (struct cycle)` |
| `multifile` | `mf_main.cs` and `mf_lib.cs` compiled together; the application calls `Sample.Library.Greeter.Twice` across files | alloc=4 dead=4 freed=4 **live=0** | `twice=42` |
| `numerics` | `byte`/`sbyte`/`short`/`ushort`/`uint`/`ulong`, unsigned arithmetic, casts, and the largest `ulong` printed by concatenation and by `Console.WriteLine` | alloc=4 dead=4 freed=4 **live=0** | `18446744073709551615` |
| `byref` | `ref`, `out`, and `in` parameters | alloc=0 dead=0 freed=0 **live=0** | `3` |
| `properties` | auto-properties | alloc=2 dead=2 freed=2 **live=0** | `Alice` |
| `isas` | `is` and `as` runtime type checks | alloc=5 dead=5 freed=5 **live=0** | `as Cat: null` |
| `covariance` | covariant store of a compatible reference element | alloc=3 dead=3 freed=3 **live=0** | `stored Dog` |
| `longconcat` | `long` and `uint` values converted to strings by concatenation; regression test for the 32-bit `long` truncation on Windows | alloc=7 dead=7 freed=7 **live=0** | `concat=20000000000 uint=3000000000` |
| `using_stmt` | `using`/`IDisposable`: declaration and expression forms, virtual and itable dispatch of `Dispose`, a `null` resource (cleanup skipped), and cleanup on the `return` path | alloc=25 dead=25 freed=25 **live=0** | `dispose a`, `tmp delete`, `db closed`, `disposals=3` |
| `structs` | struct code generation: value semantics, reference fields, `ref`/`out`, structs inside classes, nested structs, and a temporary struct method call | alloc=66 dead=66 freed=66 **live=0** | `a.sum=5`, `card=card copy tags=1,2`, `temp=42` |
| `boolprint` | `Console.WriteLine` of a false comparison, and concatenation of `bool` values | alloc=9 dead=9 freed=9 **live=0** | `cmp=False/True direct=False` |
| `unicode` | `\u` and `\U` escapes and UTF-16 length | alloc=9 dead=9 freed=9 **live=0** | `A`, `letter=A match=True units=2` |
| `string_library` | UTF-16 indexing, string methods, primitive and composite formatting, builder snapshots and exception cleanup | alloc=104 dead=104 freed=104 **live=0** | `string library PASS` |
| `string_builder_growth` | Empty/null input, growth boundaries, bulk append, Unicode code units, immutable snapshots and reuse | alloc=35 dead=35 freed=35 **live=0** | `StringBuilder growth PASS` |
| `literal_constants` | Empty, embedded NUL, supplementary and unpaired UTF-16 code units | alloc=5 dead=5 freed=5 **live=0** | `literal constants PASS` |
| `overloads` | static and instance methods that share a name and an arity, chosen by argument type | alloc=19 dead=19 freed=19 **live=0** | `int=7 str=ok 4 4` |
| `charprint` | `Console.WriteLine` of a `char`, and concatenation of a `char` | alloc=5 dead=5 freed=5 **live=0** | `concat=B direct=A` |
| `staticprop` | a static auto-property, read and written | alloc=3 dead=3 freed=3 **live=0** | `count=4` |
| `leaks` | a static root, an unreachable class cycle, and an unreachable cycle through a reference array. With `ARC_LEAKS=1` the report marks `Node` as `root=static` and the others as `root=unreachable`, and prints the `Parent`/`Child` and `<ref[]>`/`Cell` cycles | alloc=7 dead=1 freed=1 **live=6** | `leaks reported` |
| `leaks_deep` | a 10,000-node chain from a static field and an unreachable 10,000-node ring. With `ARC_LEAKS=1` the report marks every `Link` as `root=static` and every `Ring` as `root=unreachable`, and prints one `Ring` cycle, without overflowing the native stack | alloc=20001 dead=1 freed=1 **live=20000** | `deep leaks built` |
| `generics` | two-file generic classes/interfaces, generic bases and virtual dispatch, methods and inference, recursion, independent statics, arrays and weak references as arguments, constraints, and primitive default construction | alloc=72 dead=72 freed=72 **live=0** | `generic=42,hello`, `dispatch=7,7`, `infer=11,hello,9`, `owners=after,hello,made`, `counts=2,1`, `arrays=11,array`, `weak=made`, `types=True,True`, `generics PASS` |
| `generic_dispatch` | interface, `virtual`, `abstract` and `override` generic methods, a generic owner, a constrained call, and an instantiation first reached inside an override | alloc=31 dead=31 freed=31 **live=0** | `generic dispatch PASS` |
| `static_abstract` | `static abstract` and `static virtual` members called through a type parameter: a method, operators, a property with a setter, and a default body, for a class and a struct | alloc=21 dead=21 freed=21 **live=0** | `static abstract PASS` |
| `generic_inference` | Roslyn inference for widening, base and derived arguments, array elements, nested generic types, `out` arguments, a constraint on another type parameter, and the non-generic overload | alloc=43 dead=43 freed=43 **live=0** | `widened=2.5`, `overload=int,generic,generic`, `generic inference PASS` |
| `generic_structs` | specialised struct copies, reference fields, nested wide values, managed-reference generic methods, and class field offsets | alloc=28 dead=28 freed=28 **live=0** | `copies=first,second,wide`, `layout=20,30,99,40` |
| `owners` | interior references stay valid when the callee drops the named owner: a field, an array element reached through a forwarded `ref`, a nested reference, a struct method's `this`, a static `ref`, an `in` read, and a constructor `ref` | alloc=33 dead=33 freed=33 **live=0** | `owners=4,7,5,6,5,2` |
| `destruction_points` | two strong owners cleared in separate statements | alloc=3 dead=3 freed=3 **live=0** | `destruction points PASS` |
| `m2_dispatch_logic` | abstract dispatch, string equality and short-circuit temporaries | alloc=6 dead=6 freed=6 **live=0** | `dispatch and logic PASS` |
| `loop_scratch` and `loop_scratch_no_opt` | 250,000 nested short-circuit and numeric parsing iterations, ordered calls and a throwing right operand | alloc=13 dead=13 freed=13 **live=0** | `loop scratch PASS sum=5125000` |
| `m2_initialisers` | instance and static field initialisers, implicit base construction and constructor delegation | alloc=7 dead=7 freed=7 **live=0** | `initialisers PASS` |
| `m2_properties_narrowing` | get-only assignment, inherited auto-properties, narrow casts and arrays | alloc=5 dead=5 freed=5 **live=0** | `properties and narrowing PASS` |
| `lifetime_reads_and_moves` | stable reads, last-use moves, early return and a by-reference alias | alloc=10 dead=10 freed=10 **live=0** | `lifetime reads and moves PASS` |
| `lifetime_confined` | confined class and array reads, a stored local and publication from a constructor | alloc=6 dead=6 freed=6 **live=0** | `confined lifetimes PASS` |
| `finaliser_order` | a four-level chain finalises derived before base, and a parent before its children, checked against an exact log | alloc=40 dead=40 freed=40 **live=0** | `finaliser order PASS` |
| `finaliser_release_point` | a finaliser runs at the statement that drops the last reference, not at the end of the method | alloc=17 dead=17 freed=17 **live=0** | `finaliser release points PASS` |
| `finaliser_suppress` | `GC.SuppressFinalize` from `Dispose`, a finaliser that still runs for an object that was not disposed, and `GC.Collect` and `GC.WaitForPendingFinalizers` as no-ops | alloc=8 dead=8 freed=8 **live=0** | `suppress finalizer PASS finalised=1` |
| `finaliser_graph` | weak references read as dead inside a finaliser, a child released by a finaliser, array elements in index order, and a generic class | alloc=55 dead=55 freed=55 **live=0** | `finaliser graph PASS` |
| `finaliser_deep` | a list of 100,000 nodes, which overflowed the stack under the recursive release | alloc=100006 dead=100006 freed=100006 **live=0** | `deep graph finalised 100000` |
| `finaliser_cycle` | a strong cycle never reaches zero, so its finalisers never run, and the leak is deliberate | alloc=5 dead=3 freed=3 **live=2** | `cycle finalised 0` |
| `exceptions_basic` | `try`, `catch`, `finally`, a `throw` caught in the same method and one caught across a call, a runtime division by zero, and a catch clause that does not match | alloc=16 dead=16 freed=16 **live=0** | `outer caught inner` |
| `exceptions_unwind` | cleanup on every unwind path: argument temporaries, locals across frames, a throwing constructor, a store that throws, a concatenation that throws, `return` through `finally`, nested `finally`, rethrow, a `finally` that replaces an exception, and a thrown stored exception | alloc=97 dead=97 freed=97 **live=0** | `exceptions unwind PASS` |
| `exceptions_abandoned_return` | finalisation before the handler runs when a throwing `finally` cancels a reference or struct return | alloc=13 dead=13 freed=13 **live=0** | `abandoned returns PASS` |
| `exceptions_runtime` | each runtime check raises a catchable exception: index out of range, invalid cast, null field read and write, null call, null `.Length`, null element, divide and remainder by zero, `long` division, overflow, array type mismatch, a negative value-array and reference-array length, `throw null`, and a base-class catch | alloc=60 dead=60 freed=60 **live=0** | `exceptions runtime PASS` |
| `runtime_checks` | boundary values for the inline null, bounds, division and overflow checks, caught failures while a statement owns new objects, and evaluation order. `runtime_checks_no_opt` runs the same program at `-O0` | alloc=131 dead=131 freed=131 **live=0** | `runtime checks PASS` |
| `arrays_wide_index` | `long`, `uint` and `ulong` array lengths and indices on value, class and string arrays, a compound assignment through a `long` index, a `long` index out of range, and a `ulong` length above `long.MaxValue` that raises `OverflowException` | alloc=39 dead=39 freed=39 **live=0** | `arrays wide index PASS` |
| `variance` | Covariant and contravariant slots, generic defaults, and unmanaged, notnull, enum and nullable reference constraints | alloc=5 dead=5 freed=5 **live=0** | `variance PASS` |
| `nullable_values` | Lifted operations, nullable conversions and coalescing, presence tests, and a nullable struct's owned reference | alloc=4 dead=4 freed=4 **live=0** | `nullable values PASS` |
| `operator_updates` | Operator results for struct and reference updates, single index evaluation and failed covariant stores | alloc=9 dead=9 freed=9 **live=0** | `operator updates PASS` |
| `conditional_values` | Struct and reference results, overloaded short circuiting, switch expressions and exception cleanup | alloc=10 dead=10 freed=10 **live=0** | `conditional values PASS` |
| `patterns` | Single evaluation, numeric and string patterns, bindings, short circuiting, switch case guards, property and positional patterns, array list patterns with a slice, interface membership and dispatch, and decimal and nullable decimal comparisons | alloc=6 dead=6 freed=6 **live=0** | `patterns PASS` |
| `struct_interfaces` | Boxing with owned reference fields, constrained dispatch, checked unboxing and struct printing | alloc=9 dead=9 freed=9 **live=0** | `struct interfaces PASS` |
| `struct_storage` | Inline arrays, interior references, static struct fields, and property assignment copies | alloc=5 dead=5 freed=5 **live=0** | `struct storage PASS` |
| `struct_calls` | Argument snapshots, interface calls, result copies before finally, and ARC cleanup when a later argument throws | alloc=6 dead=6 freed=6 **live=0** | `struct calls PASS` |
| `base_interfaces` | Diamond inheritance, explicit implementations and inherited virtual overrides | alloc=2 dead=2 freed=2 **live=0** | `base interfaces PASS` |
| `enums` | Enum widths, struct copies, arrays, switches, compound updates and unsigned constants | alloc=2 dead=2 freed=2 **live=0** | `enums PASS` |
| `static_constructor` | First-use initialisation, argument order, recursive access, and cached failure with its cause | alloc=11 dead=11 freed=11 **live=0** | `static constructor PASS` |
| `accessors` | Property and indexer bodies, interface and virtual dispatch, a property initialiser and assignment results | alloc=4 dead=4 freed=4 **live=0** | `accessors PASS` |
| `accessor_updates` | `++`, `--` and compound updates through accessor bodies, one getter and setter call per update, string and operator updates, virtual, static and interface properties | alloc=13 dead=13 freed=13 **live=0** | `accessor updates PASS` |
| `extensions` (two files) | Extension methods on a class, `int`, `string` and a struct, chained calls, and a partial class split across files | alloc=15 dead=15 freed=15 **live=0** | `extensions PASS` |
| `nullable_updates` | Lifted compound and increment updates on locals, fields and array elements, user-defined lifted operators and conversions, and absent operands | alloc=3 dead=3 freed=3 **live=0** | `nullable updates PASS` |
| `nullable_struct_boxing` | Boxing a nullable struct to `object` and an interface, `as` and casts back, absent values and unboxing failures | alloc=6 dead=6 freed=6 **live=0** | `nullable struct boxing PASS` |
| `decimals` | `decimal` scale and rounding, remainder, limits and overflow, comparisons, conversions to and from integers, `double` and `float`, updates, class and struct members, arrays and `decimal?` | alloc=292 dead=292 freed=292 **live=0** | `decimals PASS` |
| `object_initialisers` | Member initialisers, nested initialisers and evaluation order | alloc=24 dead=24 freed=24 **live=0** | `object initialisers PASS` |
| `records` | Record classes: positional members, equality, hashing, formatting, `with`, deconstruction and inheritance | alloc=197 dead=197 freed=197 **live=0** | `records PASS` |
| `events` | Event initialisation, subscription, ordered invocation, removal, clearing and static events. A handler factory clears the event before subscription reads the backing field | alloc=9 dead=9 freed=9 **live=0** | `events PASS` |
| `delegates_basic` | Delegate declarations, method groups and `new D(...)`, static and instance targets | alloc=17 dead=17 freed=17 **live=0** | `delegates basic PASS` |
| `delegates_multicast` | Combine and remove (the last occurrence, an absent handler, and removing every handler), equality, the value of the last handler, `?.Invoke`, and a null call that raises `NullReferenceException` | alloc=127 dead=127 freed=127 **live=0** | `delegates multicast PASS` |
| `delegates_targets` | Virtual and interface targets, `ref` and `out` parameters, struct arguments, generic methods taking `Func`, and `Action` | alloc=72 dead=72 freed=72 **live=0** | `delegates targets PASS` |
| `delegates_lifetime` | A delegate that owns its target, a handler that throws, delegate fields and arrays, and finalisation at the delegate's last release | alloc=94 dead=94 freed=94 **live=0** | `after=finalised kept;` |
| `delegates_lambdas` | Lambdas with captures, `this` captured by a lambda returned from a method, a lambda and a method group in one multicast delegate, removal by equality, two separate lambdas that are unequal, and a null call | alloc=70 dead=70 freed=70 **live=0** | `delegates lambdas PASS` |
| `arguments` | Named evaluation order for methods and constructors, defaults, parameter arrays and cleanup when an array element throws | alloc=9 dead=9 freed=9 **live=0** | `arguments PASS` |
| `operators_members` | Direct operator overloads, conversion symbols, expression bodies, constants, readonly fields and nested names | alloc=4 dead=4 freed=4 **live=0** | `operators and members PASS` |
| `array_foreach` | Single evaluation, numeric conversion and reference iteration with early exits | alloc=5 dead=5 freed=5 **live=0** | `array foreach PASS` |
| `enumerable_foreach` | Interface dispatch and enumerator disposal on completion, break and exception | alloc=11 dead=11 freed=11 **live=0** | `enumerable foreach PASS` |
| `iterators` | Iterator methods and getters, repeated enumeration, `finally` on dispose, `using`, `foreach` and lambdas inside iterators, generics | alloc=120 dead=120 freed=120 **live=0** | `iterators done` |
| `iterators_regions` | Struct, array and string locals across a `yield`, nested `try` regions, an exception caught inside an iterator, recursion | alloc=99 dead=99 freed=99 **live=0** | `regions done` |
| `linq_basic` | Filters, projections, set operators, quantifiers, element access, aggregates and conversions | alloc=987 dead=987 freed=987 **live=0** | `linq basic PASS` |
| `linq_ordering` | `OrderBy` and `ThenBy` over primitives, strings, `IComparable` classes and `IComparer` keys, and a stable sort | alloc=899 dead=899 freed=899 **live=0** | `linq ordering PASS` |
| `linq_grouping_joins` | `GroupBy`, `ToLookup`, `Join`, `GroupJoin` and `ToDictionary` | alloc=683 dead=683 freed=683 **live=0** | `linq grouping joins PASS` |
| `linq_query` | Query syntax, transparent identifiers, captured variables and anonymous types | alloc=1327 dead=1327 freed=1327 **live=0** | `linq query PASS` |
| `linq_lifetime` | Early exit disposes the source, finalisers run at the last release, and execution is deferred | alloc=212 dead=212 freed=212 **live=0** | `linq lifetime PASS` |
| `linq_errors` | Empty and null sequences, bad ranges and overflow raise the .NET exceptions | alloc=350 dead=350 freed=350 **live=0** | `linq errors PASS` |
| `collection_fastpaths` | Single-probe colliding inserts, collection count and indexing, independent materialisation, custom comparers, deferred and one-shot enumeration, disposal and errors | alloc=113 dead=113 freed=113 **live=0** | `collection fastpaths PASS` |
| `checked_arithmetic` | Checked integral overflow and conversions, catchable exceptions, and nested unchecked arithmetic | alloc=13 dead=13 freed=13 **live=0** | `checked PASS` |
| `bitwise` | Eager Boolean operators, masked shifts, signed and unsigned shifts, and compound updates | alloc=1 dead=1 freed=1 **live=0** | `bitwise PASS` |
| `numeric_compound` | One evaluation of an update target, numeric promotion, and auto-property updates including string concatenation | alloc=10 dead=10 freed=10 **live=0** | `compound PASS` |
| `increment` | Prefix and postfix results, single array-index evaluation, narrowing, and floating point | alloc=2 dead=2 freed=2 **live=0** | `increment PASS` |
| `switch_statement` | String and numeric labels, default dispatch, and continue through a switch inside a loop | alloc=4 dead=4 freed=4 **live=0** | `switch PASS` |
| `loop_branches` | Nested loop targets, for updates, and cleanups on break and continue | alloc=3 dead=3 freed=3 **live=0** | `loop branches PASS` |
| `do_while` | Body runs before the condition and repeats until it becomes false | alloc=1 dead=1 freed=1 **live=0** | `do while PASS` |
| `exceptions_using` | `Dispose()` while an exception unwinds, a `Dispose()` that throws after the body and during an unwind, `return` from `using`, and `using` inside `try` with `finally` | alloc=74 dead=74 freed=74 **live=0** | `exceptions using PASS` |
| `exceptions_finaliser` | a finaliser that throws is reported and ignored, the object's children are still finalised, an exception already unwinding survives it, and a finaliser that catches its own exception | alloc=32 dead=32 freed=32 **live=0** | `exceptions finaliser PASS` |
| `collections` | `List<T>`, `Dictionary<TKey, TValue>` (including `KeyNotFoundException`), `HashSet<T>`, `Queue<T>` and `Stack<T>`, with int, string, `long`, class, `record` and struct keys. A `WeakReference<T>` shows that each removal, replacement, dequeue, pop and clear releases its element at that statement | alloc=270 dead=270 freed=270 **live=0** | `collections PASS` |
| `collection_enumeration` | Generic enumeration of all five core collections, reference-valued dictionary pairs, skipped entries, queue wraparound, early exit and mutation detection | alloc=38 dead=38 freed=38 **live=0** | `collection enumeration PASS` |
| `async_tasks` | Cooperative task ordering, reference results, completed tasks and a `Task<int>` entry point | alloc=20 dead=20 freed=20 **live=0** | `async tasks PASS`, exit 17 |
| `async_control` | Evaluation order, short-circuiting, loop conditions and updates, expression-bodied async methods, and an awaited `finally` on return | alloc=125 dead=125 freed=125 **live=0** | `async control PASS` |
| `async_dispatch` | Virtual generic async override, direct base call, and a `Task` entry point without `async` | alloc=25 dead=25 freed=25 **live=0** | `async dispatch PASS` |
| `async_exceptions` | Faults before and after suspension, rethrow after an awaited catch, an awaited `finally`, and release of an unfinished expression's temporary before `catch` | alloc=56 dead=56 freed=56 **live=0** | `async exceptions PASS` |
| `async_using` | Nested asynchronous resources, suspension during disposal, early returns, loop exits and disposal failure during unwinding | alloc=76 dead=76 freed=76 **live=0** | `async using PASS` |
| `async_files` | Independent file operations, slices, EOF, timer progress, busy-stream rejection and queued cancellation | alloc=99 dead=99 freed=99 **live=0** (timing-dependent) | `async files PASS` |
| `async_files_workers` | File I/O progresses with all CPU workers occupied; writes snapshot their source bytes | alloc=48 dead=48 freed=48 **live=0** (timing-dependent) | `async files workers PASS` |
| `async_shutdown` | Dropping waiting and ready continuations at process exit releases their saved locals | alloc=13 dead=13 freed=13 **live=0** | `async shutdown PASS` |
| `memory_owner` | Slices and copies own the backing array, invalid slice throws and clearing the last copy releases the array | alloc=6 dead=6 freed=6 **live=0** | `memory ownership PASS` |
| `ref_array_scope` | Array owner pin for primitive and struct elements; cleanup on scope exit, return, exception and failed bounds check | alloc=14 dead=14 freed=14 **live=0** | `array ref local PASS` |
| `array_span_scope` | Returning a view from `Memory<T>.Span`, sharing array writes, slicing, and dropping owners at block exit | alloc=4 dead=4 freed=4 **live=0** | `array span scope PASS` |
| `managed_references` | Ref returns, generic ref conditionals, ref fields, alias reassignment, span indexers, and stack allocation | alloc=3 dead=3 freed=3 **live=0** | `managed references PASS` |
| `span_covariance` | Mutable views and aliases reject covariant arrays and readonly views can read them | alloc=10 dead=10 freed=10 **live=0** | `array covariance PASS` |
| `reflection` | Runtime type identity, base types, emitted field and method metadata, generic specialisation, covariance, boxing and null handling | alloc=88 dead=88 freed=88 **live=0** | `reflection PASS` |
| `dynamic` | Dynamic calls across unrelated classes, virtual dispatch through a base member, fields and properties, overloads and widening, dynamic arguments, class and struct conversions, type tests, accessibility, `RuntimeBinderException`, closures and `?.` | alloc=87 dead=87 freed=87 **live=0** | `dynamic PASS` |
| `unsafe_pointers` | Stack addresses, fixed fields and elements, finalisation during exception unwinding, bounded pointer offsets and array ownership after reassignment | alloc=8 dead=8 freed=8 **live=0** | `unsafe pointers PASS` |
| `unsafe_pointer_bounds` | A fixed address of an inline field checks its enclosing array index with `--no-bounds` | alloc=4 dead=4 freed=4 **live=0** | `pointer bounds PASS` |

The two new generic samples were also built and run with the normal .NET 8
compiler, producing the same stdout. The generic identity example in the
language reference was compiled and run with ArcSharp: output `42`, with
`alloc=0 dead=0 freed=0 live=0`. Emitted IR was inspected for distinct closed
type descriptors, destructors, method specialisations, and inline struct sizes.
The generic linked-node type produces the expected conservative `ARC3100`
warning; its sample creates no cycle and exits with `live=0`.

With `ARC_LEAKS=1`, the harness checks the survivor report for `leaks`,
`leaks_deep`, `cycle_strong`, `cycle_struct`, and `cycle_weak`. The two
strong-cycle programs name an unreachable cycle (`Parent -> Child -> Parent`,
and `Owner -> Owner -> Owner` through the struct field). Both `cycle_strong`
survivors must show `Link` called from `Main` in their allocation stacks.
`cycle_weak` prints no survivor or allocation stack lines. On Windows, each
leak-check build must produce a PDB. `leaks_deep` checks that the root marking and the cycle search
walk long object chains with an explicit work list. Before that change, the
recursive walk overflowed the native stack at a chain of about 5,000 objects. The accounting totals above are unchanged when the report is
off.

## M2 retain and release baseline

`ARC_STATS=1` prints `[arc-stats] retain=R release=S` after the accounting
line. A retain is a strong-count increment after allocation, and a release is
a strong-count decrement. The harness does not assert these counts. They are
the baseline the lifetime pass has to come in under. See
[Retain and release statistics](features/arc-statistics.md).

The counts below were taken on 21 November 2026 with `ARC_CHECK=1` and
`ARC_STATS=1`, on the same Windows x64 path as the table above. For every
sample except `leaks`, `release = retain + dead`. In `leaks` the shared
`Cell[]` is stored in both cells, so that array still has a strong count of 2
and the release count is one below `retain + dead`. The other five survivors
in that run have a strong count of 1.

| Sample | Retains | Releases |
|---|---:|---:|
| `inherit` | 17 | 22 |
| `interface` | 11 | 19 |
| `refarray` | 26 | 33 |
| `statics` | 0 | 3 |
| `fib` | 0 | 22 |
| `floats` | 0 | 7 |
| `weak_null` | 7 | 11 |
| `cycle_weak` | 7 | 11 |
| `cycle_weakref` | 7 | 11 |
| `weakref_get` | 7 | 11 |
| `cycle_strong` | 7 | 8 |
| `cycle_struct` | 6 | 7 |
| `multifile` | 1 | 5 |
| `numerics` | 0 | 0 |
| `byref` | 0 | 0 |
| `properties` | 11 | 13 |
| `isas` | 7 | 12 |
| `covariance` | 3 | 6 |
| `longconcat` | 0 | 7 |
| `using_stmt` | 22 | 47 |
| `structs` | 18 | 84 |
| `boolprint` | 0 | 9 |
| `unicode` | 0 | 9 |
| `overloads` | 4 | 23 |
| `charprint` | 0 | 5 |
| `staticprop` | 0 | 3 |
| `leaks` | 21 | 21 |
| `generics` | 141 | 213 |
| `generic_structs` | 16 | 44 |
| `owners` | 29 | 62 |
| `destruction_points` | 10 | 13 |
| `m2_dispatch_logic` | 7 | 13 |
| `m2_initialisers` | 21 | 28 |
| `m2_properties_narrowing` | 12 | 17 |

## M3 retain and release counts

The 34 existing samples retained their exact M2 accounting and output
checks. Retains across those samples fell from 418 to 369
and releases fell from 799 to 750. Samples with changed ARC traffic
are listed below. The reads-and-moves regression recorded 18 retains and 28
releases. The confined-allocation regression recorded 8 retains and 14
releases. Its generated `ReadConfined` method contains only the two
function-exit releases for its owners, and `Escape` retains and releases
its read temporaries through ordinary ARC. The M2 destruction-point sample
still observed destruction at the same statements.

| Sample | M2 retains | Current retains | M2 releases | Current releases |
|---|---:|---:|---:|---:|
| `inherit` | 17 | 12 | 22 | 17 |
| `interface` | 11 | 9 | 19 | 17 |
| `refarray` | 26 | 18 | 33 | 25 |
| `weak_null` | 7 | 6 | 11 | 10 |
| `weakref_get` | 7 | 6 | 11 | 10 |
| `multifile` | 1 | 0 | 5 | 4 |
| `properties` | 11 | 7 | 13 | 9 |
| `isas` | 7 | 6 | 12 | 11 |
| `overloads` | 4 | 1 | 23 | 20 |
| `generics` | 141 | 123 | 213 | 195 |
| `m2_dispatch_logic` | 7 | 4 | 13 | 10 |
| `m2_properties_narrowing` | 12 | 10 | 17 | 15 |

## M4 retain and release counts

These counts were taken on 23 November 2026 with `ARC_CHECK=1` and
`ARC_STATS=1`, for the samples added by the finalisers milestone. The existing
samples kept the accounting in the results table above. The harness does not
assert these counts.

| Sample | Retains | Releases |
|---|---:|---:|
| `finaliser_order` | 36 | 76 |
| `finaliser_release_point` | 13 | 30 |
| `finaliser_suppress` | 13 | 21 |
| `finaliser_graph` | 62 | 117 |
| `finaliser_deep` | 499,998 | 600,004 |
| `finaliser_cycle` | 6 | 9 |

## M5 retain and release counts

These counts were taken on 23 November 2026 with `ARC_CHECK=1` and
`ARC_STATS=1`, for the samples added by the exceptions milestone. For each
sample, `release = retain + dead`. The harness does not assert these counts.

| Sample | Retains | Releases |
|---|---:|---:|
| `exceptions_basic` | 30 | 46 |
| `exceptions_unwind` | 169 | 266 |
| `exceptions_runtime` | 22 | 75 |
| `exceptions_using` | 123 | 197 |
| `exceptions_finaliser` | 38 | 70 |

## Diagnostics

Diagnostics print with a stable code and a severity, for example
`(0,0): error ARC2050: no supported static 'Main' entry point found`. Compilation fails
when the error count is non-zero. Warnings, including definite-assignment
`ARC2100` and cycle `ARC3100`, do not fail the build unless `-Werror` is
passed, so the samples above still pass.

The harness checks the expected diagnostic code for each program in
`samples/negative/`. The reflection cases reject open generic definitions
(`ARC3001`) and name-based type lookup (`CS1501`). Twenty-one `dynamic_*`
cases cover [limited `dynamic`](features/dynamic.md): fifteen report `ARC3001`
for a rejected use, and six report `ARC2017` because no program class can
satisfy the access. Three cases check Roslyn's ref-safety rules:
`ref_return_local` reports `CS8168` for returning a reference to a local,
`ref_struct_heap_field` reports `CS8345` for a ref struct field on a class,
and `ref_struct_scoped_return` reports `CS8352` for returning a scoped
ref struct parameter. `ref_escape` rejects a returned stack-backed span,
while `ref_struct_ref_field` reports `CS8374` when a ref field would
outlive the local it references. Five cases cover LINQ: `linq_cast` reports
`ARC3001`, `linq_thenby_unordered` reports `CS1061`, `linq_order_key` reports that the key
type must declare `CompareTo`, `linq_float_distinct` rejects a `double` element,
and `anonymous_generic` reports `ARC3001`. The expected codes include `ARC3001` for unsupported constructs, including collection element types with no equality or hash (`collection_float_element`, `collection_object_key`, and two struct elements that lack a method, `collection_struct_no_equals` and `collection_struct_no_hash`), shift operators, exception filters, throw expressions and
`GC.ReRegisterForFinalize`, `CS0029` for throwing a value that is not an
exception, `CS1009`
for an invalid Unicode escape, `ARC2011` for an invalid `using` resource,
`ARC2012` for `new` on an abstract class, `ARC2013` for expanding
specialisations, `ARC2015` for a write through an `in` parameter, and
`ARC2016` for four forms of a finaliser that stores `this`. Missing generic definitions, wrong arity, and
unsatisfied constraints report Roslyn `CS` codes. The harness also
checks that `-o` with no value, an unknown target and a missing Clang executable
are reported as errors and exit with code 2. It checks
`ARC3100` in both directions: `cycle_strong`, `cycle_struct` and
`finaliser_cycle` warn, and `event_cycle` warns when a handler captures its publisher. The `events`, `cycle_weak` and `cycle_weakref` samples stay clean.

A finaliser that hides a resurrection behind a method call cannot be seen by
the compiler. `finaliser_resurrect_call` compiles, and the harness checks that
running it exits with code 70, prints `ResurrectionException` on stderr, and
never reaches the line that follows the release. The harness also checks the
info diagnostic `ARC3200`: `finaliser_suppress` calls `GC.Collect` and reports
it, and `finaliser_order` makes no `GC.Collect` call and stays clean.

An exception that nothing catches ends the program. `negative/exception_unhandled`
compiles, and the harness checks that running it exits with code 70, prints
`Unhandled exception. System.InvalidOperationException: nobody catches this`
on stderr, never reaches the line that follows the call, and prints the
complete line `[arc] alloc=4 dead=4 freed=4 live=0`.

`negative/async_unhandled` verifies that a faulted async entry point reports
its exception, discards detached work and exits with code 70. Its accounting is
`alloc=11 dead=11 freed=11 live=0`. `negative/async_struct` checks `ARC3001`
for async methods in structs.

The `pointer_*` cases require `ARC3001` for pointer escapes, casts, offsets
from field addresses, pointer stack allocation, unassigned stack targets,
string pinning, passing a dereference by reference, copying and capturing
pointers, pointer fields and function pointers.

## Analyser unit tests

`analyzers/ArcSharp.Analyzers.Tests` is an xUnit project that compiles snippets
in memory with Microsoft.CodeAnalysis and runs the analyser. The tests cover
accepted and rejected pointer forms, unsupported constructs that report `ARC3001`, and supported
programs that must stay clean (including query expressions and anonymous
types), cycle checks for `ARC3100` (mutual and self references, arrays,
statics, struct bridges, and weak references that break the cycle), and checks
for `ARC3200` (two calls that must report it, and a program whose `GC` calls the
runtime honours that must not). `tools/verify.ps1`
runs `dotnet test` and counts the whole run as one check.

## The headline result: ARC + cycle breaking

`cycle_strong` and `cycle_weak` are the same parent and child graph. The
back-reference is the only difference:

```
cycle_strong:  public Parent owner;                         ->  alloc=3 dead=1 live=2   (LEAK)
cycle_weak:    public WeakReference<Parent> owner;         ->  alloc=4 dead=4 live=0   (reclaimed)
```

This is exactly the fundamental ARC trade-off made concrete: pure reference
counting cannot reclaim a strong cycle (two objects leak), and
`WeakReference<T>` breaks the cycle so deterministic reclamation succeeds.
The extra allocation is the `WeakReference<T>` object. `cycle_weakref` is the
same shape (alloc=4 dead=4 live=0).
`cycle_struct` shows that a cycle through an inline struct field leaks in the
same way, and that `ARC3100` sees the class reference inside the struct. The
leaks in `cycle_strong` and `cycle_struct` are **expected and asserted** by the
harness — they document the limitation rather than hiding it.

## Roslyn compatibility (idiomatic C#)

Because cycle-breaking uses the standard `System.WeakReference<T>` type rather
than a custom keyword, ArcSharp source is also valid C# that the normal toolchain
accepts. This was checked on 10 November 2026 with the .NET 8.0.427 SDK: each
sample was copied into a new `net8.0` console project as `Program.cs` and run
with `dotnet run`.

| Sample | Roslyn build | Output under .NET | Output under ArcSharp |
|---|---|---|---|
| `cycle_weakref` | Succeeded | `done (WeakReference cycle)` | `done (WeakReference cycle)`, `live=0` |
| `weakref_get` | Succeeded | `target v=99` | `TryGetTarget after death: false (PASS under ARC)` |
| `interface` | Succeeded | `rect=12`, `circle=75` | `rect=12`, `circle=75` |

`weakref_get` shows the intended behavioural difference. It calls
`TryGetTarget` right after the target's last strong reference is dropped.
ArcSharp returns `false` immediately, because destruction is deterministic.
Under .NET the target is still in memory because no collection has run, so the
call returns `true`. That divergence is the point of the project.
`cycle_weak` and `weak_null` use `WeakReference<T>` as well.

## M12 closeout (9 December 2026)

The Windows x64 closeout run of `tools\verify.ps1 -OptLevel 2` reported
**267 passed, 0 failed** with .NET SDK 11.0.101 and Clang 22.1.8.

The complete LLVMSharp backend reported **262 passed, 0 failed** on each
of Windows x64, Linux x64, Linux ARM64 and macOS ARM64 in the default
`-O2` harness on [PR #58](https://github.com/bolorundurowb/ArcSharp/actions/runs/47710555222).

On Windows x64, LLDB loaded the PDB from an `-O0 --verify` build of
`samples/inherit.cs`, hit the source breakpoint at line 29 in `Program.Main`,
and stepped over to line 30. The sample printed `25` and `sum=42`, reported
`alloc=5 dead=5 freed=5 live=0`, and exited with status 0.

## Native target checks

Each matrix job compiles and runs the full suite on its own architecture. See
[Native platform targets](features/native-targets.md) for the target triples
and runner labels.

The default verification harness, which uses LLVM optimisation level 2,
reported **262 passed, 0 failed** on each platform in
the Windows x64, Linux x64, Linux ARM64 and macOS ARM64 matrix on
[PR #57](https://github.com/bolorundurowb/ArcSharp/actions/runs/47576012092).
The macOS ARM64 job used Homebrew LLVM 22 on a macOS 26 runner.

The optimised Windows x64 harness reported **262 passed, 0 failed** with
the LLVMSharp entry wrapper. LLDB hit a source breakpoint at line 29
in `samples/inherit.cs` and stepped to line 30 in `Program.Main` on Windows x64.
The sample was built at `-O0` with its matching PDB. The emit-only command
printed the module with the builder-generated `main` and produced only a
`.ll` file.

The optimised Windows x64 harness again reported **262 passed, 0 failed**
after moving debug metadata and the entry wrapper's runtime tables to
LLVMSharp, the Windows x64 inheritance sample still stepped from line 29 to
line 30 in LLDB. The printed module contained the C# line tables with no
temporary source-position markers. For a Linux x64 target, Clang compiled the
printed module into an ELF object and LLDB resolved `Program.Main` to
`samples/inherit.cs` using the DWARF line table.

With the complete LLVMSharp emitter, the optimised Windows x64 harness
reported **262 passed, 0 failed**. The Windows x64 `inherit` build wrote the
object, executable and PDB. LLDB stopped at line 29 and stepped to line 30.
`--emit-llvm` wrote a single `.ll` file with the generated entry function
and source locations. Cross-emission from Windows produced Linux x64 and
ARM64 ELF objects and a macOS ARM64 Mach-O object. LLDB resolved
`Program.Main` to line 27 of `samples/inherit.cs` in all three objects.

After the CLI cleanup removed the external object writer and the missing-`llc`
check, the Linux ARM64 harness reported **257 passed, 0 failed** in a .NET
11.0.100 container with Clang 21.1.8. The default harness used `-O2` with two
`-O0` samples. A separate `fib` run picked up Clang from `PATH` and matched
the expected output and ARC counts.

## Range-sort verification

The Windows x64 `-O2 --verify` harness passed 401 checks after arrays and
lists switched to a common in-place range sort. The current collection
sample accounting is shown below; earlier milestone records retain their
original results.

| Sample | alloc | dead | freed | live | Output |
|---|---:|---:|---:|---:|---|
| `m19_collections` | 95 | 95 | 95 | 0 | `m19 collections PASS` |
| `range_sort` | 46 | 46 | 46 | 0 | `range sort PASS` |

See [range-sort measurements](features/collection-contracts.md#range-sort-measurements).

## Binary size verification

The Windows x64 harness passed 406 checks at `-O2` and 406 at `-O0` after the
linker began to drop unused runtime code. Two new checks look for network code
in an executable:

| Check | Program | Network code |
|---|---|---|
| `link/without-network` | `samples/inherit.cs` | None |
| `link/with-tls` | `samples/m20_tls.cs` | Present |

See [Smaller native binaries](features/link-size.md) for sizes and link times.

## StringBuilder growth verification

The growing buffer reduces allocations in text readers, encoding, regular
expression replacement, primitive formatting and JSON consumers. The Windows
x64 `-O2 --verify` harness passed all 385 checks and measured the following
changed accounting lines.
The original output and exit status matched in every case. The historical
milestone records above retain the measurements of their original runs.

| Sample | alloc | dead | freed | live | Output |
|---|---:|---:|---:|---:|---|
| `files_and_text` | 341 | 341 | 341 | 0 | `lines=12 sum=66 replaced=3 strict=True parse=True cmp=True ex=True` |
| `time_and_json` | 386 | 386 | 386 | 0 | `time_and_json PASS sum=1249975000` |
| `string_library` | 104 | 104 | 104 | 0 | `string library PASS` |
| `string_builder_growth` | 35 | 35 | 35 | 0 | `StringBuilder growth PASS` |
| `m19_numerics` | 37 | 36 | 36 | 1 | `m19 numerics PASS` |
| `m19_strings` | 503 | 500 | 500 | 3 | `m19 strings PASS` |
| `m19_json` | 603 | 603 | 603 | 0 | `m19 json PASS` |

The pre-existing static roots in the numerics and strings samples have the
same live counts. The benchmark results are in [Strings and formatting](features/strings.md#stringbuilder-growth-measurements).
