# Distribution

**Status: decided, not implemented.** This records how ArcSharp reaches users
and how a release is built. It is the plan for M13 step 5. The installer is
described in [Installer](installer.md). The compiler and the SDK already exist,
and the work that remains is the packaging and the release workflow.

This document assumes two things that other changes provide. The compiler finds
its C runtime from its own install location, and `ARCSHARP_HOME` names the
install root. The SDK reads `ARCSHARP_HOME` when a project does not set
`ArcSharpCompilerPath` or `ArcSharpRuntimePath`.

## Decisions

1. **The portable archive is the canonical artifact.** Each release has one
  archive per platform. The release workflow builds the archive, and the
  installer wraps the same contents.
2. **The installer is built with PolyInstall.** It adds the default location,
   the `ARCSHARP_HOME` variable, the `PATH` entry, an uninstaller, and an entry
   in Add/Remove Programs on Windows. See [Installer](installer.md).
3. **`ARCSHARP_HOME` is the install root.** The compiler, the runtime, and the
   SDK package all sit under it. A user who unpacks the archive by hand sets the
   variable to that folder, and nothing else changes.
4. **The default location is per user.** The installer proposes
   `{LocalAppData}/ArcSharp` on each platform. The user can choose another folder
   in the wizard, or with `--install-dir` in a silent install. The variable
   works the way `JAVA_HOME` does. It names the folder that holds the toolchain,
   wherever that folder is, so a user can override the default at any time.
5. **Native prerequisites stay with the user.** The installer does not install
   clang, the Microsoft linker, Xcode Command Line Tools, or the LLVM library
   that macOS needs. It also does not install the .NET 11 SDK or runtime. The
   [getting started](../getting-started.md) guide lists them.
6. **One version number covers the compiler, the SDK, and the analyser.** A
   release tag `vX.Y.Z` sets all three.

## Why both an archive and an installer

The archive costs little to support. It needs no administrator rights, it works
on a machine that blocks installers, and a script can unpack it and use it
without a wizard. The installer adds the parts that are awkward to do by hand: a
default location the user can see, a variable and a `PATH` entry that survive a
new terminal, and a clean uninstall. Offering both is cheap because the
installer's payload is the archive's contents.

## What an install contains

```text
<ARCSHARP_HOME>/
  arcsharp.exe                apphost (named arcsharp on Linux and macOS)
  arcsharp.dll                the compiler
  <other .dll and .so files>  the compiler's dependencies and LLVM
  ArcSharp.References.dll     the reference assembly Roslyn binds against
  runtime/                    arc_runtime.c, arc_decimal.inc, arc_strings.inc
  sdk/ArcSharp.Sdk.<version>.nupkg
  LICENSE
```

`dotnet publish` does not copy two of these. I checked a framework-dependent
`win-x64` publish of `ArcSharp.csproj`. It wrote 38 files, and the largest is
`LLVM-C.dll` at about 70 MB, so the publish is roughly 90 MB before compression.
It did not write `ArcSharp.References.dll` or the `runtime/` folder. The
packaging step therefore copies both into the folder before it archives it.

The apphost puts `arcsharp` on the `PATH` without a wrapper script. It still
needs the .NET 11 runtime, which is one of the prerequisites.

## Versions

- The release tag is the version of record, and the release workflow validates
  it with the same pattern the analyser release uses:
  `^v[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$`.
- The SDK project version is `0.1.0`. The analyser defaults to `0.1.0-dev` for
  local packs, and its release workflow takes the package version from the tag.
  The release workflow should fail when a committed version
  differs from the tag, so the repository and the release cannot disagree. This
  is a proposed check, not yet in place.
- The sample projects pin `ArcSharp.Sdk/0.1.0`. A version bump must change those
  pins in the same commit.
- Hyphenated tags, such as `v0.2.0-rc.1`, are pre-releases.

## Build and release flow

### Where the SDK fits

The [ArcSharp SDK](arcsharp-sdk.md) does not contain the compiler. It finds the
compiler through `ArcSharpCompilerPath`, and an installed copy of ArcSharp makes
that path `ARCSHARP_HOME/arcsharp.dll`. The SDK package belongs to the same
release as the archive, so a user who unpacks or installs a release gets the
matching SDK in `sdk/`.

