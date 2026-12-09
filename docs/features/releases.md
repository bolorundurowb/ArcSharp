# ArcSharp releases

The SDK, analyser and compiler share one release version. This identifies the
compiler, C runtime and diagnostic rules verified together. Both NuGet packages
are released even when a fix affects only one of them. Use a patch version for
compatible fixes and a minor version for new features. Flag breaking changes in
the release notes. During 0.x development, give breaking changes a new minor
version. From 1.0 onwards, give them a new major version.

## Install a release

Choose a version from [GitHub Releases](https://github.com/bolorundurowb/ArcSharp/releases).
Install the .NET 11 SDK, Clang and the native linker for your platform. macOS
ARM64 also requires the [LLVM setup for macOS](native-targets.md#native-llvm-on-macos-arm64).
Download the compiler ZIP for the computer running the build and extract the
whole archive. Supported hosts are `win-x64`, `linux-x64`, `linux-arm64` and
`osx-arm64`. The [distribution guide](distribution.md#what-an-install-contains)
also covers direct CLI use.

Set the project SDK to `ArcSharp.Sdk/VERSION`, replacing `VERSION` with the
release number without the leading `v`. Enable nuget.org in your NuGet sources.
Pass the extracted DLL's path when building or running, for example
`dotnet run -p:ArcSharpCompilerPath=/opt/arcsharp/arcsharp.dll`. The SDK supplies
the C runtime. It uses `clang` from `PATH` by default. Set `ArcSharpClangPath`
if Clang is installed elsewhere. For diagnostics in an ordinary C# project, install
`ArcSharp.Analyzers` at the same version with `PrivateAssets="all"`.
SDK builds currently rely on compiler diagnostics.

## Publish a release

1. Before tagging, create a [Trusted Publishing policy](https://www.nuget.org/account/trustedpublishing)
   on NuGet.org with repository owner `bolorundurowb`, repository `ArcSharp`,
   workflow file `release.yml` and environment `nuget`. In the GitHub Actions
   environment `nuget`, set the configuration variable `NUGET_USER` to the
   NuGet.org profile username that created the policy. That account must be
   authorised to publish both package IDs. GitHub Actions uses OIDC to obtain
   a short-lived publishing credential from NuGet.org.
2. Tag the intended commit with `vMAJOR.MINOR.PATCH`, optionally followed by
   a lower-case prerelease suffix such as `-preview.1`, and push the tag. The
   tag supplies the release version for all artifacts.
3. Actions packs the two packages and runs the verification harness on all
   four hosts. Each host also extracts its compiler archive, restores the
   tagged SDK from a private feed and runs the SDK hello sample.
4. The publish job stages both packages and all four archives on one draft
   GitHub Release. It pushes both staged packages to NuGet.org before waiting
   up to 15 minutes per package for the feed to serve it. It compares each
   downloaded package with the staged copy, allowing for the repository
   signature. It then publishes the release with generated notes, links to the
   two packages and installation instructions. A prerelease tag produces a
   GitHub prerelease and prerelease NuGet packages.

If a publish job fails, inspect its log and rerun the failed job for the same
tag. It reuses existing draft assets and checks packages already on the feed.
If the feed contains different content for that version, the job stops. Fix
the discrepancy and issue a new version if the released payload must change.
