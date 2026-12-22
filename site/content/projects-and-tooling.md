---
title: Projects and tooling
description: Use ArcSharp.Sdk for dotnet build and dotnet run, configure MSBuild properties, enable incremental builds, and add ArcSharp.Analyzers to ordinary .NET projects.
---

# Projects and tooling

Once you have run your first single-file program, `ArcSharp.Sdk` and `ArcSharp.Analyzers` let you work with ArcSharp using standard `.csproj` files and `dotnet` commands.

## Using `ArcSharp.Sdk`

`ArcSharp.Sdk` replaces `Microsoft.NET.Sdk` in your `.csproj` file so that `dotnet build` produces a native executable and `dotnet run` builds and launches it.

```xml app.csproj
<Project Sdk="ArcSharp.Sdk/0.4.0">

  <PropertyGroup>
    <AssemblyName>app</AssemblyName>
    <ArcSharpCompilerPath>C:\tools\arcsharp\arcsharp.dll</ArcSharpCompilerPath>
  </PropertyGroup>

</Project>
```

You can set `ArcSharpCompilerPath` in the project file, in a `Directory.Build.props` file, or on the command line:

```powershell Build and run with the SDK
dotnet build -c Release -p:ArcSharpCompilerPath=C:\tools\arcsharp\arcsharp.dll
dotnet run -p:ArcSharpCompilerPath=C:\tools\arcsharp\arcsharp.dll
```

Every `.cs` file under the project directory (excluding `bin/` and `obj/`) is automatically passed to the compiler as part of one program.

### Debug vs Release builds

- **Debug** (`dotnet build` / `dotnet run`): passes `--verify` and `-O0`. The executable prints the `[arc]` accounting line to standard error and supports `ARC_LEAKS=1`, `ARC_CHECK=1`, and `ARC_STATS=1`.
- **Release** (`dotnet build -c Release` / `dotnet run -c Release`): omits `--verify` and passes `-O2`. The executable prints only your program's own output and compiles out all verification overhead.

### MSBuild properties

Set any of these in `<PropertyGroup>` or on the command line with `-p:`:

| Property | Default | Meaning |
|---|---|---|
| `ArcSharpCompilerPath` | *(required)* | Path to `arcsharp.dll` from an extracted release archive or local build |
| `ArcSharpClangPath` | `clang` | Path to the `clang` executable used to compile the runtime and link |
| `ArcSharpRuntimePath` | Bundled `runtime/arc_runtime.c` | C runtime source passed to `--runtime` |
| `ArcSharpTarget` | Derived from `RuntimeIdentifier` or host RID | Compiler `--target` value (`windows`, `linux-x64`, `linux-arm64`, or `macos-arm64`) |
| `ArcSharpVerify` | `true` in Debug, `false` in Release | Passes `--verify` to enable accounting, checking mode, and leak reports |
| `ArcSharpOptimization` | `0` in Debug, `2` in Release | LLVM optimisation level (`-O0` to `-O3`) |
| `ArcSharpBoundsChecks` | `true` | Passes `--no-bounds` when set to `false` |
| `TreatWarningsAsErrors` | `false` | Passes `-Werror` when set to `true` |

When `ArcSharpTarget` is unset, the SDK maps `RuntimeIdentifier` (or the current .NET host RID):

| Runtime identifier | `--target` |
|---|---|
| `win-x64` | `windows` |
| `linux-x64` | `linux-x64` |
| `linux-arm64` | `linux-arm64` |
| `osx-arm64` | `macos-arm64` |

### Incremental builds

`ArcSharp.Sdk` writes the native object and executable to `obj/<Configuration>/` and copies the executable (and `.pdb` on Windows) to `bin/<Configuration>/`.

If none of the `.cs` inputs, compiler path, runtime path, or build options have changed since the last build—and the outputs in `bin/` still exist—MSBuild skips invoking the compiler and reuses the existing binary. Editing, adding, or removing any `.cs` file, changing a build property, or deleting the executable (or PDB on Windows) triggers a fresh compile.

### Current SDK limits

- `OutputType` must be `Exe` (the SDK builds native executables, not compiled libraries).
- The SDK reads evaluated `Compile` items from referenced libraries. It does not run source generation targets.

### Testing a locally packed SDK

If you are developing against a local clone of ArcSharp, pack the SDK into a local folder and reference it through a `nuget.config` beside your project:

```powershell Pack local SDK
dotnet pack sdk\ArcSharp.Sdk\ArcSharp.Sdk.csproj -c Release -o C:\src\ArcSharp\artifacts\sdk
```