Until the SDK is on nuget.org, the installed `sdk/` folder is the feed. A
project points a `nuget.config` at that folder, as the SDK document describes.
After the manual nuget.org publication, the project drops the local feed.

### The model from pull request 59

[Pull request 59](https://github.com/bolorundurowb/ArcSharp/pull/59) adds a
tag-triggered release for the analyser package. The workflow:

1. starts on a push of a tag that matches `v[0-9]*`,
2. checks the tag against the pattern above,
3. runs `dotnet pack` with `-p:PackageVersion` set from the tag,
4. creates the GitHub release with `gh release create --verify-tag
   --generate-notes`, and adds `--prerelease` for hyphenated tags,
5. leaves publication to nuget.org as a manual step.

The SDK follows the same model. Its package is packed in the same workflow and
attached to the same release as the analyser package.

### The proposed release workflow

One workflow, `release.yml`, extends that model to the archives and installers.
It runs these jobs:

| Job | What it does | Runner |
|---|---|---|
| `verify` | Runs the harness on every platform. It reuses `verify-samples.yml`, which needs a `workflow_call` trigger added. A tag that fails the harness publishes nothing | The four platforms in the verify matrix |
| `pack` | Packs `ArcSharp.Sdk` and the analyser with `-p:PackageVersion` from the tag | Ubuntu |
| `archive` | For each runtime identifier, runs `dotnet publish`, copies in `ArcSharp.References.dll` and `runtime/`, adds the SDK package under `sdk/`, and writes a `.zip` (Windows) or `.tar.gz` (other platforms) | One job per runtime identifier |
| `installer` | Runs PolyInstall to build the installers from the archive contents | Ubuntu for Windows and Linux, macOS for the DMG |
| `publish` | Writes `SHA256SUMS.txt` and creates the GitHub release with every archive, installer, and package | Ubuntu |

The runtime identifiers are `win-x64`, `linux-x64`, `linux-arm64`, and `osx-arm64`.
These map to the compiler targets `windows`, `linux-x64`, `linux-arm64`, and
`macos-arm64`.

The installer job needs two host-specific steps. PolyInstall builds an AppImage
only on a Linux host with `mksquashfs`, and a DMG only on a macOS host with
`hdiutil`. The installer job uses `stub-rids` so one runner can build installers
for the other targets, as the PolyInstall README describes.

### Publication to nuget.org

The release does not publish to nuget.org. A maintainer pushes the analyser and
SDK packages by hand with an API key kept outside the repository, as pull request
59 specifies for the analyser. Automating the push is a later change, once the
first release has been checked by hand.

## Decisions still open

- **Compiler packaging.** The first release is framework-dependent. That keeps
  each archive small, and it matches the .NET 11 prerequisite that users already
  need. A self-contained build would add the .NET runtime to every archive. Record
  the choice again before the first release.
- **Install scope on Windows.** The default is `user`, which needs no
  administrator rights. A `machine` scope installs under `{ProgramFiles}` and
  writes `ARCSHARP_HOME` to `HKLM`, so the installer needs elevation. Machine
  scope can be added as an option later.
- **Signing.** The first installers are unsigned. Windows may show a SmartScreen
  warning for an unsigned installer. PolyInstall can sign with a certificate
  supplied through the build host, when the project has one.
- **Linux ARM64 installers.** The first installers cover `win-x64`, `linux-x64`,
  and `osx-arm64`. Check PolyInstall's AppImage support for `linux-arm64` before
  adding it.

## Gaps in PolyInstall

These are the reasons the installer needs changes in PolyInstall before the
installer can meet the goals above. The details are in [Installer](installer.md#gaps-in-polyinstall).

- A variable written with `write_registry` is not recorded, so uninstall cannot
  remove it. The `ARCSHARP_HOME` value would outlive the install.
- PolyInstall has no action that sets an environment variable on Linux or macOS.
- Its `require` predicates test only the operating system, so the installer
  cannot check for clang or the Microsoft linker.

## Verification

Nothing in this document runs yet. The publish check in [What an install contains](#what-an-install-contains)
was run once on a Windows host, and it is the only evidence so far. The release
workflow, the installer, and the `ARCSHARP_HOME` task need their own checks when
they are built.
