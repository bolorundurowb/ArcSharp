# Incremental SDK builds

Starting with ArcSharp SDK 0.2.0, an unchanged `dotnet build` reuses the native
executable and its Windows PDB. `dotnet run` uses the same build check before
launching the executable. This is step 3 of [M13](../roadmap.md#m13--tooling).

MSBuild compares the output timestamps with the source files, project inputs,
compiler files and runtime sources. It also tracks Clang when
`ArcSharpClangPath` points to a file. The SDK records the input paths and
effective compiler options under `obj/<Configuration>/`. That record changes
when a source is removed, an older source is added, or a compiler option
changes. A successful build records completion after copying the outputs.

For [local source references](local-source-references.md), the SDK also tracks
referenced project files, transitive sources and the generated response
file. Re-evaluating an unchanged list preserves the response file timestamp.

When a rebuild is required, ArcSharp compiles all the project's sources
together so that the compiler can analyse ownership across the whole program.
Use `dotnet clean` followed by `dotnet build` to force that rebuild, for
example after replacing a Clang installation found via `PATH`.

The [verification harness](../verification.md) checks unchanged builds, source
edits, additions and deletions, option changes and missing outputs.
