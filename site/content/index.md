---
title: Overview
description: ArcSharp compiles a subset of C# 12 to native executables with automatic reference counting and an LLVM backend.
---

# ArcSharp

ArcSharp compiles a subset of C# 12 to native executables for **Windows x64, Linux x64, Linux ARM64 and macOS ARM64**. It is a separate runtime with its own memory contract, not a garbage collector dropped into the CLR. Every heap object carries a reference count and is destroyed synchronously when its last strong reference is released. There are no collection pauses and no background collector threads.

<Pipeline />

The source you write is ordinary C#. It also builds with `dotnet build`, so you can compare deterministic reference counting side by side with the .NET garbage collector on the same code.

> [!WARNING]
> ArcSharp is a proof of concept. Review the [Language reference](/language-reference) and [Memory model](/memory-model) before moving an existing codebase.

## What works today

| Area | Supported examples |
|---|---|
| **Types and members** | Classes, interfaces, structs, generics (with variance, constraints, and `static abstract` members), record classes, enums, properties, indexers, and operator overloads |
| **Data and libraries** | Arrays, nullable values, `decimal`, UTF-16 strings and formatting, `StringBuilder`, generic collections (`List<T>`, `Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>`, `Stack<T>`), iterators, and LINQ to objects |
| **I/O and time** | Files, directories, UTF-8 streams, clocks and streaming JSON |
| **Control flow** | `try`/`catch`/`finally`, pattern matching, `using`/`IDisposable`, deterministic `~T()` finalisers, and `async`/`await` and parallel `Task.Run` with `IAsyncDisposable` |
| **Callbacks** | Single and multicast delegates, lambdas, nested closures, local functions, and non-virtual field-like events |
| **Low-level and interop** | `Span<T>`, `ReadOnlySpan<T>`, `Memory<T>`, managed references, `stackalloc`, scoped `unsafe` pointers and `fixed`, limited reflection, and limited `dynamic` |
| **Tooling** | `ArcSharp.Sdk` (`dotnet build` / `dotnet run` with incremental builds), `ArcSharp.Analyzers` for ordinary .NET builds, `--verify` accounting, leak reports, and Windows PDB debug info |

## Quick try-it

If you want to use ArcSharp in a project right away, install a release archive and set `<Project Sdk="ArcSharp.Sdk/0.4.0">` as described in [Getting started](/getting-started) and [Projects and tooling](/projects-and-tooling).

To try a sample directly from a clone of the repository on Windows x64:

```powershell Compile and run from source
dotnet build -c Release

dotnet bin/Release/net11.0/arcsharp.dll samples/inherit.cs -o $env:TEMP\inherit `
    --clang "C:/Program Files/LLVM/bin/clang.exe" `
    --runtime runtime/arc_runtime.c --verify --run
```

```arc-output Program output and ARC accounting
25
sum=42
[arc] alloc=5 dead=5 freed=5 live=0
```

The `--verify` flag compiles accounting and runtime checks into the executable. `live=0` confirms that every allocated object reached its last strong release. Release builds (without `--verify`) omit the `[arc]` line and print only your program's output.

## How lifetimes work

Objects die when their last strong reference is released, not when a variable leaves lexical scope. Finalisers (`~T()`) run synchronously on the releasing thread, derived class before base. Strong reference cycles are warned about at compile time (`ARC3100`) and leak if left intact; `System.WeakReference<T>` breaks them. See the [Memory model](/memory-model) for the full contract.

## Documentation map

The guides are ordered from simple, everyday usage to advanced features and compiler internals.

| Guide | What it covers |
|---|---|
| [Why ArcSharp](/why-arcsharp) | Design trade-offs and comparison with .NET, Native AOT, zero-allocation C#, and bflat/Burst |
| [Getting started](/getting-started) | Prerequisites for all four platforms, using a release or building from source, and running your first program |
| [Projects and tooling](/projects-and-tooling) | `ArcSharp.Sdk`, MSBuild properties, incremental builds, `ArcSharp.Analyzers`, multi-file projects, and the language server |
| [Language reference](/language-reference) | The supported C# 12 subset, unsupported constructs, and differences from .NET |
| [Memory model](/memory-model) | Strong and weak references, deterministic finalisation, breaking cycles, and finding leaks |
| [Core library and LINQ](/core-library) | Strings, formatting, `decimal`, generic collections, iterators, LINQ, and anonymous types |
| [Delegates, events and async](/delegates-and-async) | Delegates, closures, local functions, field-like events, and `async`/`await` and parallel `Task.Run` |
| [Spans, pointers and dynamic](/low-level-and-interop) | Managed references, `Span<T>`, `Memory<T>`, scoped `unsafe` pointers, limited reflection, and `dynamic` |
| [Command-line reference](/cli-reference) | Every compiler option, verify vs release builds, environment variables, and exit codes |
| [Diagnostics](/diagnostics) | Roslyn `CS` errors, ArcSharp `ARC2xxx` and `ARC3xxx` codes, and Clang errors |
| [Troubleshooting](/troubleshooting) | Fixing build failures, exit code 70, leaks, and native debugging with PDBs |
| [Architecture](/architecture) | Compiler pipeline, object header and `TypeInfo` layout, ARC rules, and the lifetime pass |
| [Verification & benchmarks](/verification) | The test harness, 4-platform native CI matrix, and .NET GC comparison medians |
| [Roadmap](/roadmap) | Settled decisions, compatibility target, completed milestones (M1–M17), M18 in progress, planned M19–M20 and future priorities |
