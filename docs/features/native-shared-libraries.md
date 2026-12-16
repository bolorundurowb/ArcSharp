# Native shared libraries

ArcSharp can compile C# source files into a native shared library without requiring a `Main` entry point.

## Command line

Pass `--library` to build a shared library linked against the ArcSharp runtime:

```powershell
dotnet bin/Release/net11.0/arcsharp.dll samples/native_lib.cs --library -o $env:TEMP\native_lib `
  --target windows --clang "C:/Program Files/LLVM/bin/clang.exe" --runtime runtime/arc_runtime.c
```

The output extension depends on `--target`:

| Target | Output file | Linker flags |
|---|---|---|
| `windows` | `<base>.dll` (and `<base>.pdb`) | `-shared` |
| `linux-x64` | `<base>.so` | `-shared -fPIC` |
| `linux-arm64` | `<base>.so` | `-shared -fPIC` |
| `macos-arm64` | `<base>.dylib` | `-dynamiclib -fPIC` |

`--run` cannot be combined with `--library` and exits with code `2`.

## SDK projects

Set `<OutputType>Library</OutputType>` in an `ArcSharp.Sdk` project:

```xml
<Project Sdk="ArcSharp.Sdk/0.3.1">
  <PropertyGroup>
    <OutputType>Library</OutputType>
  </PropertyGroup>
</Project>
```

`dotnet build` passes `--library` to the compiler and copies the produced shared library (and `.pdb` on Windows) into the output directory.

## Explicit C ABI exports

Mark individual non-generic `static` methods with `[System.Runtime.InteropServices.UnmanagedCallersOnly(EntryPoint = "<name>")]` to export them with the platform C calling convention:

```csharp
using System.Runtime.InteropServices;

public static class MathOps
{
    [UnmanagedCallersOnly(EntryPoint = "add_i32")]
    public static int Add(int a, int b) => a + b;
}
```

Supported parameter types are `sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `float`, and `double`. Supported return types are the same set plus `void`.

- Invalid signatures, non-static or generic methods, `ref`/`out`/`in`/`params` parameters, `CallConvs`, or missing/invalid `EntryPoint` names report `ARC2019`.
- Duplicate `EntryPoint` names report `ARC2020`.
- When a library has one or more exports, the compiler writes a C header `<base>.h` containing `extern "C"` declarations, and `ArcSharp.Sdk` copies it to the output directory.
- Internal ArcSharp symbols and runtime functions are hidden from the public symbol table (`dllexport` only on Windows; `-fvisibility=hidden` and hidden LLVM visibility on Linux and macOS).

## Implementation decisions

- **No `main` function in library mode.** When `--library` is set, Roslyn binds with `OutputKind.DynamicallyLinkedLibrary` so `Main` is not required, and the LLVM emitter omits the executable `main` wrapper.
- **Position-independent code.** `LlvmObjectWriter` already emits PIC object files, and Clang compiles `runtime/arc_runtime.c` with `-fPIC` on Linux and macOS targets.
- **Incremental SDK builds.** `OutputType` is included in the SDK's build settings fingerprint so switching between `Exe` and `Library` triggers a rebuild.

## Verification

`tools/verify.ps1` checks:

- `native-lib/cli`: compiling `samples/native_lib.cs` with `--library` produces the target shared library.
- `native-lib/cli-reject-run`: combining `--library` and `--run` fails with exit code `2`.
- `native-lib/sdk`: building `samples/sdk/native_lib/native_lib.csproj` with `OutputType=Library` produces the target shared library (and `.pdb` on Windows).
