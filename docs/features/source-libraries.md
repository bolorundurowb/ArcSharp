# Shared source libraries

This design records step 1 of [M14](../roadmap.md#m14--shared-source-libraries).
Until the remaining steps land, pass the library's C# files alongside the
application files, as in the [multi-file example](../cli-reference.md#examples),
or vendor a pinned copy.

## Compiler baseline

The roadmap records these observations from compiler probes on 27 November
2026. They define what the compiler and SDK need to add.

| Current behaviour | Consequence for shared source |
|---|---|
| All inputs join one compilation. Namespaces are part of type identity. | Library authors use their own namespace to avoid collisions. |
| One input can access an `internal` type declared in another. | The application and its libraries share an assembly boundary. Authors must account for that when exposing members. |
| Duplicate type definitions produce Roslyn diagnostics such as `CS0101`, `CS0111` and `CS0121`. | Diagnostics need to identify the owners of the conflicting files. |
| Competing entry points produce `CS0017`. A library with no entry point produces `CS5001`. | Use [library check mode](library-check.md) to bind a library independently of an executable entry point. |
| Reordering inputs changes the order of declarations in emitted LLVM IR. | The SDK needs a deterministic file order for reproducible builds. |
| `ARC3001` and Roslyn errors include the file and line, even in methods the program never calls. | Origin labels can extend those diagnostics with package or project provenance. |
| `ARC3100` currently lacks a source location. | Cycle warnings need a source location before they can identify their origin. |
| Unsupported BCL types, such as types under `System.Threading.Tasks`, produce Roslyn errors such as `CS0234`. | A labelled diagnostic identifies which library depends on the unavailable API. |

## Package convention

A source package opts in with the NuGet package tag `arcsharp-source`. It
places C# files under `contentFiles/cs/any/` and sets their build action to
`Compile`. The SDK will identify their resolved `Compile` items using the
`NuGetPackageId` and `NuGetPackageVersion` metadata. It will reject a package
that contributes C# compile content without the opt-in tag, since a package
can ship C# written for a different toolchain.

A library that depends on another source package sets `PrivateAssets` to
`analyzers;build` on that dependency so its `contentFiles` can flow to consumers.
The SDK will use the resolved direct and transitive source items once each.
NuGet handles dependency versions and can pin the resolved graph and package
hashes through `packages.lock.json`. One resolved version per package fits
ArcSharp's single compilation, where two versions of a type would collide.

## Origin labels

Package inputs use `<package id>/<version>` as their label. Project references
use the referenced project's name. Application inputs have no label. Labels
give diagnostics enough context to identify which dependency owns a file and
help distinguish two owners when their types collide.

## Warnings

`-Werror` applies to library warnings as well as application warnings.
An ignored strong cycle can leak in the consuming program regardless of
where the cycle was declared. The planned `--nowarn <code>` switch gives
consumers a way to suppress a specific warning without editing a dependency.

## Reserved namespaces

Library inputs may declare types in their own namespaces. ArcSharp will
reject library declarations in `System` and `System.*` with an ArcSharp
diagnostic. The embedded core library owns those namespaces and may add new
types there as support expands.

## Verification

A local-feed probe with .NET SDK 11.0.101 built a consumer that referenced
one of two source packages directly. The direct package set
`PrivateAssets="analyzers;build"` on the other package. Both source files
appeared once in the consumer's resolved `Compile` items, each with its own
`NuGetPackageId` and `NuGetPackageVersion`.

The remaining M14 steps will verify both project references and restored
packages, including a transitive dependency, against the same expected
output and ARC accounting. They will also check that library diagnostics
show their origin, warning suppression works with `-Werror`, a reserved
namespace is rejected, and the SDK produces a stable input order. The
[milestone verification plan](../roadmap.md#m14--shared-source-libraries)
lists the individual checks.
