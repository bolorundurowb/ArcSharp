# ArcSharp analyser package

Add `ArcSharp.Analyzers` to a C# project and use the version that matches your
ArcSharp compiler release. Keep the reference private when packing your own
library.

```xml
<PackageReference Include="ArcSharp.Analyzers" Version="RELEASE_VERSION" PrivateAssets="all" />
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
an unsupported construct such as a lock statement. Check the build for both
`ARC3100` and `ARC3001`, and check that Roslyn reports no analyser load failures.

Publishing a GitHub release with a tag such as `v1.2.3` runs the package
workflow. It takes the NuGet version from the release tag and uses the
repository's `NUGET_API_KEY` secret to push to NuGet.org. Configure that secret
with permission to publish `ArcSharp.Analyzers` before releasing.
