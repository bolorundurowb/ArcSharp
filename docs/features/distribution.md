# Distribution

Tagged ArcSharp releases publish a portable compiler ZIP for each native host,
along with matching SDK and analyser NuGet packages. PolyInstall installers
are planned. For installation and maintainer instructions, see
[ArcSharp releases](releases.md).

| Build host | Archive suffix | Compiler target |
|---|---|---|
| Windows x64 | `win-x64.zip` | `windows` |
| Linux x64 | `linux-x64.zip` | `linux-x64` |
| Linux ARM64 | `linux-arm64.zip` | `linux-arm64` |
| macOS ARM64 | `osx-arm64.zip` | `macos-arm64` |

The archive name is `arcsharp-<version>-<rid>.zip`. The compiler, SDK and
analyser take their version from the Git tag, without its leading `v`.
Native prerequisites include the .NET 11 SDK, Clang and a platform linker.
The macOS ARM64 compiler uses the documented Homebrew LLVM setup.
[Toolchain setup](../getting-started.md#before-you-begin)

## What an install contains

Extract the whole archive. It includes `arcsharp.dll`, its apphost and
dependencies, and the `ArcSharp.References.dll` reference assembly. For an
MSBuild project, use the matching `ArcSharp.Sdk` package and set
`ArcSharpCompilerPath` to the extracted DLL. The SDK supplies the C runtime.
For direct CLI use, point `--runtime` at a copy of `runtime/arc_runtime.c`
from the matching source tag, with `arc_decimal.inc` and `arc_strings.inc`
beside it. [SDK options](arcsharp-sdk.md) · [CLI reference](../cli-reference.md)

## Build and release flow

The release workflow packs the SDK and analyser, then runs native verification
on all four hosts. Each host creates a ZIP from its verified compiler build,
extracts it into a separate folder and builds and runs the SDK hello
sample using the packages from that release. The publish job stages the
assets on a draft GitHub Release and uses NuGet OIDC trusted publishing.
After verifying the packages served by NuGet.org against the staged copies,
it publishes the GitHub Release. [Release workflow](../../.github/workflows/release.yml) · [Archive smoke test](../../tools/test-release-archive.ps1)

## Installer plan

A PolyInstall installer would wrap the portable compiler payload and put
`arcsharp` on `PATH`. The proposed per-user install would set
`ARCSHARP_HOME`, with compiler and SDK discovery work still needed. The plan
also covers uninstall cleanup, Linux ARM64 support and signing.
[Installer design](installer.md)
