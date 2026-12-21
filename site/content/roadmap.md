---
title: Roadmap
description: Settled architectural decisions, the compatibility target, completed milestones M1 through M17 and future priorities.
---

# Roadmap

ArcSharp develops towards a defined **compatibility target**. Milestones **M1 through M17 are complete**. Further work is evaluated under future priorities.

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
| `Span<T>`, `Memory<T>`, `ref` | Full | Stack and array spans, ref locals/returns/fields, Roslyn ref-safety |
| `WeakReference<T>` | Full | Fields, locals, and generic arguments |
| Reflection, `dynamic`, `unsafe` | Limited | Metadata inspection, compile-time class `dynamic`, scoped `fixed` pointers |

M17 adopts the [Lean 4 reference-counting model](https://lean-lang.org/doc/reference/latest/Run-Time-Code/Reference-Counting/) as a starting point. Before another worker sees an object, the runtime must make its reachable graph safe to share. Verification covers shared reference loads and replacement, weak promotion, exception delivery and exactly-once finalisation on the last-releasing thread. M17 is implemented and verified. See [Parallel tasks](/delegates-and-async#parallel-tasks).

## Future priorities

The following options are unscheduled, in order of feasibility and value for small applications.

1. Overlap I/O on the existing scheduler with timers, cancellation and external completions.
2. Evaluate explicit OS thread creation and joining beyond the M17 worker pool.
3. Reconsider compiled NuGet dependencies if binary-only libraries justify a CIL importer and ownership analysis.

## Not scheduled

These items are explicitly outside the compatibility target:

- Direct OS thread management beyond the M17 task API.
- **Tracing or backup cycle collector:** closed decision.
- **Compiled `.NET` assembly dependencies or side-by-side library versions.**
- **Full .NET BCL** (beyond the M16 subset, including networking and reflection emit).
- **32-bit and big-endian targets** (the runtime assumes 8-byte slots).
