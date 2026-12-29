# Verify build mode

This feature is step 4 of [M12, the production backend](../roadmap.md#m12--production-backend).
A `--verify` build includes ARC accounting, checking mode, leak reports and
retain and release statistics. The verification harness uses this mode for
its accounting checks and also tests selected samples in release mode.

    arcsharp samples/inherit.cs -o inherit --verify --run
    arcsharp samples/inherit.cs -o inherit --run

The first command prints the program output, then `[arc] alloc=5 dead=5 freed=5 live=0`
to standard error. The second prints only the program output.

## What changed

- `arcsharp` accepts `--verify`. It passes `-DARC_VERIFY` to `clang` when it
  compiles the runtime, so the runtime is compiled in verify mode.
  Without the flag the runtime is compiled as a release build. Verify and
  release builds keep separate cached runtime objects.
- `runtime/arc_runtime.c` wraps the accounting, the checks, the leak report,
  and the statistics in `#ifdef ARC_VERIFY`. Each counter increment goes through
  `ARC_ACCOUNT`, which compiles to nothing in a release build.
- The release build keeps the object layout, the ARC operations, and the
  destruction order. Language runtime checks, such as null and default array
  bounds checks, still run in release builds.
- `tools/verify.ps1` passes `--verify` for every run that reads the accounting
  line, the leak report, or the checking diagnostics. A new release section
  builds five samples without `--verify`, with `ARC_CHECK`, `ARC_LEAKS`, and
  `ARC_STATS` set, and checks that stderr has no accounting lines.
- `tools/compare-gc.ps1` measures both release and verification builds by default.
  The verification runs check `[arc-stats]` and `live`; release runs check
  the checksum, exit status and absence of accounting output.

## What a release build keeps

A release build still does everything a program needs in order to behave
correctly:

- An exception that nothing catches prints `Unhandled exception. Type: message`
  to standard error, and the process exits with code `70`.
- A finaliser that resurrects its object prints `ResurrectionException`, and
  the process exits with code `70`.
- A finaliser that throws is reported as `[arc] exception in finaliser of T
  ignored: ...` and ignored, as before. This is a program error, not accounting,
  so the line stays in a release build.
- A failed allocation prints `OutOfMemoryException` and exits with code `70`.
- Finalisers run at the last strong release, and `WeakReference<T>` behaves
  the same, because the header and the release logic are unchanged.

The exit codes and the program output are therefore the same in both builds.
Only the accounting is missing: the `[arc] alloc=` line, the `[arc] survivor`
and `[arc] cycle` leak-report lines, the `[arc-check]` diagnostics and the
`[arc-stats]` and `[arc-shared]` lines.

## Decisions

### A compile-time switch, not an environment variable

The accounting used to read `ARC_CHECK`, `ARC_LEAKS` and `ARC_STATS` from the
environment at run time. The harness set those variables, and a user who set
one by accident got extra work and extra output. A compile-time switch makes
the choice visible on the command line, and a release binary contains none of
the verification code. The environment variables are read only in a verify
build, so they have no effect on a release build.

### Release stubs keep the call sites unchanged

The emitter calls `arc_alloc_frame_enter`, `arc_alloc_frame_leave`,
`arc_set_roots`, `arc_report`, `track`, `retire` and `check_header` without
testing a flag. In a release build those functions are empty, or `retire` only
frees the object. The emitter therefore needs no change, and the IR is the
same for both builds.

### The release symbol set is a subset of the verify set

Both builds were compiled with `clang -Wall -Wextra -std=c11`. The verify build
exports the same 224 symbols as the runtime before this change. The release build
exports 195: every function is present, and the 29 that are missing are the
string literals used only by the checks and the leak report. The release build
has no new warnings.

### Compare-gc measures the verify build

Historical timings and peak memory in [GC comparison](gc-comparison.md)
come from a verification build (`-O2 --verify`, `ARC_STATS=1`). The counter
increments add work to reference operations. The comparison now measures
release (`-O2`) and verification mode in the same session, alongside the
.NET Release build. See the [release and verify medians](gc-comparison.md#release-and-verify-medians-29-december-2026)
for the measured overhead and memory trade-offs.

## Verification

`tools\verify.ps1` builds the samples with `--verify`, so every existing check
still runs in the verify configuration. The release section then checks the
other configuration on five samples: a clean run, a program that leaks a cycle,
an unhandled exception, a finaliser that resurrects its object, and a finaliser
that throws. Each one must keep its exit code and output, and print no
accounting lines. The results are recorded in [Verification](../verification.md).