```xml nuget.config
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="arcsharp-local" value="C:\src\ArcSharp\artifacts\sdk" />
  </packageSources>
</configuration>
```

---

## Using `ArcSharp.Analyzers` in ordinary .NET projects

If you are authoring or migrating C# code in a standard `Microsoft.NET.Sdk` project (for example, to get IDE feedback in Visual Studio, Rider, or VS Code before compiling with ArcSharp), install `ArcSharp.Analyzers` at the version matching your compiler release:

```xml Ordinary .NET project
<ItemGroup>
  <PackageReference Include="ArcSharp.Analyzers" Version="0.4.0" PrivateAssets="all" />
</ItemGroup>
```

Roslyn runs the analyser during ordinary `dotnet build` runs and inside editors (requires Roslyn 4.8 or newer). It shares the `ARC3xxx` diagnostic catalogue with the compiler so the two tools stay in sync:

- **`ARC3001` (Error):** Flags constructs that ArcSharp does not support.
- **`ARC3100` (Warning):** Flags potential strong reference cycles in declared field types and event/lambda captures.
- **`ARC3200` (Info):** Explains `GC.Collect()` and `GC.WaitForPendingFinalizers()` calls that are no-ops under ArcSharp.

`ArcSharp.Analyzers` adds no runtime dependency to your project.

---

## Language server

`arcsharp-ls` provides diagnostics, hover, completion, go-to-definition and
document symbols. It evaluates the source files for each project separately
and updates diagnostics in affected open files when you edit a dependency.

[Build and configure the language server](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/features/language-server.md).

---

## Multi-file programs and sharing code

ArcSharp does not load compiled `.dll` assemblies—all code in a program is compiled together so the compiler has full ownership and lifetime visibility.

