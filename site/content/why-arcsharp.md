---
title: Why ArcSharp
description: Why ArcSharp exists, and how it compares with the full .NET runtime, Native AOT, zero-allocation C#, and value-type-only subsets such as bflat and Unity's Burst.
---

# Why ArcSharp

C# gives you two memory models: a tracing garbage collector for classes, and value semantics for structs. Most approaches that avoid the collector today do so by giving up classes. ArcSharp takes a third route. It keeps classes, interfaces, inheritance, generics, closures, and async methods, and replaces the tracing collector with **automatic reference counting (ARC)**, so that memory is reclaimed deterministically on the thread that releases the last strong reference.

> [!NOTE]
> This page describes design intent and trade-offs. Statements about other runtimes are general characterisations. Measured figures from the shared workloads live in [Verification & benchmarks](/verification#comparing-with-the-net-garbage-collector).

## The problem

Tracing garbage collection is a strong default and the right choice for most applications. It becomes a constraint when you need:

- **Predictable latency.** Collection phases can pause execution at times you do not choose. Frame-paced software, audio processing, and latency-sensitive services feel those pauses.
- **Deterministic lifetimes.** A CLR finaliser runs eventually, on another thread, so it cannot release a resource at a known moment. `IDisposable` fills that gap by convention, and forgetting `Dispose()` is a bug the runtime cannot catch immediately.
- **A small, self-contained runtime.** A tracing collector brings its own threads, heap tuning, and platform machinery.

The usual escape hatch is to stop allocating heap objects altogether. That works, but it changes the language you write.

## What ArcSharp changes

| Aspect | ArcSharp behaviour |
|---|---|
| **Object lifetime** | Every heap object carries a reference count. The last strong release destroys it immediately. |
| **Pauses** | No stop-the-world phase. Reclamation work is spread inline at each release. |
| **Finalisers** | `~T()` runs synchronously at the last strong release, on that thread, derived class before base. No resurrection. |
| **Cycles** | Not collected. The compiler warns (`ARC3100`) and an ignored warning leaks. `WeakReference<T>` breaks them. |
| **Language surface** | Classes, interfaces, inheritance, generics, collections, LINQ, and single-threaded `async`/`await` remain available. |

The cost is explicit: a 24-byte header per heap object, retain and release traffic (reduced where the lifetime pass proves borrows, moves, or confined allocations), no heap compaction, and a cycle responsibility that the programmer owns. See the [Memory model](/memory-model) for the full contract.

## Comparison

| | Full .NET runtime | Native AOT | Zero-allocation C# | bflat and value-type subsets | ArcSharp |
|---|---|---|---|---|---|
| **Reclamation** | Tracing GC | Tracing GC | None needed, nothing is allocated | None, or manual | Reference counting |
| **Classes on the heap** | Yes | Yes | Avoided by discipline | Not available, or very limited | Yes |
| **Pauses** | Collection phases | Collection phases | None | None | None |
| **Deterministic destruction** | Via `using` and `Dispose()` only | Via `using` and `Dispose()` only | Not applicable | Manual | At last strong release, plus `using` |
| **Cycles** | Collected | Collected | Not applicable | Not applicable | Warned (`ARC3100`), leak if ignored |
| **Reflection and `dynamic`** | Full | Restricted | Same as host runtime | Largely absent | Limited metadata reflection and compile-time `dynamic` |
| **Startup and footprint** | Runtime plus JIT | Small, no JIT | Same as host runtime | Smallest | Small native C runtime, no tracing collector |

### Classic C# on the full runtime

This is the baseline: JIT compilation, a generational tracing collector, the full base class library, full reflection, and dynamic loading. It is the most compatible and productive option, and its collector reclaims reference cycles automatically.

Choose it when you depend on the .NET ecosystem and can tolerate collector pauses. ArcSharp is not a drop-in replacement for the CLR; it targets a narrower goal—deterministic memory—and gives up full BCL compatibility to get there.

### C# with Native AOT

Native AOT compiles ahead of time and removes the JIT, improving startup time and deployment size. It still runs the same tracing collector, so the memory model and GC pauses are unchanged.

If your goal is fast startup or a single native binary, Native AOT is usually the better choice. If your goal is deterministic reclamation without GC pauses, Native AOT does not change the memory model.

### Zero-allocation C# with structs and value types

You can write C# that avoids heap allocation using structs, `Span<T>`, `stackalloc`, pooled buffers, and `ref struct` types. Done carefully, the collector has nothing to do.

That approach is effective, but it relies on discipline rather than a runtime guarantee:

- **Inheritance and polymorphism are awkward.** Avoiding boxing pushes you toward generics and constraints everywhere.
- **Ownership is manual.** Pools and arenas require you to track who frees what, and mistakes become use-after-return bugs.
- **Heap-shaped data is awkward.** Trees, graphs, and shared object models are harder to express without custom handles or index tables.

ArcSharp lets you keep ordinary classes and interfaces for shared ownership while still giving you `Span<T>`, `stackalloc`, and scoped pointers where you want low-level control.

### bflat and value-type-only subsets

Projects such as [bflat](https://github.com/bflattened/bflat) can compile C# to native code without a standard runtime, and Unity's Burst compiler compiles a restricted subset of C# without managed reference types so hot loops can be vectorised.

| | Value-type-only subsets | ArcSharp |
|---|---|---|
| **How memory stays predictable** | By removing heap reference types | By counting references to them |
| **What you write** | A value-type dialect, often beside normal C# | Classes, interfaces, collections, and structs as usual |
| **Who owns lifetimes** | You, through buffers and layout | The runtime, through reference counts |
| **Where it fits** | Kernels, hot paths, bare-metal targets | Whole single-threaded programs with an object model |

## When ArcSharp fits

- Memory must be reclaimed at a predictable moment, with no garbage collection pauses to schedule around.
- A finaliser needs to release a resource synchronously when the last owner lets go.
- You want classes, interfaces, collections, LINQ, and `async`/`await` without switching to a value-type-only dialect.
- You want verifiable accounting (`--verify`) and leak reports (`ARC_LEAKS=1`) that prove every allocated object was reclaimed.

## When ArcSharp is the wrong choice

- You depend on the full .NET base class library, compiled NuGet packages, or multi-threading. ArcSharp is single-threaded and compiles a defined C# 12 subset with its own small core library.
- Your object graphs rely heavily on reference cycles that cannot be broken with `WeakReference<T>`.
- You need peak single-threaded throughput on allocation-churn workloads and can tolerate GC pauses. In the [M12 closeout benchmarks](/verification#comparing-with-the-net-garbage-collector), ArcSharp uses less peak working set and has zero pauses, while .NET finishes the churn workload faster in wall time.
- Native AOT or the full .NET runtime already meets your needs.

Two projects illustrate that balance.

- **An undo engine for a tile-map editor.** Revisions can share unchanged regions through ordinary class references. Dropping an old revision immediately reclaims its unique regions. On .NET and Native AOT, those regions wait for a collection. With pooled structs, the engine has to track which revisions still own each slot.
- **A single-threaded dialogue engine for a game.** Several quests can share a conversation object, and its finaliser can return a speaker slot to the pool in the same turn the last quest releases it. On .NET, prompt return of the slot calls for an explicit ownership protocol. A value-type-only implementation would also need a way to represent the shared conversation, such as a table of handles.

In both cases, ArcSharp keeps the class-based design and ties reclamation to an existing operation. The operation that releases the last reference also pays for cleanup.

## Next steps

- [Getting started](/getting-started) to install the toolchain and run your first native program
- [Memory model](/memory-model) for the exact ARC and finalisation contract
- [Verification & benchmarks](/verification) for measured numbers against the .NET GC
