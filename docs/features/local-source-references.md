# Local source references

This implements [M14 step 6](../roadmap.md#m14--shared-source-libraries).
Use the [locally packed SDK](arcsharp-sdk.md#use-it) and a matching compiler
from this checkout. The SDK resolver needs the local feed in a
`nuget.config` beside the application or in a parent directory.

## Reference a library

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
build. Use [source packages](source-packages.md) to share code across repositories.

## Try the sample

From the repository root, build the [TextTools project](../../samples/libs/TextTools/TextTools.csproj)
with the ordinary .NET SDK and run the [native application](../../samples/sdk/source_app/source_app.csproj)
with your configured ArcSharp SDK.

```sh
dotnet build samples/libs/TextTools
dotnet run --project samples/sdk/source_app
```

The application calls `Labels.Format(21)`. The
[Numbers dependency](../../samples/libs/Numbers/Scale.cs) doubles the value.
The program prints `twice=42` and the Debug runtime reports
`[arc] alloc=3 dead=3 freed=3 live=0`.

## How the SDK collects source

The package includes an MSBuild task that uses the build host's MSBuild
assemblies. It evaluates referenced projects with the current configuration
and global properties. Reading the evaluated items preserves conditions,
linked files and exclusions that a directory scan would miss. A depth-first
walk visits sibling projects in ordinal path order. The task records a
project after its dependencies and keeps the first library owner of a
shared source path.

The SDK writes `obj/<Configuration>/<AssemblyName>.rsp` only when the
argument list changes. Passing one response file keeps long source lists
off the shell command line. The [incremental build](incremental-builds.md)
also tracks the source files and project files, so editing a dependency or
changing its source list can invalidate the executable.

Keep to the [library boundary rules](library-boundaries.md). For example,
a type declared in `System` by the transitive library produces
`ARC2018` with `[from Numbers]`. A library that builds on .NET can still
use APIs outside ArcSharp's supported subset.

## Verification

The harness packs the SDK into a private feed and copies the sample to a
path containing spaces. It builds the ordinary .NET library and checks the
native program's output and accounting. It compares response files and LLVM
IR before and after adding a second path to the same dependency, then
runs the same sources in a different order. Other checks cover unchanged
builds, file additions, removals and exclusions, a failing transitive edit,
missing opt-in and circular references.
