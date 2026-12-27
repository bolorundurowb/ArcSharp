# ArcSharp analyser package

Add `ArcSharp.Analyzers` to a C# project and use the version that matches your
ArcSharp compiler release. Keep the reference private when packing your own
library.

```xml
<PackageReference Include="ArcSharp.Analyzers" Version="0.4.0" PrivateAssets="all" />
```

Roslyn runs the analyser during ordinary builds and in compatible editors.
`ARC3001` reports unsupported constructs as errors, `ARC3100` warns about
possible strong reference cycles, and `ARC3200` explains GC calls that have
no effect under ArcSharp. The package requires a Roslyn 4.8 or newer host.

The analyser builds its Roslyn descriptors from the rule metadata in
`ArcSharp.Diagnostics`, which also supplies the compiler's diagnostic IDs
and shared messages. NuGet installs both assemblies under
`analyzers/dotnet/cs`. They load together inside Roslyn and add no runtime
dependency to the consuming project.

## Pack and publish

From the repository root, build a local package with the following command.

```powershell
dotnet pack analyzers/ArcSharp.Analyzers -c Release -o ./artifacts/analyser
```

To try it locally, add the package from that directory to a C# project.
Build code that declares a class with a strong field of its own type and uses
an unsupported construct such as a `goto` statement. Check the build for both
`ARC3100` and `ARC3001`, and check that Roslyn reports no analyser load failures.

The SDK, compiler and analyser ship together. See [ArcSharp releases](releases.md) for installation, tagging and publication.

## Install agent skills

This package includes two [Agent Skills](https://agentskills.io/) for AI
coding assistants. `arcsharp-build` covers application development, porting,
and build diagnostics. `arcsharp-memory` covers ownership, cycles, and ARC
verification.

After restoring your project, locate the package cache with
`dotnet nuget locals global-packages --list` (or use the package directory in
your project's restore configuration). Open the package's version directory
under `arcsharp.analyzers` and copy the two directories from its `skills/` folder
into your assistant's supported skills location. For example, for a project
using `.agents/skills/`, from its root in PowerShell:

```powershell
$package = '<global-packages>/arcsharp.analyzers/<version>'
New-Item -ItemType Directory -Force .agents/skills | Out-Null
Copy-Item -Recurse -Force "$package/skills/arcsharp-build" .agents/skills/
Copy-Item -Recurse -Force "$package/skills/arcsharp-memory" .agents/skills/
```

Replace the placeholders with the actual cache path and restored package
version. The skills are also available from the matching
[repository release](https://github.com/bolorundurowb/ArcSharp/releases).
For assistants without skill discovery, provide the relevant `SKILL.md` as
context. Repeat the copy when upgrading to refresh the guidance.
