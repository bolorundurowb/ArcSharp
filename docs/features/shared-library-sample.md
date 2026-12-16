# Shared library sample

Two applications use [TextTools](../../samples/libs/TextTools/Labels.cs)
to format the value returned by [Numbers](../../samples/libs/Numbers/Scale.cs).
Both call `Labels.Format(21)`. Only TextTools refers to Numbers.

| Application | How the library reaches the compiler |
|---|---|
| [source_app](../../samples/sdk/source_app/source_app.csproj) | MSBuild follows the project reference from TextTools to Numbers. |
| [pkg_app](../../samples/sdk/pkg_app/pkg_app.csproj) | NuGet restores Sample.TextTools and its Sample.Numbers dependency. The application also references ArcSharp.Analyzers. |

## Run both applications

From the repository root, run `pwsh -NoProfile -File tools/verify.ps1` with
the [prerequisites](../getting-started.md) installed. The harness copies
the samples to a temporary directory, packs the SDK, analyser and libraries
into a local feed and restricts sample restore to that feed. The initial
build of the development tools can still require network access.

Both Debug applications produce the same standard output and ARC report.

```text
twice=42
[arc] alloc=3 dead=3 freed=3 live=0
```

## Why the projects share source

The TextTools project normally uses a [project reference](local-source-references.md).
The harness packs Numbers first, then packs TextTools with
`-p:UseSourcePackages=true`. This sample property selects a package reference
with `PrivateAssets="analyzers;build"` so the Numbers source reaches the
application. Both builds use the same C# files.

The harness generates the lock file in the temporary application because it
packs fresh local artefacts on each run. It tests locked restore and rejects
a changed dependency. Applications consuming versioned [source packages](source-packages.md)
should commit their lock file.

The harness compares stdout and accounting, replays the package response
file and checks the package labels on broken sources. Analyser assets stay
out of the native source list. A separate Roslyn test checks the exact
location of an unsupported library statement.
