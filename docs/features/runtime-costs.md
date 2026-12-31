# Runtime cost investigation

Issues [#143](https://github.com/bolorundurowb/ArcSharp/issues/143) and
[#144](https://github.com/bolorundurowb/ArcSharp/issues/144) investigate
scheduler overhead, allocation traffic and data layout.

See the [follow-up investigations](runtime-cost-followups.md) for broader measurements and the resulting roadmap decisions.

## Reproduction

On Windows x64, build the compiler with .NET 11 and run:

```powershell
dotnet build -c Release
powershell -ExecutionPolicy Bypass -File tools/measure-runtime-costs.ps1
```

The script compiles the same source in release and verification modes with
the default optimisation level. It checks the expected checksum and requires
balanced ARC accounting on every verification run. Each reported timing and
peak working set is the median of five fresh processes. The whole process
is timed, including startup and teardown. Throughput is derived from the
median elapsed time. The file workload uses a temporary file and the OS
page cache. It measures buffered I/O, including conversion between byte
slots and native bytes, and does not measure physical disk throughput.

## Baseline measurements

Windows x64, 20 logical processors, Intel family 6 model 198, .NET SDK
11.0.101, Clang 22.1.8. An initial run overlapped the verification harness. The table uses
the final baseline repeat with reuse controls and checks that the read
overwrites the buffer. The experimental table uses its earlier paired
baseline. Absolute timings may vary.

| Workload | Operations or bytes | Release ms | Release peak MiB | Release units/s | Verify ms | Verify peak MiB | ARC allocations |
|---|---:|---:|---:|---:|---:|---:|---:|
| Small object churn | 1,000,000 | 41.71 | 5.03 | 23,975,641 | 90.21 | 5.08 | 1,000,008 |
| Repeated literal | 1,000,000 | 38.97 | 5.04 | 25,657,999 | 69.37 | 5.09 | 1,000,009 |
| Explicit object reuse | 1,000,000 | 15.55 | 5.03 | 64,290,490 | 31.88 | 5.09 | 11 |
| Explicit literal reuse | 1,000,000 | 8.82 | 5.02 | 113,364,546 | 7.80 | 5.09 | 12 |
| Completed task polling | 1,000,000 | 95.77 | 5.05 | 10,441,225 | 123.10 | 5.12 | 13 |
| Queue, batches of 1 | 2,000 | 18.28 | 5.14 | 109,436 | 20.41 | 5.17 | 10,013 |
| Queue, batches of 16 | 8,000 | 23.69 | 5.18 | 337,762 | 41.11 | 5.20 | 32,513 |
| Separate slots, four workers | 200,000 | 28.69 | 5.21 | 6,970,001 | 130.41 | 5.25 | 200,058 |
| Shared slot, four workers | 200,000 | 89.34 | 5.21 | 2,238,702 | 154.35 | 5.25 | 200,060 |
| Binary I/O, 4 KiB | 16,384,000 | 28.74 | 5.75 | 570,084,483 | 28.77 | 5.78 | 82 |
| Binary I/O, 64 KiB | 32,768,000 | 48.86 | 5.89 | 670,704,375 | 36.13 | 6.30 | 82 |
| External async I/O with polling, 4 KiB | 8,192,000 | 236.76 | 5.84 | 34,600,732 | 318.68 | 5.87 | 8,084 |
| External async I/O with wait, 4 KiB | 8,192,000 | 34.76 | 5.84 | 235,640,648 | 35.24 | 5.86 | 8,084 |

Throughput units are operations per second for the first nine rows and bytes
per second for I/O. Allocation totals are from the first verification
process of each case.

All verification runs freed every ARC allocation. Concurrent publication
can cause small variations in allocation totals. Counts exclude native
queue nodes, synchronisation structures and byte staging buffers.

## Allocation and layout

A one-field object requests 32 bytes (24-byte header and one slot). The
churn loop therefore requests 32 MB of object storage in aggregate and
achieves approximately 24.0 million allocations per second in release.
The repeated literal has 25 UTF-16 code units and requests 82 bytes
including its header, or about 82 MB across one million
constructions. Release throughput was 25.7 million constructions per second.
The low peak working sets indicate that allocations are short-lived.

The source-level controls keep one object or literal alive for the entire
loop. Explicit object reuse reduced release time from 41.71 to 15.55 ms
and explicit literal reuse from 38.97 to 8.82 ms. Both reduced ARC traffic
to setup and reporting allocations. These are estimates of potential
savings when the program can prove reuse is valid. They allow LLVM to
optimise a reused value, and do not model the runtime costs of an allocator
pool or a synchronised interning table.

A byte array requests 48 + 8 * length bytes. The 4 KiB buffer occupies
32,816 bytes and the 64 KiB buffer 524,336 bytes before allocator overhead.
Synchronous file I/O uses stack staging for transfers up to 4,096 bytes
and allocates a contiguous native buffer for larger transfers. The 64 KiB
workload performs 500 staging allocations totalling 32,768,000 requested
bytes, while the 4 KiB workload performs no heap staging allocations in
the read and write routines. Release throughput was approximately 570 MB/s
and 671 MB/s respectively (decimal MB, reads plus writes).

The `-Experiment staging-stack` variant raises only the native stack
staging threshold from 4 KiB to 64 KiB in a temporary runtime. It avoids
all 500 heap staging allocations in the large-block case. The array
layout and conversion loops are identical.

| Block | Mode | Baseline ms | 64 KiB staging ms | Baseline peak MiB | 64 KiB staging peak MiB |
|---|---|---:|---:|---:|---:|
| 4 KiB | Release | 28.74 | 28.63 | 5.75 | 5.79 |
| 64 KiB | Release | 48.86 | 36.00 | 5.89 | 5.90 |
| 4 KiB | Verify | 28.77 | 29.53 | 5.78 | 5.83 |
| 64 KiB | Verify | 36.13 | 35.67 | 6.30 | 6.30 |

Each verification run had 82 balanced ARC allocations. The 64 KiB variant
improved large-block release throughput from 671 MB/s to 910 MB/s, with
similar peak working set. Verification-mode timings changed little, and
baseline repeats show substantial time variation. A larger stack frame
uses 64 KiB per synchronous native call, including small transfers. A
production decision needs stack limits on all targets and measurements
across buffer sizes and workloads with multiple active I/O calls. The
experiment supports investigating a bounded staging strategy first.

Consider native staging first if larger workloads establish a memory
bottleneck. A bounded, per-operation buffer strategy could avoid repeated
allocation while retaining the existing eight-byte element ABI. Concurrent
and cancelled operations must exclusively own their staging memory until
native completion. Test partial reads, offsets, cancellation and errors.

Object reuse needs a proof that the allocation has reached its last weak
release, including all verification records and any monitor state. Reusing
a dead object before that point would change weak promotion and reference
identity. A reused block must have a fresh strong count, cleared flags and
fields, correct type metadata and alignment. Publication is permanent for
each object lifetime. User finalisers still run at the last strong release.
The measurements do not justify a custom allocator at present.

Deduplicating literals could reduce allocation traffic but changes
observable reference identity and weak lifetime if a literal is rooted or
made immortal. Deduplication would require an explicit compatibility
decision covering identity, ARC accounting, thread-safe publication and
weak promotion. Keep existing literal construction until that decision and
a representative application demonstrate a benefit.

Packing byte arrays would change alignment, element addressing, spans,
pointer access, reflection and the emitter/runtime ABI. It also requires
checked length and offset arithmetic and consistent behaviour across all
native targets. Record the eight-fold element storage cost and keep the
current layout.

## Scheduler

Polling an already complete task costs about 96 ns per call in release,
including process overhead. It takes the scheduler lock and runs external
progress even when no operation is pending. A completed-task fast path
would need an acquire load paired with release publication of the result
and exception. It also needs a defined way to preserve external progress:
while polling a completed task, other file, network and timer operations
can currently advance. Do not bypass that behaviour without a separate
compatibility decision.

Queue throughput was about 109,000 jobs/s at width one and 338,000 jobs/s at
width sixteen. Each job allocates one native ArcWorkItem (16 bytes on x64),
so those runs request 32,000 and 128,000 bytes of native queue nodes
respectively. Each completed job also broadcasts on the scheduler
condition variable after decrementing the pending count. These figures
identify the queue and wake-up traffic but do not attribute time separately
to allocation, lock acquisition, broadcasting and managed task completion.

The four-worker shared-slot workload was roughly three times slower than
separate slots in the final release run. It includes publication, retain/release,
allocation and slot acquisition. Separate slots can map to the same stripe
or cache line, so the result alone cannot establish a benefit from padding.
The shared slot deliberately tests true contention, which padding does not
remove. External I/O polling includes OS scheduling and completion
processing, and cannot be compared directly with completed task polling.

The baseline supports retaining the four-worker scheduler, existing
notification protocol and compact stripe layout while collecting further
representative contention measurements. Pooling queue nodes would add a
synchronised freelist and shutdown cleanup for a small allocation;
investigate only if allocation profiles establish a significant cost.


### Experimental comparisons

Run the same script with `-Experiment padded`, `-Experiment workers8`,
`-Experiment queue-reuse` or
`-Experiment idle-notify`. Each experiment uses a temporary copy of the
runtime, and compiles and runs both modes. The padded version gives each
of the 256 slot stripes a 64-byte alignment. The worker variant doubles
the worker count. The notification variant retains the per-task completion
notification and broadcasts after native worker cleanup only when the
pending count reaches zero. The queue reuse variant uses a bounded 64-node static cache,
scanning under the pool mutex to acquire and return nodes, with native
allocation as fallback.

The following measurements used the paired baseline before the explicit reuse
controls were added.

| Runtime | Mode | Queue width 1 ms | Queue width 16 ms | Separate slot ms | Shared slot ms |
|---|---|---:|---:|---:|---:|
| Baseline | Release | 19.20 | 23.96 | 22.01 | 89.28 |
| Padded stripes | Release | 28.50 | 24.00 | 15.32 | 85.95 |
| Eight workers | Release | 19.78 | 29.41 | 18.83 | 86.66 |
| Queue reuse | Release | 17.86 | 23.81 | 21.50 | 87.35 |
| Idle notification | Release | 19.32 | 23.09 | 21.01 | 87.14 |
| Baseline | Verify | 33.26 | 45.80 | 141.69 | 169.90 |
| Padded stripes | Verify | 21.76 | 41.76 | 133.17 | 156.12 |
| Eight workers | Verify | 20.21 | 40.92 | 135.22 | 157.61 |
| Queue reuse | Verify | 18.98 | 41.06 | 126.30 | 161.63 |
| Idle notification | Verify | 19.79 | 41.15 | 128.76 | 154.78 |

Each experimental verification workload had balanced ARC accounting.
Peak working sets remained between 5.13 and 5.27 MiB for these cases.
Padding reduced separate-slot release time by about 30% on this host,
at the cost of increasing the stripe table from 256 bytes to 16 KiB.
Shared-slot contention changed little. Eight workers worsened the
wide-batch release result. The bounded queue reuse variant was close to the
baseline at both widths and incurs additional lock and scan work. Idle
notification made little release-mode
difference. The verification-mode differences are sensitive to the
accounting lock and run-to-run noise. None warrants a production change
from a single host and synthetic workload.

The explicit asynchronous wait completed the same file work in 34.76 ms
versus 236.76 ms for polling in release. Both paths allocate the same
number of ARC objects. Prefer waiting or awaiting asynchronous operations
when application code does not need busy polling.

### Verification

The unmodified runtime passed the complete Windows x64 verification
harness at the default optimisation level, with 410 passed and zero failed.
This includes the publication, shared acquisition, parallel verification,
worker pool, timer workers, task composition, cancellation race, async file
and shutdown samples. The dedicated scheduler stress program ran 100
nested worker waits and 100 task cancellation races in each process,
then returned from Main with a queued worker. The baseline and all four
experimental runtimes passed five release and five verification processes
each, for 50 successful scheduler stress processes. The final script also
passed one additional stress process per mode for idle notification and
queue reuse, and five per mode for stack staging. Every verification stress
process reported balanced accounting; the first in each configuration
reported alloc=2009 dead=2009 freed=2009 live=0. Nested waits used a spare
worker, so pool-saturation deadlocks are outside this stress case.
Experimental measurements and stress results establish feasibility on this
host; deployment would require the complete verification suite on all
native targets.
