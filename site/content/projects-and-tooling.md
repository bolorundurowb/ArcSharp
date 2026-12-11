---
title: Projects and tooling
description: Use ArcSharp.Sdk for dotnet build and dotnet run, configure MSBuild properties, enable incremental builds, and add ArcSharp.Analyzers to ordinary .NET projects.
---

# Projects and tooling

Once you have run your first single-file program, `ArcSharp.Sdk` and `ArcSharp.Analyzers` let you work with ArcSharp using standard `.csproj` files and `dotnet` commands.

## Using `ArcSharp.Sdk`

`ArcSharp.Sdk` replaces `Microsoft.NET.Sdk` in your `.csproj` file so that `dotnet build` produces a native executable and `dotnet run` builds and launches it.

```xml app.csproj
<Project Sdk="ArcSharp.Sdk/0.3.1">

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
- The SDK passes every `.cs` file on the compiler command line. Very large projects on Windows can hit the 32,000-character command-line limit until response files arrive in [M14](/roadmap#milestone-status).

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
  <PackageReference Include="ArcSharp.Analyzers" Version="0.3.1" PrivateAssets="all" />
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

- **With `ArcSharp.Sdk`:** Place multiple `.cs` files anywhere under the project folder. All of them are merged into one compilation.
- **With the CLI:** Pass multiple source files on the command line:

```powershell Multi-file CLI compilation
dotnet bin/Release/net11.0/arcsharp.dll samples/mf_main.cs samples/mf_lib.cs `
    -o $env:TEMP\multifile --clang "C:/Program Files/LLVM/bin/clang.exe" `
    --runtime runtime/arc_runtime.c --verify --run
```

Namespaces are part of a type's identity, and `using` directives work across files.

::: info Planned
Sharing reusable source libraries via `ProjectReference` and source-only NuGet `PackageReference`s (with `@response` files and `--check` mode) is planned for [M14](/roadmap#milestone-status). Until then, share code by passing source files together or vendoring them in your project.
:::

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
