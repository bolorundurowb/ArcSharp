# Runtime optimisation follow-up investigations

This report closes the feasibility work in [#160](https://github.com/bolorundurowb/ArcSharp/issues/160),
[#161](https://github.com/bolorundurowb/ArcSharp/issues/161),
[#162](https://github.com/bolorundurowb/ArcSharp/issues/162),
[#163](https://github.com/bolorundurowb/ArcSharp/issues/163) and
[#164](https://github.com/bolorundurowb/ArcSharp/issues/164).
The [initial runtime cost investigation](https://github.com/bolorundurowb/ArcSharp/blob/2fabc4e/docs/features/runtime-costs.md)
identified promising synthetic results. These follow-ups use wider
workloads, isolated probes and temporary runtime/compiler variants.

## Reproduction and limitations

The measurements were made on Windows x64 with 20 logical processors,
.NET SDK 11.0.101, Clang 22.1.8 and the default O2 optimisation level.
Each elapsed time, CPU time and peak working set is a median of five
fresh processes. CPU time on this host has a coarse clock granularity.
The first successful verification process supplies the ARC allocation
count and, for the temporary cache, its native block-hit count.
Timings include process start and teardown. The experiments use buffered
file I/O and the operating system page cache. The network operation uses a numeric
loopback DNS address, which avoids a remote network dependency.

Build the compiler and select the workload:

```powershell
dotnet build -c Release
powershell -ExecutionPolicy Bypass -File tools/measure-runtime-costs.ps1 -Followup -Focus staging
powershell -ExecutionPolicy Bypass -File tools/measure-runtime-costs.ps1 -Followup -Focus staging -Experiment staging-stack16
powershell -ExecutionPolicy Bypass -File tools/measure-runtime-costs.ps1 -Followup -Focus staging -Experiment staging-stack
powershell -ExecutionPolicy Bypass -File tools/measure-runtime-costs.ps1 -Followup -Focus slots
powershell -ExecutionPolicy Bypass -File tools/measure-runtime-costs.ps1 -Followup -Focus tasks
powershell -ExecutionPolicy Bypass -File tools/measure-runtime-costs.ps1 -Followup -Focus tasks -Experiment task-empty-poll
powershell -ExecutionPolicy Bypass -File tools/measure-runtime-costs.ps1 -Followup -Focus allocations
powershell -ExecutionPolicy Bypass -File tools/measure-runtime-costs.ps1 -Followup -Focus allocations -Experiment object-cache
```

Use `-Followup -StressOnly -Experiment <name>` to run contract and
scheduler stress checks independently of the timings. The temporary
runtime copies and separate candidate compiler are created under the OS
temporary directory. The current runtime and compiler remain the
production baseline.

Windows x64 was the only available native execution host. Linux x64,
Linux ARM64 and macOS ARM64 performance and stack-limit measurements
remain prerequisites for a future production implementation. The wider
results below support closing these feasibility investigations without
changing the runtime invariants.

## Binary file I/O staging (#160)

The follow-up transfers about 8 MiB each way per process at each block
size. It writes with a non-zero offset, clears two sentinel bytes before
reading, requests one extra byte to exercise a partial read and confirms
EOF and preservation of the surrounding bytes. The candidates change
only the native synchronous buffer threshold and stack array capacity.
The transfer loops and the eight-byte element ABI are identical.

| Transfer bytes | Release 4 KiB ms | Release 16 KiB ms | Release 64 KiB ms | Verify 4 KiB ms | Verify 16 KiB ms | Verify 64 KiB ms |
|---:|---:|---:|---:|---:|---:|---:|
| 1,024 | 66.25 | 72.83 | 59.43 | 62.77 | 65.46 | 61.40 |
| 4,096 | 35.78 | 35.64 | 32.40 | 32.35 | 35.35 | 31.74 |
| 4,097 | 32.97 | 32.72 | 32.32 | 33.00 | 35.82 | 32.06 |
| 16,384 | 24.97 | 27.12 | 24.92 | 24.99 | 26.36 | 24.72 |
| 16,385 | 25.62 | 25.83 | 25.82 | 24.85 | 29.12 | 25.12 |
| 65,536 | 32.04 | 24.31 | 26.67 | 25.28 | 25.98 | 23.44 |
| 65,537 | 30.96 | 30.26 | 29.34 | 23.26 | 29.26 | 24.65 |
| 262,144 | 24.44 | 23.41 | 23.57 | 23.73 | 25.25 | 22.86 |

| Transfer bytes | Release 4/16/64 KiB throughput (MB/s) | Release peak working set 4/16/64 KiB (MiB) | Verify peak working set 4/16/64 KiB (MiB) | Heap staging requests 4/16/64 KiB |
|---:|---|---|---|---|
| 1,024 | 253 / 230 / 282 | 5.70 / 5.70 / 5.75 | 5.75 / 5.75 / 5.80 | 0 / 0 / 0 |
| 4,096 | 469 / 471 / 518 | 5.78 / 5.73 / 5.77 | 5.80 / 5.77 / 5.82 | 2,048 / 0 / 0 |
| 4,097 | 509 / 513 / 519 | 5.78 / 5.72 / 5.77 | 5.83 / 5.77 / 5.82 | 4,096 / 0 / 0 |
| 16,384 | 672 / 619 / 673 | 5.80 / 5.69 / 5.74 | 5.86 / 5.88 / 5.91 | 1,024 / 512 / 0 |
| 16,385 | 655 / 650 / 650 | 5.69 / 5.69 / 5.74 | 5.88 / 5.88 / 5.92 | 1,024 / 1,024 / 0 |
| 65,536 | 524 / 690 / 629 | 5.87 / 5.90 / 5.93 | 6.29 / 6.30 / 6.34 | 256 / 256 / 128 |
| 65,537 | 542 / 554 / 572 | 5.86 / 5.87 / 5.92 | 6.30 / 6.30 / 6.35 | 256 / 256 / 256 |
| 262,144 | 686 / 717 / 712 | 7.57 / 7.58 / 7.62 | 7.61 / 7.61 / 7.66 | 64 / 64 / 64 |

The heap request count is derived from a write of the transfer size and
a read requesting one extra byte per round. Each request exceeding the
threshold allocates its requested byte count. The additional EOF probe
requests one byte and uses stack staging. All verification runs reported 79 balanced ARC
allocations. Clang's O2 `-fstack-usage` output reported the following
static native frame sizes in bytes.

| Threshold | Read | Write |
|---:|---:|---:|
| 4 KiB | 4,168 | 4,184 |
| 16 KiB | 16,456 | 16,472 |
| 64 KiB | 65,608 | 65,624 |

The 16 KiB candidate produced the fastest 64 KiB release result even
though it still allocated a 64 KiB staging buffer on every transfer.
Eliminating heap allocations at 4,097 or 16,385 bytes gave little
improvement. This variation indicates that larger stack buffers are
insufficiently justified by the broader measurements. The 64 KiB
candidate adds about 60 KiB of stack per call, also for small transfers.

**Decision.** Retain the 4 KiB threshold. If representative workloads
establish a staging bottleneck, evaluate bounded per-operation storage
and actual stack budgets across native targets. An asynchronous staging
buffer must stay exclusively owned until native completion, including
cancellation and shutdown. The synchronous experiment preserves the
existing native read and write semantics, including short reads and
write retries, and the full harness exercises cancellation and errors.
Short writes were not forced by the temporary-file benchmark.

## Shared slot stripe padding (#161)

The native stripe probe in `bench/slot_stripes.c` reproduces the current
hash and acquire/release spin lock, placing data in separate array
regions for each worker so independent slot data does not itself share
a cache line. It explicitly selects addresses matching adjacent stripes,
widely separated stripes, a single stripe with different slots, or one
identical slot. Every process checks the total increment count. The
probe isolates lock effects from ARC allocation and publication.

| Workload | Compact 1 worker ms | Padded 1 worker ms | Compact 4 workers ms | Padded 4 workers ms | Compact/padded 4-worker CPU ms |
|---|---:|---:|---:|---:|---|
| Adjacent stripes | 8.20 | 8.44 | 39.05 | 8.57 | 125.00 / 0.00 |
| Widely separated stripes | 8.35 | 8.22 | 8.20 | 8.89 | 0.00 / 0.00 |
| Same stripe, different slots | 7.84 | 8.87 | 83.83 | 97.92 | 312.50 / 328.13 |
| Same slot | 8.08 | 11.23 | 254.97 | 355.97 | 906.25 / 1,359.38 |

Peak working set ranged from 3.88 to 3.90 MiB in these native probe
processes. The zero CPU readings reflect the process CPU clock
resolution at these short durations. Padding increased the lock table
from 256 bytes to 16 KiB. It eliminated the adjacent-stripe false sharing
in this synthetic probe and worsened the true-contention cases. The
probe models only locks. The initial managed benchmark measured a 30%
separate-slot improvement with little change in shared-slot time.

**Decision.** Retain compact stripes. Use the isolated probe to
identify false sharing in a representative application before revisiting
padding. A future change must preserve the same hash/acquisition and
release ordering, permanent shared mode, safe weak promotion and
destruction. A layout change needs paired managed measurements on more
than one platform.

## Completed-task polling (#162)

The temporary candidate compiler adds an early return to
`PollExternalUnlocked` when all five sources of pollable external work
(the file and network lists, completed-external queue, external timer
list and cancellation timer list) are null. It keeps the scheduler
lock and the existing completion, result and exception publication
protocol. If any source is present it runs the existing function body.
All accesses to these scheduler collections occur under the lock, so a
different thread cannot register an operation between the check and
unlock. This guard therefore preserves unrelated external progress
without requiring a new atomic flag or changes to publication order.

| Workload | Release baseline ms | Release guard ms | Verify baseline ms | Verify guard ms | Release CPU baseline/guard ms | Verify CPU baseline/guard ms |
|---|---:|---:|---:|---:|---|---|
| One million completed polls | 93.66 | 87.47 | 121.84 | 104.71 | 93.75 / 78.13 | 125.00 / 109.38 |
| 2,000 pending worker tasks | 1,338.71 | 1,409.07 | 918.18 | 659.94 | 2,656.25 / 2,781.25 | 1,796.88 / 1,312.50 |
| 100 mixed file, timer and DNS operations | 1,571.59 | 1,574.98 | 1,572.90 | 1,575.94 | 46.88 / 15.63 | 15.63 / 15.63 |

Release peak working sets were 5.07/5.07, 5.16/5.16 and 5.85/5.86 MiB
respectively (baseline/guard). Verification peak working sets were
5.11/5.11, 5.19/5.19 and 5.89/5.89 MiB. The respective verification
allocation counts were 18, 8,018 and 1,591 in both configurations,
with balanced accounting. The guard reduced completed polling latency
by 6.6% in release but slowed the pending-worker release case by 5.3%.
The earlier comparison measured 97.49 to 86.28 ms for completed polls
and 1,214.75 to 1,561.65 ms for pending workers, reinforcing the narrow
benefit and variable cost. Mixed external progress was dominated by
the OS and timer scheduling.

**Decision.** Keep the existing scheduler polling path. The safe
locked guard has a narrow benefit and the pending-task results are
inconsistent across modes. A lock-free path would additionally need
atomic acquire/release publication of completion, results and
exceptions and an external work indicator whose registration and
removal protocol cannot miss progress. Preserve the current behaviour
when polling an unrelated completed task, including file and
cancellation progress.

## Object block reuse (#163) and literal reuse (#164)

The allocation follow-up retains a ring of 4,096 live objects or
strings in the single-thread cases and rings of 1,024 elements per
worker in the four-worker cases. The mixed-size workload uses 32- and
40-byte objects. The explicit controls reuse objects that the application
privately owns and use four string literals allocated outside the
repeated loop. The distinct case creates the text from an increasing
integer and retains it in a ring.

| Workload | Release ms | Release peak MiB | Release units/s | Verify ms | Verify peak MiB | ARC allocations |
|---|---:|---:|---:|---:|---:|---:|
| Mixed-size allocation | 52.78 | 5.05 | 11,367,727 | 106.45 | 5.14 | 600,010 |
| Explicit mixed-size reuse | 25.42 | 5.04 | 23,601,141 | 54.54 | 5.14 | 8,203 |
| Four repeated literals | 36.44 | 5.10 | 13,721,863 | 69.64 | 5.13 | 500,011 |
| Explicit literal reuse | 22.68 | 5.06 | 22,042,162 | 45.71 | 5.09 | 16 |
| Distinct constructed strings | 22.19 | 5.10 | 4,505,600 | 33.33 | 5.14 | 300,013 |
| Mixed allocation, four workers | 22.30 | 5.39 | 35,875,887 | 316.82 | 5.35 | 800,045 |
| Explicit mixed reuse, four workers | 13.22 | 5.37 | 60,512,999 | 189.63 | 5.43 | 8,238 |
| Repeated literals, four workers | 12.99 | 5.38 | 30,803,351 | 125.68 | 5.40 | 400,043 |
| Explicit literal reuse, four workers | 9.86 | 5.18 | 40,577,828 | 96.03 | 5.21 | 60 |

Units are object replacements for mixed workloads and strings for literal
workloads. The 600,000 mixed-size allocations request 21.6 MB of object
storage, while the single-thread reuse control requests 294,912 bytes
for its 8,192 objects. Five-character strings request 42 bytes each, so
the 500,000 repeated literal constructions request 21 MB in aggregate.
Explicit reuse avoids constructing two new objects per mixed
iteration, and the unit count represents the same work in both modes.

### Bounded object block cache

The temporary cache keeps at most one 32-byte and one 40-byte block per
releasing thread (72 bytes of blocks plus pointer/counter storage).
A block enters the cache through the final weak-release retirement path,
after finalisation, deinitialisation, monitor teardown and removal of the
verification record. A take clears all bytes before setting a fresh
header, type and verification record. Variable-sized arrays and strings
are excluded by the size classes. The runtime allocator supplies aligned
blocks on a miss. A worker frees cached blocks at thread cleanup and
the process clears the main-thread cache at reporting. Verification
checking mode keeps the original quarantine path and bypasses reuse.
The experimental ARC freed count records logical retirement rather
than immediately returning a cached native block to the allocator.

| Workload | Release baseline/cache ms | Verify baseline/cache ms | Release baseline/cache peak MiB | Verify baseline/cache peak MiB | Native cache hits |
|---|---|---|---|---|---:|
| Mixed-size allocation | 52.78 / 45.53 | 106.45 / 96.09 | 5.05 / 5.13 | 5.14 / 5.12 | 591,806 |
| Mixed allocation, four workers | 22.30 / 20.85 | 316.82 / 304.67 | 5.39 / 5.41 | 5.35 / 5.34 | 791,800 |

The cache avoided most class allocation requests but improved release
time by approximately 14% for the single-thread synthetic ring and
6.5% for the concurrent ring. ARC allocation and retirement counts
were unchanged in both workloads. Native cache hits report the number
of object allocations served from already retired blocks in the
first run, rather than the number of logical ARC objects.

**Decision for #163.** Retain the system allocator. The experiment
substantiates the bounded retirement approach, but the small peak
working sets and modest concurrent improvement do not justify
introducing an allocator cache and changing native free accounting
for the current workloads. The explicit source-level control is a
larger opportunity when the application can prove private ownership.
Any future allocator change must preserve last weak release, object
identity, fresh alignment and metadata, cleared flags and reference
fields, deterministic finalisation, and verification bookkeeping.

### String literal compatibility

The explicit retained literal control improved release time by 38%
in the single-thread ring and 24% in the four-worker ring. The
distinct-string case provides a baseline for content construction
and shows that the benefit of repeated literal reuse does not generalise
to distinct values. Literal controls are application-level ownership
choices and permit LLVM to optimise repeated use.

The runtime contract checks confirm that equal text from separately
constructed literals has distinct object reference identity and that
a weak reference to a literal becomes dead after its last strong
release, even while a different equal literal remains alive.
A global intern table or an immortal literal would change both
observable behaviours. Permanent rooting would also alter shutdown
accounting and increase retained storage for distinct literals.

**Decision for #164.** Preserve the current literal construction and
weak-lifetime contract. Consider compiler-proved local reuse only
where identity, lifetime and publication are unobservable on every
path. Global interning or immortal literals require an explicit
compatibility decision and representative memory measurements before
implementation. The current data establishes no such decision.

## Verification

The experiments ran the scheduler stress workload and a runtime contract
workload covering object zero-initialisation, finalisation, weak
promotion, equal-text literal identity, concurrent file offsets, partial
reads, EOF, cancellation and invalid argument handling. The final
contract workload also exercises shared reference replacement and
weak acquisition, and checks that polling an unrelated completed task
advances an asynchronous file read and a cancellation callback before
either is explicitly awaited. Each verification process checks balanced
ARC accounting. Checking mode additionally exercises header validation
and quarantine.


The final stress matrix covered six configurations (baseline, padded
stripes, 16 KiB staging, 64 KiB staging, empty-poll guard and object
cache). Each passed five scheduler and five contract processes in both
release and verification modes, plus one verification contract process
with ARC_CHECK=1. That is 126 successful final stress processes. Every
verification stress process reported live=0. The cache reported zero
hits in checking mode, as required by the quarantine protocol. The
final paired scheduler repeat passed a further 42 stress processes
across the baseline and empty-poll guard with balanced accounting.

The full Windows x64 verification harness at O2 passed 410 checks with
zero failures. It also emitted target-specific objects for the other
supported architectures. Native execution of those targets was outside
the available host environment.
