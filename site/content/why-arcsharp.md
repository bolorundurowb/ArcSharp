---
title: Why ArcSharp
description: Why ArcSharp exists, how its memory model compares with .NET, and native engine projects that can benefit from deterministic lifetimes.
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
| **Pauses** | No tracing collection phase. Reclamation work runs inline at the last release. |
| **Finalisers** | `~T()` runs synchronously at the last strong release, on that thread, derived class before base. No resurrection. |
| **Cycles** | Not collected. The compiler warns (`ARC3100`) and an ignored warning leaks. `WeakReference<T>` breaks them. |
| **Language surface** | Classes, interfaces, inheritance, generics, collections, LINQ, and `async`/`await` and parallel tasks remain available. |

The cost is explicit: a 24-byte header per heap object, retain and release traffic (reduced where the lifetime pass proves borrows, moves, or confined allocations), no heap compaction, and a cycle responsibility that the programmer owns. See the [Memory model](/memory-model) for the full contract.

## Comparison

| | Full .NET runtime | Native AOT | Zero-allocation C# | bflat and value-type subsets | ArcSharp |
|---|---|---|---|---|---|
| **Reclamation** | Tracing GC | Tracing GC | None needed, nothing is allocated | None, or manual | Reference counting |
| **Classes on the heap** | Yes | Yes | Avoided by discipline | Not available, or very limited | Yes |
| **Tracing collection pauses** | Possible | Possible | None from allocation-free code | None | None |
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
| **Where it fits** | Kernels, hot paths, bare-metal targets | Whole native programs with an object model |

## What to build with ArcSharp

Developers often implement rendering, simulation, audio processing and other native engine components in C, C++ or Rust because they need control over memory reclamation and the timing of work. ArcSharp makes it possible to explore those components in C# while keeping classes and shared ownership. The most promising workloads combine numerical or buffer-oriented inner loops with changing, largely acyclic object graphs.

The following project ideas are within the current language and library subset. They are proposed workloads for experimentation, with performance and suitability to be established by measurement.

### Software renderer or ray tracer

Build a CPU renderer that takes a scene, renders it in tiles and writes a PPM image. Represent geometry, materials, textures and acceleration structures as classes or arrays, with structs for vectors and rays. Shared scene assets can remain alive across several scene instances and be reclaimed when their last owner releases them. A weak cache can keep entries discoverable while an active scene owns them.

Use `Math` and `MathF`, arrays, spans, file I/O and `Task.Run` for independent tiles. Make scene replacement and teardown explicit phases, and measure tile throughput, frame-time distributions and memory reclaimed when a scene is replaced. The initial project renders into memory or a file using the CPU.

### Physics and collision engine

Build a two-dimensional rigid-body simulator with circles, boxes, collision detection, impulses and a fixed-timestep update. Use structs for numerical state and classes for bodies, shapes and constraints. A shape shared by several bodies survives until the last body or other owner releases it. Weak references can represent back-references where they are appropriate.

Use custom vector structs, arrays, generic collections, `MathF` and parallel tasks for independent simulation islands. Reuse buffers in the step loop and schedule potentially expensive teardown between steps. Measure step-time distributions and the cost of adding and removing large groups of bodies. This engine can run headlessly and export scalar simulation operations through the native library ABI.

### Audio synthesis and mixing engine

Build an offline synthesiser with oscillators, filters, envelopes and a mixer of shared voices and instruments. Voice and processing-node classes give instruments independent lifetimes, while immutable shared wave tables survive until their last owner releases them. Acyclic routing and weak back-references avoid retaining abandoned graphs.

Use `MathF`, arrays and spans to process preallocated sample blocks; write PCM WAV output using file streams. Measure block-processing time, retained memory after voice removal and worst observed teardown time. Audio device integration and real-time callback scheduling require additional platform support. Keep allocation and graph destruction outside a deadline-sensitive processing loop.

### Embeddable native engine

Package a simulation, procedural generator or numerical engine as a native shared library. C and .NET hosts can initialise it, make scalar calls and shut it down. The library owns its internal C# object graph with ARC, so a host can use it without hosting an additional tracing collector for that engine.

The current [native library ABI](/projects-and-tooling#native-shared-libraries) supports fixed-width integer and floating-point arguments and results on one native caller thread. Use integer identifiers for engine-owned state and explicit lifetime operations at this boundary. For example, a host can create a simulation body, advance the world and query a body's coordinates. Measure call overhead and verify that releasing state and shutting down the library reclaim the expected objects. Bulk pointer/array arguments and concurrent host entry points require further ABI work.

### Measuring the benefits

Use release builds and equivalent workloads when comparing ArcSharp with ordinary .NET and Native AOT. Record throughput, peak working set, memory release timing, and p50, p99 and maximum frame, step or block times. Use `--verify` builds separately to test object lifetimes, weak references and teardown, with `ARC_CHECK=1` and `ARC_LEAKS=1` as appropriate.

ARC removes tracing collection pauses, but a last release can perform substantial synchronous destruction and finalisation. Allocation, locks, OS scheduling and shared reference acquisition can also contribute latency. Hard real-time guarantees require a bounded execution design and separate evidence.

## When ArcSharp is the wrong choice

- You depend on the full .NET base class library, compiled NuGet packages, or unrestricted threading APIs. ArcSharp supports parallel worker-pool tasks and compiles a defined C# 12 subset with its own small core library.
- Your object graphs rely heavily on reference cycles that cannot be broken with `WeakReference<T>`.
- You need peak single-threaded throughput on allocation-churn workloads and can tolerate GC pauses. In the [M12 closeout benchmarks](/verification#comparing-with-the-net-garbage-collector), ArcSharp uses less peak working set and has no tracing collection pauses, while .NET finishes the churn workload faster in wall time.
- Native AOT or the full .NET runtime already meets your needs.

## Next steps

- [Getting started](/getting-started) to install the toolchain and run your first native program
- [Memory model](/memory-model) for the exact ARC and finalisation contract
- [Verification & benchmarks](/verification) for measured numbers against the .NET GC
