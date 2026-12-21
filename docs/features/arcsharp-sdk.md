# ArcSharp SDK

This feature is step 1 of [M13, tooling](../roadmap.md#m13--tooling). An ArcSharp
project builds with `dotnet build` and runs with `dotnet run`, and each build
produces a native executable. The project file names the SDK in place of
`Microsoft.NET.Sdk`, and the SDK runs the compiler for you.

## Use it

A project file looks like this:

```xml
<Project Sdk="ArcSharp.Sdk/0.4.0">

  <PropertyGroup>
    <AssemblyName>hello</AssemblyName>
  </PropertyGroup>

</Project>
```

An installer sets `ARCSHARP_HOME` for SDK discovery. With a portable archive,
set `ARCSHARP_HOME` to the extracted directory or pass `ArcSharpCompilerPath`
explicitly. The explicit path points to `arcsharp.dll`:

```powershell
dotnet build -c Release -p:ArcSharpCompilerPath=C:\src\ArcSharp\bin\Release\net11.0\arcsharp.dll
dotnet run -p:ArcSharpCompilerPath=C:\src\ArcSharp\bin\Release\net11.0\arcsharp.dll
```

For released versions, follow [ArcSharp releases](releases.md). To test a local build, pack it from this repository
into a folder, and name that folder in a `nuget.config` beside the project:

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="arcsharp-local" value="C:\src\ArcSharp\artifacts\sdk" />
  </packageSources>
</configuration>
```

```powershell
dotnet pack sdk\ArcSharp.Sdk\ArcSharp.Sdk.csproj -c Release -o C:\src\ArcSharp\artifacts\sdk
```

The first `dotnet build` restores `ArcSharp.Sdk` from that folder. The NuGet
sources in this file are the only ones the SDK resolver uses, so `clear` stops
the build from reaching nuget.org.

## Properties

To include a library, add a [local project reference](local-source-references.md). Set `ArcSharpLibrary` to `true` in the referenced `Microsoft.NET.Sdk` project.

Set these in the project file or on the command line with `-p:`.

| Property | Default | Meaning |
|---|---|---|
| `ArcSharpCompilerPath` | `arcsharp.dll` under `ARCSHARP_HOME` when set | The `arcsharp.dll` that runs the compiler |
| `ArcSharpClangPath` | `clang` | The `clang` executable that links the program |
| `ArcSharpRuntimePath` | `runtime/arc_runtime.c` in the package | The C runtime, passed as `--runtime` |
| `ArcSharpTarget` | From `RuntimeIdentifier` or the .NET host RID | The `--target` value |
| `ArcSharpVerify` | `true` in Debug, `false` otherwise | Passes `--verify` |
| `ArcSharpOptimization` | `0` in Debug, `2` in Release | The `-O` level |
| `ArcSharpBoundsChecks` | `true` | Passes `--no-bounds` when `false` |
| `TreatWarningsAsErrors` | `false` | Passes `-Werror` when `true` |

When `ArcSharpTarget` is unset, the SDK uses `RuntimeIdentifier` if supplied and falls back to the .NET host RID.

| Runtime identifier | `--target` |
|---|---|
| `win-x64` | `windows` |
| `linux-x64` | `linux-x64` |
| `linux-arm64` | `linux-arm64` |
| `osx-arm64` | `macos-arm64` |

Any other runtime identifier stops the build with an error that names the
properties to set.

## What a build does

By default the SDK includes `.cs` files under the application folder except
`bin/`, `obj/` and referenced library subdirectories. It collects library
sources separately and runs the compiler once with a response file, the
target, the runtime, and the options above. The compiler's diagnostics appear
in the build output with their file and line.

The compiler writes the executable and its intermediate object file to
`obj/<Configuration>/`. The build copies the executable, and on Windows the
PDB, to `bin/<Configuration>/`. `dotnet run` starts the copy in `bin/`.
An unchanged build reuses those outputs. See [Incremental SDK builds](incremental-builds.md).

Debug and Release differ in the same way as the verification harness. A Debug
program prints the `[arc]` accounting line to standard error, and a Release
program prints only its own output.

```text
Hello, ArcSharp SDK!
[arc] alloc=6 dead=6 freed=6 live=0
```

## Decisions

### The SDK runs the compiler's command line

The SDK starts the compiler as a child process and passes the options that
the command line already has. It does not repeat any compiler step, so the
build and the command line cannot disagree about what a program means. The
child process uses `DOTNET_HOST_PATH`, which the `dotnet` command sets, so the
same .NET host runs the build and the compiler.

### The compiler is not in the package

The compiler depends on the LLVM native library through LLVMSharp, and it is
built per platform. Shipping it inside the SDK package is a separate
distribution decision, so this step takes the compiler's location from the
project. The package contains the MSBuild files, the source collection task and the C runtime.

### The target framework is a placeholder

`dotnet run` runs only a project that names a runnable target framework. The
SDK sets `TargetFramework` to `net11.0` for that reason. ArcSharp does not use
the value, and the output is a native executable, not a .NET assembly.

### Build is the default target

MSBuild uses the first target in a file as the default target when the project
does not name one. `DefaultTargets` on an imported file is ignored. So the SDK
declares `Build` first in `Sdk.targets`, and `dotnet build` and `dotnet run`
both run the compile step.

### Restore reads the NuGet configuration

The SDK resolver takes its feeds from the NuGet configuration files and
ignores `-p:RestoreSources`. A project that uses a local feed therefore needs a
`nuget.config` beside it, as shown above.

### Forward slashes in paths

The SDK writes paths with forward slashes. The compile step runs through a
shell on Linux and macOS, and a backslash there would be read as an escape.
Windows accepts both forms.

## Limits

- The SDK reads evaluated library items. It does not run library build targets to generate source.
- SDK projects use ArcSharp's compiler diagnostics. Install
  [ArcSharp.Analyzers](analyser-package.md) to get the shared rules in ordinary
  .NET projects and compatible editors.
- The SDK builds only executables. `OutputType` must be `Exe`.
- The local feed in the examples lets you test a development package independently
  of published versions.

## Verification

`tools\verify.ps1` has an `ArcSharp.Sdk` section. It packs the SDK into a
private feed and builds `samples/sdk/sdk_hello` through it. The section checks
the following:

- `dotnet pack` produces the package.
- `dotnet run` in Debug prints `Hello, ArcSharp SDK!` and the accounting line
  `[arc] alloc=6 dead=6 freed=6 live=0`.
- `dotnet run -c Release` prints the same output and no accounting line.
- A build without either discovery setting fails and names both settings.
- A build of `samples/negative/break.cs` fails and reports `CS0139`.
- Unchanged builds skip compilation. Changes to sources or options and missing
  outputs trigger compilation.

The results are recorded in [Verification](../verification.md).