- **With `ArcSharp.Sdk`:** Place application files under the project folder and use [local source references](#local-source-references) for libraries.
- **With the CLI:** Pass multiple source files on the command line:

```powershell Multi-file CLI compilation
dotnet bin/Release/net11.0/arcsharp.dll samples/mf_main.cs samples/mf_lib.cs `
    -o $env:TEMP\multifile --clang "C:/Program Files/LLVM/bin/clang.exe" `
    --runtime runtime/arc_runtime.c --verify --run
```

Namespaces are part of a type's identity, and `using` directives work across files.

## Local source references

Keep the library on `Microsoft.NET.Sdk` so you can also build it with
`dotnet build` and test it on .NET. Set `ArcSharpLibrary` in every
library project that supplies source.

```xml
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFramework>net11.0</TargetFramework>
        <ArcSharpLibrary>true</ArcSharpLibrary>
    </PropertyGroup>
</Project>
```

In the `ArcSharp.Sdk` application, add a reference relative to the
application project. For example, the sample application references
`TextTools`, which in turn references `Numbers`.

```xml
<ItemGroup>
    <ProjectReference Include="../../libs/TextTools/TextTools.csproj" />
</ItemGroup>
```

Run `dotnet run` in the application directory. The SDK gathers the
evaluated `Compile` items from each project. It passes application files
first, followed by dependencies before their dependants, with paths in
ordinal order within each group. A shared dependency appears once.
Each library's project file name without the extension becomes its
`--origin` label. The compiler sees one program and can analyse ownership
across the whole graph. All inputs share access to `internal` members.

Use separate project folders. The SDK excludes referenced project
subdirectories from the application's default source list. Only files
selected by the library's `Compile` items enter through that reference.
Build targets that generate sources are not run. Circular project
references and projects without `ArcSharpLibrary` set to `true` fail the
build. Use [source packages](#nuget-source-packages) to share code across repositories.

The SDK writes `obj/<Configuration>/<AssemblyName>.rsp` when the input list
changes. Inspect this file to check origin labels and source order.
Incremental builds track transitive files, project files and this list.
See [source library boundaries](/language-reference#source-library-boundaries)
for namespace and visibility rules.

## NuGet source packages

Pack C# files under `contentFiles/cs/any/` with `BuildAction="Compile"`,
set `IncludeBuildOutput` to `false` and add the `arcsharp-source` package
tag. For a dependency on another source package, set
`PrivateAssets="analyzers;build"` so its source files reach consumers.

Add a `PackageReference` in the application. The SDK puts dependencies
before their dependants, even through a metapackage that only declares
dependencies. Each source package appears once with its ID and version.
Assembly-only libraries and untagged C# compile content fail the build.
Analyser and build-only packages stay out of the compiler input list.

Set `RestorePackagesWithLockFile` to `true`, run `dotnet restore` and commit
`packages.lock.json`. In CI, run `dotnet restore --locked-mode` before
`dotnet build --no-restore`. A changed dependency fails locked restore.
If the assets file is missing, restore before building.

---

## Releases and portable archives

Each tagged release on [GitHub Releases](https://github.com/bolorundurowb/ArcSharp/releases) publishes the SDK, the analyser package, and four tested platform compiler ZIPs under one matching version:

- `ArcSharp.Sdk` and `ArcSharp.Analyzers` on NuGet.org
- Portable compiler archives for `win-x64`, `linux-x64`, `linux-arm64`, and `osx-arm64`

Keep all files from an extracted compiler archive together (`arcsharp.dll`, `ArcSharp.References.dll`, the native LLVM library, and the `runtime/` folder). When using the CLI directly from an extracted archive, pass `--runtime <archive-dir>/runtime/arc_runtime.c`.

## Next steps

- [Language reference](/language-reference) for the complete supported C# 12 subset
- [Memory model](/memory-model) to understand object lifetimes, finalisers, and cycles
- [Command-line reference](/cli-reference) for all compiler flags

## Native shared libraries

Use `--library` or set `OutputType=Library` in an ArcSharp SDK project to build
a native `.dll`, `.so` or `.dylib`. Mark a static method with
`[UnmanagedCallersOnly(EntryPoint = "name")]` to expose it through the platform
C ABI. Exported methods support fixed-width integer and floating-point
parameters and results. The compiler writes the C declarations to
`<base>.h`.

Call `arc_library_init()`, the exports and `arc_library_shutdown()` on one
native thread, in that order. Static state persists across calls. Shutdown
releases library-owned references before the host unloads the library. Each
loaded instance has one lifecycle.

| Status | Meaning |
|---|---|
| `0` | Success |
| `1` | An ArcSharp exception escaped. The wrapper clears it so the next call can proceed. Side effects already performed persist |
| `2` | Invalid lifecycle state |
| `3` | An entry point is already running |
| `4` | The caller is on a different native thread |
| `5` | The result pointer is null |

Every entry point returns a 32-bit status. A C# method with a result takes
an additional trailing pointer to valid, aligned result storage, written
only on success. In .NET, use `DllImport` with `CallingConvention.Cdecl`, return
`int` for the status and pass the result by reference. Fatal runtime failures,
such as allocation failure or finaliser resurrection, terminate the host.

From the repository root on Windows x64, build one sample library and run
both hosts.

```powershell
dotnet build -c Release
$work = Join-Path ([IO.Path]::GetTempPath()) "arcsharp-native-sample"
New-Item -ItemType Directory -Force -Path $work | Out-Null
$clang = "C:/Program Files/LLVM/bin/clang.exe"
dotnet bin/Release/net11.0/arcsharp.dll samples/native_lib.cs --library --verify `
  --target windows --clang $clang --runtime runtime/arc_runtime.c -o "$work/native_lib_cli"
& $clang samples/native_lib_host.c "-I$work" "$work/native_lib_cli.lib" -o "$work/native_lib_host.exe"
& "$work/native_lib_host.exe"
dotnet run --project samples/native_lib_dotnet_host.csproj --artifacts-path "$work/dotnet" -- "$work/native_lib_cli.dll"
```

Both hosts print `sum=42 mixed=65110 fma=11.5 acc=12`. The
[native library guide](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/features/native-shared-libraries.md#run-the-c-and-net-hosts)
also gives the Linux and macOS commands.

## Shared library sample

The repository includes two applications that call `Labels.Format(21)`.
The first uses a project reference to TextTools. The second references
`Sample.TextTools` and `ArcSharp.Analyzers` through NuGet. Both receive
Numbers transitively and compile the same C# library files.

Run `pwsh -NoProfile -File tools/verify.ps1` from the repository root.
The harness builds a local feed, packs TextTools with
`-p:UseSourcePackages=true` and compares the two applications. Each prints
`twice=42` and reports `alloc=3 dead=3 freed=3 live=0` in Debug.

## AI coding assistants

ArcSharp provides [Agent Skills](https://github.com/bolorundurowb/ArcSharp/tree/master/skills) for building and porting applications, understanding reference lifetimes, and investigating ARC diagnostics. Both ArcSharp.Sdk and ArcSharp.Analyzers include the skills in their `skills/` package directory from version 0.4.1. After restore, use `dotnet nuget locals global-packages --list` to locate the package cache, then copy the individual skill directories from the matching package version into your assistant’s supported skills directory (such as `.agents/skills/`). You can also install them from the matching repository tag.
