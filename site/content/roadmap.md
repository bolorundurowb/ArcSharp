---
title: Roadmap
description: Settled architectural decisions, the compatibility target, completed milestones M1 through M20, planned bare-metal support, Rust runtime migration and future priorities.
---

# Roadmap

**M1–M20 are complete.** ArcSharp compiles a [subset of C# 12](/language-reference) to native code for five [hosted targets](/verification#verification-harness-and-ci-matrix). The runtime is written in C. See the [verification results](/verification) for platform coverage and performance measurements.

| Planned milestone | Completion criteria |
|---|---|
| [M21 — Freestanding and bare-metal support](#m21-freestanding-and-bare-metal-support) | Boot C# firmware in QEMU and on a physical AArch64 board with balanced ARC accounting. |
| [M22 — Rust runtime migration](#m22-rust-runtime-migration) | Replace the C runtime while preserving behaviour and ABI compatibility on hosted and M21 targets. |

## M21 — Freestanding and bare-metal support {#m21-freestanding-and-bare-metal-support}

**Planned.** M21 targets single-core, little-endian AArch64 firmware, starting with QEMU `virt` and one physical 64-bit board. C# programs will retain the existing ARC object model and deterministic finalisation while running without an operating system.

1. Add freestanding LLVM/Clang cross-compilation, ELF image linking, startup code and a documented memory map.
2. Separate portable ARC and language support from hosted services, with a bounded heap allocator, memory helpers, serial output and fatal termination.
3. Preserve weak references, finalisation and exception cleanup using single-core runtime state.
4. Define a bounded core library profile and diagnose calls requiring unavailable OS services, including calls through source libraries.
5. Provide board support, boot instructions and a hardware I/O example, alongside emulator and hardware verification.
6. Verify exact ARC accounting, allocation exhaustion, boot and teardown, unsupported APIs, image dependencies and size. Re-run the hosted harness and GC comparison.

The milestone is complete when supported C# firmware boots and runs in QEMU and on a documented physical board with balanced ARC accounting and no operating system dependencies. Managed interrupt handlers, multicore scheduling, 32-bit targets and RTOS integration are outside the initial scope.

See the [detailed M21 implementation plan](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/roadmap.md#m21--freestanding-and-bare-metal-support).

## M22 — Rust runtime migration {#m22-rust-runtime-migration}

**Planned.** Replace the entire C runtime with Rust, preserving the LLVM/C ABI, object layouts, supported C# behaviour and ARC guarantees across hosted and freestanding targets.

1. Establish the ABI, behavioural and benchmark baseline.
2. Integrate Cargo static libraries, release and verification builds, SDK packaging and the freestanding `no_std` profile.
3. Incrementally migrate numerics, text, I/O, networking, TLS, arrays, reflection, threads and asynchronous I/O.
4. Migrate exceptions, allocation, strong and weak ownership, finalisation and concurrent publication, with documented unsafe memory and ABI boundaries.
5. Compare C and Rust builds using exact output, ARC counts, diagnostics and exit codes. Check layouts, concurrent interleavings, runtime tests and supported sanitisers.
6. Retire the C implementation, update tooling and documentation, and record verification and benchmark results.

Preserve the 24-byte header and 8-byte slots, owned reference transfers, weak promotion, deterministic derived-before-base finalisation, iterative teardown, exception cleanup, permanent shared mode and safe concurrent acquisition. Visible cycles continue to warn and deliberately leak if ignored.

The milestone is complete when Rust is the sole runtime implementation and all supported profiles pass verification, including native library consumers on all hosted targets and M21 emulator and hardware fixtures. Record exact ARC accounting and five-run GC comparison medians.

See the [detailed M22 implementation plan](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/roadmap.md#m22--rust-runtime-migration).

## Completed milestones {#milestone-status}

| Milestone | Scope |
|---|---|
| **M1 — Roslyn frontend** | Replace hand-written parser/binder with Roslyn + `ArcSharp.References` |
| **M2 — Verification baseline** | `ARC_CHECK=1`, `ARC_STATS=1`, exact counts, destruction-point tests, CI |
| **M3 — Lifetime pass** | Borrows, last-use moves, and confined allocation lifetimes (`--dump-ownership`) |
| **M4 — Deterministic finalisers** | `~T()`, derived-before-base chains, worklist teardown, `GC.SuppressFinalize`, `ARC2016` |
| **M5 — Exceptions** | `try`/`catch`/`finally`/`throw`, `corelib/Exceptions.cs`, runtime exceptions, unwind cleanup |
| **M6 — Ordinary C#** | Enums, structs, records, patterns, properties/indexers, operators, `decimal`, nullable values, generic dispatch & variance |
| **M7 — Delegates, lambdas, events** | Single/multicast delegates, nested closures, local functions, field-like events, capture-cycle `ARC3100` |
| **M8 — Core library, iterators, LINQ** | UTF-16 strings/formatting, 5 generic collections, `yield` iterators, LINQ to objects, anonymous types |
| **M9 — `async` and `await`** | Single-threaded ARC state machines, `Task`, `Task<T>`, `ValueTask`, `await using` / `IAsyncDisposable` |
| **M10 — Spans and ref structs** | `Span<T>`, `ReadOnlySpan<T>`, `Memory<T>`, `stackalloc`, ref locals, ref returns, ref fields |
| **M11 — Limited surfaces** | Limited reflection (`typeof`/`GetType`), compile-time `dynamic`, scoped `unsafe` pointers and `fixed` |
| **M12 — Production backend** | LLVMSharp C API object writer, `-O0`–`-O3`, PDB/DWARF debug info, `--verify` mode, 4-platform native CI |
| **M13 — Tooling** | `ArcSharp.Sdk`, `ArcSharp.Analyzers` NuGet publishing, incremental SDK builds, compiler archives and installers, language server |
| **M14 — Shared source libraries** | The compiler supports `@response` files, `--check`, `--origin` and `--nowarn`. Labelled inputs enforce [namespace boundaries](/language-reference#source-library-boundaries). [Local project references](/projects-and-tooling#local-source-references) and source-only NuGet packages work. [Two applications](/projects-and-tooling#shared-library-sample) exercise both routes. |
| **M15 — Native library exports** | [Native shared libraries](/projects-and-tooling#native-shared-libraries) with an explicit C ABI, lifecycle and error statuses. C and .NET host checks covered the four original [native targets](/verification#m15-native-library-exports). |
| **M16 — Extended base class library** | [Command-line arguments, standard streams and environment lookup](/core-library#process-and-console), [files, directories, UTF-8 text and integer parsing](/core-library#files-and-text), [clocks and streaming JSON](/core-library#time-and-json) |
| **M17 — Parallel tasks and selective atomic reference counting** | Worker-pool `Task.Run`/`await`, `Interlocked`, non-atomic ARC for confined objects and synchronised ARC for shared graphs |
| **[M18 — Overlapping asynchronous I/O](#m18-overlapping-asynchronous-io)** | Timers, cancellation, task composition, async file and stream operations, completion queue |
| **[M19 — Core library completeness](#m19-core-library-completeness)** | Numerics, strings, utilities, collections, arrays, memory, files, typed JSON and synchronisation |
| **[M20 — Networking](#m20-networking)** | DNS, TCP/UDP sockets, URI, TLS, HTTP client and HTTP server |
### M18 — Overlapping asynchronous I/O {#m18-overlapping-asynchronous-io}

[Timers](/delegates-and-async#timers), [cancellation and task composition](/delegates-and-async#cancellation-and-task-composition) and [asynchronous streams](/core-library#asynchronous-streams) share the scheduler. A separate file executor keeps CPU workers available. Independent streams can overlap reads, writes and copies. Pending operations keep buffers and handles alive through completion and asynchronous disposal.

### M19 — Core library completeness {#m19-core-library-completeness}

M19 expanded [numerics](/core-library#numerics-and-primitive-conversions), text, collections, LINQ, memory and file APIs. It added [typed JSON serialisation](/core-library#time-and-json), [synchronisation](/core-library#synchronisation) and concurrent collections. Data transformation tests exercise parallel access and cleanup on failure.

### M20 — Networking {#m20-networking}

[Networking](/core-library#networking) builds on M18 completions and M19 serialisation. It covers DNS, TCP, UDP, URI handling, TLS clients and HTTP/1.1 clients and servers. A local JSON service exercises .NET interoperability, certificate validation, cancellation and concurrent requests. HTTP/2, HTTP/3 and HTTPS server hosting remain outside the subset.

## Compatibility target summary

The [full roadmap](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/roadmap.md#compatibility-target) defines the target for each feature. The [language reference](/language-reference) lists supported forms and diagnostics.

| Feature | Current scope |
|---|---|
| Classes, structs, record classes | Supported (record structs and generic records rejected) |
| Interfaces, inheritance, generics | Monomorphisation, variance, constraints, virtual/interface generic methods on classes and non-generic `static abstract` members |
| Delegates, lambdas, events | Method groups, nested closures, local functions, field-like events |
| Core library, iterators, LINQ | Strings, `decimal`, generic collections, iterators, LINQ method & query syntax, anonymous types |
| `async` / `await` | Cooperative `Task`/`Task<T>`/`ValueTask`, `await using`, and parallel `Task.Run` |
| Exceptions & `using` | Full unwind cleanup, runtime exceptions, `IDisposable` |
| `Span<T>`, `Memory<T>`, `ref` | Stack and array spans, ref locals/returns/fields, Roslyn ref-safety |
| `WeakReference<T>` | Fields, locals, and generic arguments |
| Reflection, `dynamic`, `unsafe` | Metadata inspection, compile-time class `dynamic`, scoped `fixed` pointers |

## Settled architectural decisions

| Decision | Choice |
|---|---|
| **Fallback** | When the lifetime pass cannot prove a borrow, move, or confinement, the compiler emits ordinary ARC. No new ownership syntax. |
| **Uniform header** | Every heap object keeps the 24-byte header (`strong`, `weak`, `TypeInfo*`). Proved lifetimes skip count traffic without changing object identity. |
| **Roslyn frontend** | Roslyn parses and binds against `ArcSharp.References`. Layout, lifetime analysis, LLVM emission, and the C runtime belong to ArcSharp. |
| **No stock CIL stage** | The ownership tree sits directly between Roslyn and LLVM; CLR IL drops escape and last-release facts. |
| **Reference cycles** | `ARC3100` warns on visible cycles; the program stays legal; ignored warnings leak; `WeakReference<T>` breaks them. No backup cycle collector. |
| **Deterministic finalisation** | `~T()` runs synchronously on the releasing thread, derived before base. Resurrection and `GC.ReRegisterForFinalize` are rejected. |
| **Shared libraries** | Libraries are C# source compiled with the application (local project references or source-only NuGet packages). Compiled `.dll` assemblies are not loaded. |

## Future priorities

Direct OS thread management beyond the worker pool and compiled NuGet dependencies remain unscheduled. Supporting binary-only libraries would require a CIL importer and ownership analysis.

### Runtime cost investigations

The [runtime cost investigation](/runtime-costs) measures scheduler
polling, external I/O, worker queues, stripe contention, small-object churn,
literal construction and binary staging. Keep the four-worker scheduler,
notification protocol and compact stripes until representative workloads
justify a change. Prioritise evaluating bounded native staging across buffer
sizes and stack limits before considering packed slots. Object pooling requires proof of
last weak release and fresh object state. Literal deduplication requires an
explicit decision about identity, weak lifetime and publication. Packed
arrays require a separate emitter/runtime ABI and compatibility decision.
The uniform layout and current allocation semantics remain the baseline.

The [follow-up investigations](/runtime-cost-followups) evaluated wider staging sizes,
cache-line padding, a locked empty-poll guard, a bounded object cache
and explicit literal reuse. Keep the 4 KiB staging threshold, compact
stripes, current scheduler polling path, system allocator and current
literal identity and weak-lifetime semantics. The experiments found
isolated gains and mixed results in the wider workloads. Future work
requires representative repeatable benefits, native-target verification
and the compatibility decisions described in the report.

## Not scheduled

These items are explicitly outside the compatibility target:

- A tracing or backup cycle collector.
- Side-by-side library versions.
- **Full .NET BCL** (beyond the M16 and M18–M20 surfaces, including unrestricted reflection emit).
- **32-bit and big-endian targets** (the runtime assumes 8-byte slots).
