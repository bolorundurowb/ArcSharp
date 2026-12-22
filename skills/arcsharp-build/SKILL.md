---
name: arcsharp-build
description: Create, build, port, or troubleshoot C# applications and source libraries targeting ArcSharp's native compiler and restricted C# 12 and core library surface. Use when choosing supported APIs, configuring ArcSharp.Sdk, or investigating compiler diagnostics.
---

# Build with ArcSharp

ArcSharp compiles C# source to native executables using LLVM and automatic reference counting. Identify the installed compiler release and match SDK and analyser versions to it. In an ArcSharp checkout, use the current documentation and samples. For an installed release, consult the corresponding tagged documentation at [ArcSharp releases](https://github.com/bolorundurowb/ArcSharp/releases).

## Choose supported source

- Consult the [language reference](https://bolorundurowb.github.io/ArcSharp/language-reference/) (docs/language-reference.md in the repository), including known issues, and the [core library reference](https://bolorundurowb.github.io/ArcSharp/core-library/) before introducing a construct or API. Check the installed version; the roadmap describes future work.
- Keep the source valid C# 12. Use an explicit class and static Main entry point; top-level statements are unsupported. For example, `class Program { static void Main() { System.Console.WriteLine("Hello"); } }`.
- The built-in library is a subset of .NET. Ordinary C# compilation or an analyser-only build cannot establish that ArcSharp supports an API.
- Common portability traps include collection initialisers, primitive boxing, custom event accessors, exception filters, async lambdas and direct OS threading. Check the documented async and parallel task subset before porting concurrency.
- Prefer a small equivalent supported construct when porting. Flag limitations that prevent preserving functionality.

## Build and run

Install the .NET 11 SDK, native Clang/linker toolchain and matching ArcSharp compiler distribution. Follow the [platform setup](https://bolorundurowb.github.io/ArcSharp/getting-started/), especially the native LLVM library requirements on macOS ARM64.

For an SDK application, use `<Project Sdk="ArcSharp.Sdk/VERSION">` with the actual release version. Set ARCSHARP_HOME to the compiler distribution or pass `-p:ArcSharpCompilerPath=PATH` to its arcsharp.dll. Run `dotnet build` and `dotnet run`. Debug builds enable verification by default; use `-p:ArcSharpVerify=true` to enable it in other configurations. The SDK selects the target from the host RID by default.

For direct CLI use, pass all relevant source files, runtime path, explicit native target (windows, linux-x64, linux-arm64, macos-arm64) and an output base in a temporary directory. The CLI defaults to Windows. For example, from an ArcSharp source checkout on ARM64 macOS:

```sh
dotnet build -c Release
dotnet bin/Release/net11.0/arcsharp.dll samples/inherit.cs -o "$TMPDIR/arcsharp-inherit" --target macos-arm64 --runtime runtime/arc_runtime.c --verify --run
```

Verify program output, exit code and [arc] accounting on stderr. Compiler progress also goes to stderr. Use --emit-llvm to inspect lowering when diagnosing unexpected behaviour. See the [CLI reference](https://bolorundurowb.github.io/ArcSharp/cli-reference/) for options.

## Libraries and diagnostics

- ArcSharp compiles application and library sources together. Use ProjectReference to Microsoft.NET.Sdk projects marked ArcSharpLibrary=true, or source NuGet packages tagged arcsharp-source with C# Compile content. Compiled .NET assembly dependencies are unsupported. Keep library types in a namespace you control and leave Main to the application.
- ArcSharp.Analyzers is useful in ordinary .NET projects. Use the same version as the compiler and PrivateAssets="all" in libraries. The compiler itself remains the final check.
- CS diagnostics come from Roslyn, ARC3001 indicates unsupported constructs, and ARC3100 warns about possible strong cycles. For the latter or unexpected memory behaviour, consult the ArcSharp memory model and arcsharp-memory skill if available.
- Read [Projects and tooling](https://bolorundurowb.github.io/ArcSharp/projects-and-tooling/) for SDK settings and source package rules, and [Diagnostics](https://bolorundurowb.github.io/ArcSharp/diagnostics/) for exact meanings.

Report what ran and the actual result. When the toolchain is unavailable, distinguish source review from native verification.
