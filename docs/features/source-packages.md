# Source packages

This implements [M14 step 7](../roadmap.md#m14--shared-source-libraries).
ArcSharp libraries can be packed as NuGet source packages and consumed through
ordinary `PackageReference` items in `ArcSharp.Sdk` projects.

## Pack a source library

A source library stays on `Microsoft.NET.Sdk` so it can be built and tested
with the ordinary .NET toolchain. Add the `arcsharp-source` package tag,
disable compiled build output in the package, and pack its C# files under
`contentFiles/cs/any/` with `BuildAction="Compile"`.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <ArcSharpLibrary>true</ArcSharpLibrary>
    <PackageId>Sample.Numbers</PackageId>
    <Version>1.0.0</Version>
    <PackageTags>arcsharp-source</PackageTags>
    <IncludeBuildOutput>false</IncludeBuildOutput>
    <NoWarn>$(NoWarn);NU5128</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <Content Include="Scale.cs" Pack="true" PackagePath="contentFiles/cs/any/Scale.cs" BuildAction="Compile" />
  </ItemGroup>
</Project>
```

When a source library depends on another source package, set
`PrivateAssets="analyzers;build"` on that `PackageReference` so its
`contentFiles` flow to consumers.

```xml
<ItemGroup>
  <PackageReference Include="Sample.Numbers" Version="1.0.0" PrivateAssets="analyzers;build" />
  <Content Include="Labels.cs" Pack="true" PackagePath="contentFiles/cs/any/Labels.cs" BuildAction="Compile" />
</ItemGroup>
```

Run `dotnet pack` to produce the `.nupkg` files. The [shared library sample](shared-library-sample.md) packs both dependencies into a local feed.

## Consume source packages

In an `ArcSharp.Sdk` application, reference the package with `PackageReference`.
Enable `RestorePackagesWithLockFile` to generate `packages.lock.json` and
restore in locked mode (`dotnet restore --locked-mode`) in CI so NuGet verifies
package hashes. Commit `packages.lock.json` with the application. A changed
reference requires an intentional lock file update. A build with
`--no-restore` and package references requires `obj/project.assets.json`
even if the application never uses a type from the package.

```xml
<Project Sdk="ArcSharp.Sdk/0.3.1">
  <PropertyGroup>
    <RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Sample.TextTools" Version="1.0.0" />
    <PackageReference Include="ArcSharp.Analyzers" Version="0.3.1" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

## How the SDK resolves and validates packages

`ArcSharp.Sdk` imports `NuGet.targets` and the generated
`obj/<Project>.csproj.nuget.g.props` and `.nuget.g.targets` files so `dotnet restore`,
`dotnet build`, and `dotnet run` resolve `PackageReference` graphs and lock
files using standard NuGet behaviour.

During `ArcSharpPrepareCompile`, `CollectSources` inspects `obj/project.assets.json`
and the resolved `Compile` items:

- Direct and transitive source packages are ordered topologically
  (dependencies before dependants, ordinal order for siblings) and passed once
  each with `--origin <PackageId>/<PackageVersion>`.
- A package that supplies C# `Compile` content without the `arcsharp-source`
  tag in its `.nuspec` fails the build.
- A package that supplies compiled `compile` or `runtime` assembly assets and
  no ArcSharp source fails the build.
- Analyser and build-only packages (such as `ArcSharp.Analyzers`) remain
  available to MSBuild and are excluded from ArcSharp's compiler input list.

## Verification

`tools/verify.ps1` packs `Sample.Numbers`, `Sample.TextTools` (with a
transitive dependency on `Sample.Numbers`), and `ArcSharp.Analyzers` into a
local folder feed and checks:

- Building and running an `ArcSharp.Sdk` application that references only
  `Sample.TextTools` and `ArcSharp.Analyzers` (`twice=42`, `live=0`).
- Deterministic response-file order (`Program.cs`, `Sample.Numbers/1.0.0`,
  `Sample.TextTools/1.0.0`) with the analyser excluded.
- Lock-file generation and `dotnet restore --locked-mode`.
- A changed dependency fails locked restore with `NU1004`.
- Dependency order through a metapackage. The SDK traverses its dependencies
  but emits no origin for the metapackage because it contributes no files.
- A fresh build with package references and `--no-restore` asks for a restore.
- Rejection of an untagged C# `contentFiles` package.
- Rejection of an assembly-only compiled library package.
