---
title: Roadmap
description: Settled architectural decisions, the compatibility target, completed milestones M1 through M12, M13 tooling, and planned M14 shared source libraries.
---

# Roadmap

ArcSharp is developed milestone by milestone against a defined **compatibility target**, not as an open-ended reimplementation of the entire .NET framework. Milestones **M1 through M12 are complete**, **M13 (Tooling)** is in progress, and **M14 (Shared source libraries)** is planned next.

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
| **M13 — Tooling** | `ArcSharp.Sdk`, `ArcSharp.Analyzers` NuGet publishing, incremental SDK builds, portable archives; language server & installer remaining | In progress |
| **M14 — Shared source libraries** | `@response` files, `--check` library mode, `--origin` labels, `--nowarn`, `ProjectReference` and source-only NuGet packages | Planned |

## Compatibility target summary

| Feature | Target | Current status |
|---|---|---|
| Classes, structs, record classes | Full | Supported (record structs and generic records rejected) |
| Interfaces, inheritance, generics | Full | Monomorphisation, variance, constraints, virtual/interface generic methods, `static abstract` |
| Delegates, lambdas, events | Full | Method groups, nested closures, local functions, field-like events |
| Core library, iterators, LINQ | Full | Strings, `decimal`, 5 collections, iterators, LINQ method & query syntax, anonymous types |
| `async` / `await` | Full | Single-threaded `Task`/`Task<T>`/`ValueTask` and `await using` |
| Exceptions & `using` | Full | Full unwind cleanup, runtime exceptions, `IDisposable` |
| `Span<T>`, `Memory<T>`, `ref` | Full | Stack and array spans, ref locals/returns/fields, Roslyn ref-safety |
| `WeakReference<T>` | Full | Fields, locals, and generic arguments |
| Reflection, `dynamic`, `unsafe` | Limited | Metadata inspection, compile-time class `dynamic`, scoped `fixed` pointers |

## Not scheduled

These items are explicitly outside the compatibility target:

- **Threads and atomic reference counts** (`ARC3300` reserved): requires a verified concurrent ownership and weak-promotion protocol, not just atomic increments.
- **Tracing or backup cycle collector:** closed decision.
- **Compiled `.NET` assembly dependencies or side-by-side library versions.**
- **Full .NET BCL** (networking, file I/O, reflection emit, etc.).
- **32-bit and big-endian targets** (the runtime assumes 8-byte slots).
