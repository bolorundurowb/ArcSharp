<p align="center">
  <img src="docs/assets/logo.svg" alt="ArcSharp" width="380">
</p>

<p align="center">
  <strong>C# to native executables with automatic reference counting (ARC).</strong><br>
  An experimental compiler and runtime for a subset of C# 12.
</p>

<p align="center">
  <a href="https://bolorundurowb.github.io/ArcSharp/"><strong>Documentation</strong></a> ·
  <a href="https://bolorundurowb.github.io/ArcSharp/getting-started">Getting started</a> ·
  <a href="https://github.com/bolorundurowb/ArcSharp/releases">Download</a>
</p>

ArcSharp uses Roslyn and LLVM to compile ordinary C# source into native code.
Objects are destroyed at their last strong release, with deterministic
finalisation and no tracing garbage collector.

- **Platforms:** Windows x64, Linux x64/ARM64 and macOS ARM64.
- **Language:** Classes, structs, generics, delegates, LINQ, async/await and a subset of the .NET APIs.
- **Tooling:** MSBuild SDK, Roslyn analyser, native debug information and ARC diagnostics.

ArcSharp is a proof of concept. Check the [language reference](https://bolorundurowb.github.io/ArcSharp/language-reference)
and [memory model](https://bolorundurowb.github.io/ArcSharp/memory-model)
before porting existing code. Strong reference cycles can leak.

## What to build

ArcSharp is suited to experimenting with native engine components where C#
developers would otherwise consider C, C++ or Rust for control over object
lifetimes and collection latency.

- **Software rendering and ray tracing** with shared scene assets and parallel CPU tiles.
- **Headless physics and collision simulation** with reusable numerical buffers and dynamically managed bodies.
- **Offline audio synthesis and mixing** with managed voice graphs and preallocated sample buffers.
- **Embeddable native engines** with scalar C ABI exports and ARC-managed internal objects.

These project ideas use the current compiler and core library subset. See
[What to build with ArcSharp](https://bolorundurowb.github.io/ArcSharp/why-arcsharp#what-to-build-with-arcsharp)
for implementation boundaries, trade-offs and suggested measurements.

## Quick start

1. Install the .NET 11 SDK, Clang and the native prerequisites for your
   [platform](https://bolorundurowb.github.io/ArcSharp/getting-started#prerequisites).
2. Install a [release](https://github.com/bolorundurowb/ArcSharp/releases) or
   extract the portable compiler and set `ARCSHARP_HOME` to its directory.
3. Create a project file named `hello.csproj`, replacing `VERSION` with the
   release number (without the leading `v`).

```xml
<Project Sdk="ArcSharp.Sdk/VERSION">
  <PropertyGroup>
    <AssemblyName>hello</AssemblyName>
  </PropertyGroup>
</Project>
```

Add `Program.cs`:

```csharp
using System;

class Program
{
    static void Main()
    {
        Console.WriteLine("Hello, ArcSharp!");
    }
}
```

With nuget.org enabled, run:

```sh
dotnet run
```

Debug builds include ARC accounting. Use `dotnet run -c Release` for an
optimised native executable without accounting output.

[Full installation guide](https://bolorundurowb.github.io/ArcSharp/getting-started) ·
[Build from source](https://bolorundurowb.github.io/ArcSharp/getting-started#option-2-build-from-source-and-use-the-cli)

## Explore the documentation

| Guide | What you will find |
|---|---|
| [Why ArcSharp?](https://bolorundurowb.github.io/ArcSharp/why-arcsharp) | Design goals and trade-offs |
| [Language reference](https://bolorundurowb.github.io/ArcSharp/language-reference) | Supported features, APIs and limits |
| [Memory model](https://bolorundurowb.github.io/ArcSharp/memory-model) | Ownership, finalisers, weak references and leaks |
| [Projects and tooling](https://bolorundurowb.github.io/ArcSharp/projects-and-tooling) | SDK, analyser, source libraries and native exports |
| [Verification and benchmarks](https://bolorundurowb.github.io/ArcSharp/verification) | Native test results and comparisons with .NET |

The [documentation site](https://bolorundurowb.github.io/ArcSharp/) also covers
the CLI, diagnostics, architecture and roadmap. Detailed implementation notes
are indexed in [docs/README.md](docs/README.md).

## Licence

[GNU Affero General Public License v3.0](LICENSE).
