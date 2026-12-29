---
layout: home
title: C# with automatic reference counting
description: Compile a subset of C# 12 to native executables with deterministic reference counting and LLVM.

hero:
  name: ArcSharp
  text: Native C# with deterministic lifetimes
  tagline: Compile ordinary C# source to native executables with automatic reference counting. Explore an alternative to tracing garbage collection.
  image:
    src: /logo-mark.svg
    alt: ArcSharp logo
  actions:
    - theme: brand
      text: Get started
      link: /getting-started
    - theme: alt
      text: Explore the memory model
      link: /memory-model
    - theme: alt
      text: Download a release
      link: https://github.com/bolorundurowb/ArcSharp/releases

features:
  - title: Familiar C# source
    details: A subset of C# 12, including classes, generics, LINQ, async methods and a growing core library.
    link: /language-reference
    linkText: Check compatibility
  - title: Predictable object lifetimes
    details: Objects are reclaimed at their last strong release. Finalisers run synchronously, and weak references can break cycles.
    link: /memory-model
    linkText: Understand ownership
  - title: Native executables
    details: Roslyn and LLVM compile for Windows x64, Linux x64 and ARM64, and macOS ARM64.
    link: /architecture
    linkText: Explore the pipeline
  - title: Everyday .NET tooling
    details: Build and run using the MSBuild SDK, check compatibility using the analyser, and share C# source libraries.
    link: /projects-and-tooling
    linkText: Set up a project
  - title: Inspect the runtime
    details: Verify reference counts, investigate leaks and compare native workloads with the .NET garbage collector.
    link: /verification
    linkText: View results
  - title: Explore the core library
    details: Work with text, collections, files, JSON, synchronisation, DNS, sockets, TLS and HTTP within the supported API subset.
    link: /core-library
    linkText: Browse supported APIs
---

<div class="arc-home vp-doc">

## Try ArcSharp

Install the prerequisites and a compiler release, then configure your project to use `ArcSharp.Sdk`. Use the release version without the leading `v`.

<div class="arc-home-example">
<div>

```xml hello.csproj
<Project Sdk="ArcSharp.Sdk/VERSION">
  <PropertyGroup>
    <AssemblyName>hello</AssemblyName>
  </PropertyGroup>
</Project>
```

</div>
<div>

```csharp Program.cs
using System;

class Program
{
    static void Main()
    {
        Console.WriteLine("Hello, ArcSharp!");
    }
}
```

</div>
</div>

```sh
dotnet run
```

[Follow the complete installation guide](/getting-started) or [build the compiler from source](/getting-started#option-2-build-from-source-and-use-the-cli).

> [!IMPORTANT]
> ArcSharp is a proof of concept. Its core library and language support are limited to a defined subset. Strong reference cycles can leak. Read the [compatibility limits](/language-reference) and [memory model](/memory-model) before porting a project.

## What to build with ArcSharp

Explore native engine components with shared object graphs and predictable reclamation. The current compiler supports projects such as CPU renderers, headless physics simulators, offline audio synthesis engines and native libraries with scalar C ABI exports.

[Explore project ideas, supported APIs and trade-offs](/why-arcsharp#what-to-build-with-arcsharp).

## How C# becomes native code

<Pipeline />

## Find your way around

<div class="arc-home-links">

- [Why ArcSharp?](/why-arcsharp) — Design goals and trade-offs
- [Command-line reference](/cli-reference) — Compiler flags and outputs
- [Delegates, events and async](/delegates-and-async) — Callbacks and concurrency
- [Spans, pointers and dynamic](/low-level-and-interop) — Low-level features
- [Diagnostics](/diagnostics) — Errors and warnings
- [Troubleshooting](/troubleshooting) — Build failures and runtime issues
- [Roadmap](/roadmap) — Completed milestones and future priorities
- [Implementation notes](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/README.md) — Detailed feature guides

</div>
</div>
