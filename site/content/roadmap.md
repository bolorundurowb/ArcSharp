---
title: Roadmap
description: Settled architectural decisions, the compatibility target, completed milestones M1 through M20, planned bare-metal support, Rust runtime migration and future priorities.
---

# Roadmap

ArcSharp develops towards a defined **compatibility target**. Milestones **M1 through M20 are complete**. M21 plans freestanding and bare-metal support. M22 plans the migration of the runtime to Rust.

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

## Milestone status

| Milestone | Scope | Status |
|---|---|---|
| **M1 — Roslyn frontend** | Replace hand-written parser/binder with Roslyn + `ArcSharp.References` | Complete |
| **M2 — Verification baseline** | `ARC_CHECK=1`, `ARC_STATS=1`, exact counts, destruction-point tests, CI | Complete |
| **M3 — Lifetime pass** | Borrows, last-use moves, and confined allocation lifetimes (`--dump-ownership`) | Complete |
| **M4 — Deterministic finalisers** | `~T()`, derived-before-base chains, worklist teardown, `GC.SuppressFinalize`, `ARC2016` | Complete |
| **M5 — Exceptions** | `try`/`catch`/`finally`/`throw`, `corelib/Exceptions.cs`, runtime exceptions, unwind cleanup | Complete |
| **M6 — Ordinary C#** | Enums, structs, records, patterns, properties/indexers, operators, `decimal`, nullable values, generic dispatch & variance | Complete |
| **M7 — Delegates, lambdas, events** | Single/multicast delegates, nested closures, local functions, field-like events, capture-cycle `ARC3100` | Complete |
| **M8 — Core library, iterators, LINQ** | UTF-16 strings/formatting, 5 generic collections, `yield` iterators, LINQ to objects, anonymous types | Complete |
| **M9 — `async` and `await`** | Single-threaded ARC state machines, `Task`, `Task<T>`, `ValueTask`, `await using` / `IAsyncDisposable` | Complete |
| **M10 — Spans and ref structs** | `Span<T>`, `ReadOnlySpan<T>`, `Memory<T>`, `stackalloc`, ref locals, ref returns, ref fields | Complete |
| **M11 — Limited surfaces** | Limited reflection (`typeof`/`GetType`), compile-time `dynamic`, scoped `unsafe` pointers and `fixed` | Complete |
| **M12 — Production backend** | LLVMSharp C API object writer, `-O0`–`-O3`, PDB/DWARF debug info, `--verify` mode, 4-platform native CI | Complete |
| **M13 — Tooling** | `ArcSharp.Sdk`, `ArcSharp.Analyzers` NuGet publishing, incremental SDK builds, compiler archives and installers, language server | Complete |
| **M14 — Shared source libraries** | The compiler supports `@response` files, `--check`, `--origin` and `--nowarn`. Labelled inputs enforce [namespace boundaries](/language-reference#source-library-boundaries). [Local project references](/projects-and-tooling#local-source-references) and source-only NuGet packages work. [Two applications](/projects-and-tooling#shared-library-sample) exercise both routes. | Complete |
| **M15 — Native library exports** | [Native shared libraries](/projects-and-tooling#native-shared-libraries) with an explicit C ABI, lifecycle and error statuses. C and .NET host checks cover all four [native targets](/verification#m15-native-library-exports). | Complete |
| **M16 — Extended base class library** | [Command-line arguments, standard streams and environment lookup](/core-library#process-and-console), [files, directories, UTF-8 text and integer parsing](/core-library#files-and-text), [clocks and streaming JSON](/core-library#time-and-json) | Complete |
| **M17 — Parallel tasks and selective atomic reference counting** | Worker-pool `Task.Run`/`await`, `Interlocked`, non-atomic ARC for confined objects and synchronised ARC for shared graphs | Complete |
| **[M18 — Overlapping asynchronous I/O](#m18-overlapping-asynchronous-io)** | Timers, cancellation, task composition, async file and stream operations, completion queue | Complete |
| **[M19 — Core library completeness](#m19-core-library-completeness)** | Numerics, strings, utilities, collections, arrays, memory, files, typed JSON and synchronisation | Complete |
| **[M20 — Networking](#m20-networking)** | DNS, TCP/UDP sockets, URI, TLS, HTTP client and HTTP server | Complete |
| **[M21 — Freestanding and bare-metal support](#m21-freestanding-and-bare-metal-support)** | Single-core AArch64 firmware, freestanding ARC runtime and board support | Planned |
| **[M22 — Rust runtime migration](#m22-rust-runtime-migration)** | Rust runtime for hosted and freestanding targets with ABI and ARC parity | Planned |

M16 targets a command-line tool that processes files larger than its read buffer and writes a machine-readable report. Verification covers output, diagnostics, deterministic handle cleanup and ARC accounting on success and failure.

## Compatibility target summary

| Feature | Target | Current status |
|---|---|---|
| Classes, structs, record classes | Full | Supported (record structs and generic records rejected) |
| Interfaces, inheritance, generics | Full | Monomorphisation, variance, constraints, virtual/interface generic methods, `static abstract` |
| Delegates, lambdas, events | Full | Method groups, nested closures, local functions, field-like events |
| Core library, iterators, LINQ | Full | Strings, `decimal`, 5 collections, iterators, LINQ method & query syntax, anonymous types |
| `async` / `await` | Full | Cooperative `Task`/`Task<T>`/`ValueTask`, `await using`, and parallel `Task.Run` |
| Exceptions & `using` | Full | Full unwind cleanup, runtime exceptions, `IDisposable` |
| Overlapping async I/O | Timers, cancellation and selected file/stream APIs | Complete (M18) |
| Core library completeness | Remaining practical non-networking API families | Complete (M19) |
| Networking | DNS, sockets, URI, TLS and HTTP/1.1 | Complete (M20) |
| Freestanding and bare-metal execution | Single-core 64-bit firmware and bounded core library profile | Planned (M21) |
| `Span<T>`, `Memory<T>`, `ref` | Full | Stack and array spans, ref locals/returns/fields, Roslyn ref-safety |
| `WeakReference<T>` | Full | Fields, locals, and generic arguments |
| Reflection, `dynamic`, `unsafe` | Limited | Metadata inspection, compile-time class `dynamic`, scoped `fixed` pointers |

M17 adopts the [Lean 4 reference-counting model](https://lean-lang.org/doc/reference/latest/Run-Time-Code/Reference-Counting/) as a starting point. Before another worker sees an object, the runtime must make its reachable graph safe to share. Verification covers shared reference loads and replacement, weak promotion, exception delivery and exactly-once finalisation on the last-releasing thread. M17 is implemented and verified. See [Parallel tasks](/delegates-and-async#parallel-tasks).

## M18 — Overlapping asynchronous I/O {#m18-overlapping-asynchronous-io}

M18 will allow a single application thread to continue processing while independent file operations are pending, using the existing async scheduler. The native file executor and timer scheduler are implemented.

1. **Implemented.** Extend the scheduler with external completions, monotonic timers and [`Task.Delay`](/delegates-and-async#timers), without busy waiting.
2. **Implemented.** Add [cancellation tokens and task composition](/delegates-and-async#cancellation-and-task-composition), cancellation exceptions, `Task.IsCanceled`, `Task.WhenAny` and completion of `Task.WhenAll` across faults and cancellation.
3. **Implemented.** Add byte-array [`ReadAsync`, `WriteAsync` and `FlushAsync`](/core-library#asynchronous-streams) on streams. Regular files use a separate bounded native I/O executor, allowing the CPU worker pool to remain available. Start with one pending operation per file stream and concurrent operations on independent streams. Queued work can be cancelled; an active native call completes and reports its outcome.
4. Add `CopyToAsync`, `DisposeAsync` and the async byte and text file convenience methods. Keep handles, tasks and buffers alive until the native operation has safely ended. Drain work and release all request roots at shutdown.
5. Verify overlap with controlled interleavings, cancellation races, file errors, partial reads, disposal, exception delivery and resource cleanup on all four native targets. Record exact ARC accounting and benchmark results.

The initial scope is regular files and memory streams. Networking, pipes, async console streams, async iterators and kernel-specific completion backends are deferred. See the [detailed M18 implementation plan](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/roadmap.md#m18--overlapping-asynchronous-io).

## M19 — Core library completeness {#m19-core-library-completeness}

M19 closes the practical non-networking gaps in the existing core library.

1. **Implemented.** Add `Math`, `MathF`, `Random`, primitive parsing and `Convert`.
2. **Implemented.** Expand strings and text utilities, with `Guid` and a bounded `Regex` surface.
3. **Implemented.** Add array and span operations, `ReadOnlyMemory<T>`, collection interfaces, comparers, bulk operations and remaining LINQ comparer/type operators.
4. **Implemented.** Expand file and path operations, stream copying, resizing and asynchronous memory-buffer overloads.
5. **Implemented.** Add `JsonDocument`, `JsonElement` and typed `JsonSerializer` on the existing streaming JSON foundation.
6. **Implemented.** Add `Monitor`/`lock`, `SemaphoreSlim`, scalar `Volatile` and `Interlocked` operations, task completion sources, cancellation registration and basic concurrent collections.
7. **Implemented.** Verify standard C# data transformation software, including reference-containing collections, exceptional cleanup, parallel access and ARC accounting. Record supported signatures and measured benchmark results.

See the [detailed M19 implementation plan](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/roadmap.md#m19--core-library-completeness-for-native-applications).

## M20 — Networking {#m20-networking}

M20 delivered native network clients and small servers to ArcSharp using M18's asynchronous completion machinery and M19's core library APIs.

1. **Implemented.** IP addresses, endpoints, DNS and cross-platform asynchronous socket infrastructure.
2. **Implemented.** TCP, UDP, sockets and `NetworkStream`, with partial transfer handling, deadlines, cancellation and explicit connection ownership.
3. **Implemented.** `Uri` and TLS client transport with certificate-chain and hostname validation. Select and document the TLS backend and release dependencies.
4. **Implemented.** An HTTP/1.1 `HttpClient` subset for HTTP and HTTPS, including bounded stream content, redirects, framing and deterministic connection closure.
5. **Implemented.** An HTTP/1.1 `HttpListener` subset with independent connections, request and response streams, resource limits and graceful shutdown.
6. **Implemented.** A local HTTP JSON service and client on all four native targets, including .NET interoperability, TLS validation, simultaneous requests, cancellation and ARC-safe resource disposal.

HTTP/2, HTTP/3, HTTPS server hosting and the full ASP.NET Core framework remain outside this milestone. See the [detailed M20 implementation plan](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/roadmap.md#m20--networking).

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

The milestone is complete when Rust is the sole runtime implementation and all supported profiles pass verification, including native library consumers on all four hosted targets and M21 emulator and hardware fixtures. Record exact ARC accounting and five-run GC comparison medians.

See the [detailed M22 implementation plan](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/roadmap.md#m22--rust-runtime-migration).

## Future priorities

The following options are unscheduled, in order of feasibility and value for small applications.

1. Evaluate explicit OS thread creation and joining beyond the M17 worker pool.
2. Reconsider compiled NuGet dependencies if binary-only libraries justify a CIL importer and ownership analysis.

## Not scheduled

These items are explicitly outside the compatibility target:

- Direct OS thread management beyond the M17 task API.
- **Tracing or backup cycle collector:** closed decision.
- **Compiled `.NET` assembly dependencies or side-by-side library versions.**
- **Full .NET BCL** (beyond the M16 and M18–M20 surfaces, including unrestricted reflection emit).
- **32-bit and big-endian targets** (the runtime assumes 8-byte slots).
