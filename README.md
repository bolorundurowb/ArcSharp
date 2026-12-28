<p align="center">
  <img src="docs/assets/logo.svg" alt="ArcSharp" width="420">
</p>

<p align="center">
  <strong>Compile C# to native executables with automatic reference counting.</strong><br>
  A proof-of-concept compiler for a subset of C# 12.
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-AGPL_v3-blue.svg" alt="Licence: AGPL v3"></a>
  <img src="https://img.shields.io/badge/status-proof_of_concept-orange.svg" alt="Status: proof of concept">
</p>

<p align="center">
    <a href="https://bolorundurowb.github.io/ArcSharp/">Documentation</a>
</p>

ArcSharp builds native executables for **Windows x64, Linux x64, Linux ARM64
and macOS ARM64**. It uses automatic reference counting (ARC) to reclaim
objects at their last strong release. This makes it possible to compare
deterministic destruction with the tracing garbage collector in .NET using
C# source that both compilers accept.

## Quick start

### Use ArcSharp in a project

1. Install the .NET 11 SDK, Clang and the native linker for your platform.
   macOS ARM64 also needs a native LLVM library. [Toolchain setup](docs/getting-started.md#before-you-begin)
2. Run the installer for your build machine or extract the entire portable
   compiler archive. [GitHub Releases](https://github.com/bolorundurowb/ArcSharp/releases)
3. Set your project SDK to `ArcSharp.Sdk/VERSION`, where `VERSION` is the
   compiler release number without the leading `v`. Enable nuget.org in
   your NuGet sources. The installer sets `ARCSHARP_HOME`. For a portable
   archive, set it to the extracted directory or point `ArcSharpCompilerPath`
   at the extracted `arcsharp.dll`. Use `dotnet build` to produce the native
   executable or `dotnet run` to build and launch it. [Release installation](docs/features/releases.md#install-a-release) · [SDK options](docs/features/arcsharp-sdk.md)

To check an ordinary .NET project for unsupported constructs and possible
strong reference cycles, install the matching `ArcSharp.Analyzers` package.
[Analyser guide](docs/features/analyser-package.md)

AI coding assistants can use the [ArcSharp agent skills](skills/README.md) for
application development, portability and ARC memory diagnostics.

### Try a sample from source

From the repository root on Windows x64, with the .NET 11 SDK, Clang and
Microsoft C++ Build Tools installed, build the compiler and run the
inheritance sample.

```powershell
dotnet build -c Release

dotnet bin/Release/net11.0/arcsharp.dll samples/inherit.cs -o $env:TEMP\inherit `
    --clang "C:/Program Files/LLVM/bin/clang.exe" `
    --runtime runtime/arc_runtime.c --verify --run
```

```text
25
sum=42
[arc] alloc=5 dead=5 freed=5 live=0
```

The `--verify` build prints ARC accounting to standard error. Here, `live=0`
means every allocated object reached its last strong release. Build with
`--verify` and run with `ARC_LEAKS=1` to report allocation stacks for surviving
objects. Native Windows builds include a PDB for source-level stepping.
[Verify build mode](docs/features/verify-build-mode.md) · [Debug information](docs/features/debug-information.md)

## What works

| Area | Supported examples |
|---|---|
| Types and members | Classes, interfaces, structs, generics, record classes, properties and indexers |
| Data and libraries | Arrays, nullable values, `decimal`, strings and formatting, generic collections and LINQ to objects |
| I/O and time | File and directory operations, UTF-8, streams, elapsed time, UTC timestamps and streaming JSON |
| Control flow | Exceptions, pattern matching, iterators, `using`, `async` and `await`, parallel `Task.Run`, `Task.Delay`, cancellation and task composition |
| Callbacks | Delegates, lambdas, local functions and non-virtual field-like events |
| Memory access | Spans, managed references, stack allocation and scoped pointers |

ArcSharp targets a defined C# 12 subset and a small core library. Reflection,
`dynamic` and unsafe code have limited support. Direct OS thread management, compiled .NET
library dependencies, custom event accessors and exception filters are outside
the current implementation. Check the supported constructs and known issues
before moving an existing project. [Language reference](docs/language-reference.md) · [Compatibility target](docs/roadmap.md#compatibility-target)

## How it works

Roslyn parses and binds the C# source against ArcSharp’s reference assembly.
ArcSharp lowers it to a bound tree and proves where references can be borrowed
or moved. LLVMSharp emits an object file with retain and release operations
where ownership requires them. Clang links the object file with the C runtime.
[Compiler architecture](docs/architecture.md)

Reclamation happens during execution at the last strong release. Finalisers
run at that point, derived class before base. `using` calls `Dispose()` when
control leaves the scope, including during exception unwinding. Strong cycles
can keep objects alive. The compiler warns about visible cycles with `ARC3100`,
and you can break a cycle with `WeakReference<T>`. [Memory model](docs/memory-model.md)

ARC spreads memory management work across the program through retain and
release operations. ArcSharp has no garbage collection pauses, and releasing
objects or running finalisers still takes time on the releasing thread. The
GC comparison measures elapsed time, peak memory and observed .NET GC pauses
on shared workloads. [Benchmark method and results](docs/features/gc-comparison.md#m12-closeout-medians-9-december-2026)

## Status

ArcSharp is a proof of concept. M13 tooling is complete, including
[incremental SDK builds](docs/features/incremental-builds.md) and the
[language server](docs/features/language-server.md).
[M14, shared source libraries](docs/roadmap.md#m14--shared-source-libraries),
is complete. [Two sample applications](docs/features/shared-library-sample.md) use the same libraries through project and package references.
[Local project references](docs/features/local-source-references.md) let an application compile C# files from ordinary .NET libraries that set `ArcSharpLibrary` to `true`.
The SDK also supports [NuGet source packages](docs/features/source-packages.md) through `PackageReference`. The compiler accepts
[response files and input origins](docs/cli-reference.md#response-files-and-origin-labels) and can [check a library without an entry point](docs/features/library-check.md).
[Library diagnostics](docs/features/library-diagnostics.md) identify the source project or package and support selective warning suppression.
[Source library boundaries](docs/features/library-boundaries.md) reserve `System` and its child namespaces for the core library in labelled inputs.
[M15, native library exports](docs/roadmap.md#m15--native-library-exports), is complete. The [C and .NET host samples](docs/features/native-shared-libraries.md#run-the-c-and-net-hosts) use the same native C ABI with explicit initialisation, shutdown and error statuses.
[M16](docs/roadmap.md#m16--extended-base-class-library) adds [process and console APIs](docs/features/process-and-console.md), [files and text](docs/features/files-and-text.md), and [time and JSON](docs/features/time-and-json.md).
[M17](docs/roadmap.md#m17--parallel-tasks-and-selective-atomic-reference-counting) adds [parallel tasks and selective atomic reference counting](docs/features/parallel-tasks.md).
[M18](docs/roadmap.md#m18--overlapping-asynchronous-io) adds monotonic timers, cancellation, task composition, [overlapped file operations](docs/features/async-files.md), asynchronous disposal, `CopyToAsync` and `File.*Async` helpers. [M19](docs/roadmap.md#m19--core-library-completeness-for-native-applications) adds numerics, text utilities, collection contracts, file utilities, typed JSON, synchronisation and a [data-transformation closeout](docs/features/data-transformation.md). M1–M19 are complete. [M20 — Networking](docs/roadmap.md#m20--networking) adds DNS, sockets, URI, TLS and HTTP; see [Networking](docs/features/networking.md).
Native CI checks sample output, ARC accounting, diagnostics and
runtime failures across all four target platforms. [Roadmap](docs/roadmap.md) · [Verification results](docs/verification.md)

## Documentation

| Guide | What it covers |
|---|---|
| [Getting started](docs/getting-started.md) | Install the toolchain and run your first program |
| [Language reference](docs/language-reference.md) | Supported syntax, APIs and known issues |
| [Command-line reference](docs/cli-reference.md) | Compiler flags, outputs and exit codes |
| [Diagnostics](docs/diagnostics.md) | Compiler errors and warnings |
| [Troubleshooting](docs/troubleshooting.md) | Build failures, crashes and leaks |
| [Documentation index](docs/README.md) | Feature guides and project internals |

Contributors can find the repository map, build commands and compiler
invariants in [AGENTS.md](AGENTS.md).

## About this project

ArcSharp is an AI-led personal exploration of alternative C# runtime models
beyond Native AOT, driven by curiosity about which compilers and memory
management strategies the ecosystem could support.

## Licence

ArcSharp is licensed under the [GNU Affero General Public License v3.0](LICENSE).
