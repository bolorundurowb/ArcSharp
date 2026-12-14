# ArcSharp.Sdk

ArcSharp.Sdk lets you use `dotnet build` to compile a subset of C# 12 to a native executable with automatic reference counting. Use `dotnet run` to build and launch the programme.

## Get started

1. Install the .NET 11 SDK, Clang and the native linker for your platform. Follow the [toolchain setup](https://bolorundurowb.github.io/ArcSharp/getting-started/) for your platform.
2. Install the matching [ArcSharp compiler release](https://github.com/bolorundurowb/ArcSharp/releases). The installer sets `ARCSHARP_HOME`. If you use a portable archive, extract it in full and set `ARCSHARP_HOME` to the extracted directory, or set the `ArcSharpCompilerPath` MSBuild property to the full path of `arcsharp.dll`.
3. With nuget.org enabled as a NuGet source, save this as your `.csproj` and replace `VERSION` with the compiler release number without the leading `v`.

```xml
<Project Sdk="ArcSharp.Sdk/VERSION">
</Project>
```

Add a `.cs` file with a `static void Main()` or `static int Main()` entry point beside the project file, then run:

```sh
dotnet run
dotnet build -c Release
```

The executable is copied to `bin/<Configuration>/`. Debug builds print ARC accounting to standard error by default.

## Reference local source

Set `<ArcSharpLibrary>true</ArcSharpLibrary>` in a property group in each
`Microsoft.NET.Sdk` library. Add a `ProjectReference` to the application.
The SDK follows transitive references, labels each project's evaluated
`Compile` items and compiles the sources together. Library build targets
do not run. Use a namespace you control and keep `Main` in the application.

See [Projects and tooling](https://bolorundurowb.github.io/ArcSharp/projects-and-tooling/) for MSBuild properties and incremental builds.
