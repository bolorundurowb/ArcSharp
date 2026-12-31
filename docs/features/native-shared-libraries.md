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
<Project Sdk="ArcSharp.Sdk/0.5.1">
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

- Invalid signatures, non-static or generic methods, `ref`/`out`/`in`/`params` parameters, `CallConvs`, or missing/invalid `EntryPoint` names report `ARC2019`. The `arc_` and `ARCSHARP_` prefixes are reserved.
- Duplicate `EntryPoint` names report `ARC2020`.
- When a library has one or more exports, the compiler writes a C header `<base>.h` containing `extern "C"` declarations, and `ArcSharp.Sdk` copies it to the output directory.
- Internal ArcSharp symbols and runtime functions are hidden from the public symbol table (`dllexport` only on Windows; `-fvisibility=hidden` for the runtime on Linux and macOS). Generated symbols have internal linkage on every platform; see [Smaller native binaries](link-size.md).

## Runtime boundary

On one native thread, call `arc_library_init()` once, call the exported methods,
then call `arc_library_shutdown()` before unloading. Both lifecycle functions
are declared in the generated header. Initialisation registers runtime
metadata. C# static initialisers run when first needed, and static state persists
between calls. Shutdown releases library-owned static references, cached type
initialisation failures, reflection objects and scheduler state. A loaded
instance can be shut down once. The usual ARC rules for strong cycles apply.

Every entry point returns an `int32_t` status. For a C# method with a return
value, pass a trailing pointer to writable storage of the corresponding C type.
The wrapper writes to that pointer only on success. For a C# `void` method,
pass its declared arguments.

| Status | Meaning |
|---|---|
| `ARCSHARP_OK` (0) | The operation succeeded |
| `ARCSHARP_EXCEPTION` (1) | An ArcSharp exception escaped. The wrapper releases it and clears the pending slot, so subsequent calls can proceed. Side effects before the exception persist |
| `ARCSHARP_INVALID_STATE` (2) | The operation is unavailable at this point in the lifecycle |
| `ARCSHARP_BUSY` (3) | An entry point is already running. Calls that overlap or re-enter return immediately |
| `ARCSHARP_WRONG_THREAD` (4) | An active library was called from a thread other than the one that initialised it |
| `ARCSHARP_INVALID_ARGUMENT` (5) | The result pointer was null |

Fatal runtime failures, including allocation failure, finaliser resurrection
and ARC verification violations, terminate the host process. A non-null result
pointer must point to valid, aligned storage. A finaliser that throws is
reported and ignored under the usual runtime rules. With `--verify`, shutdown
writes the ARC accounting line to stderr.

The [C host](../../samples/native_lib_host.c) includes the generated header
and links the shared library (the generated import library on Windows). The
[.NET host](../../samples/native_lib_dotnet_host.cs) uses `DllImport` with
`CallingConvention.Cdecl`, returns `int` for the status and passes scalar
result storage by reference.

## Run the C and .NET hosts

From the repository root, build the sample library and run both hosts. This
PowerShell example uses the Windows x64 toolchain.

```powershell
dotnet build -c Release
$work = Join-Path ([IO.Path]::GetTempPath()) "arcsharp-native-sample"
New-Item -ItemType Directory -Force -Path $work | Out-Null
$clang = "C:/Program Files/LLVM/bin/clang.exe"
dotnet bin/Release/net11.0/arcsharp.dll samples/native_lib.cs --library --verify `
  --target windows --clang $clang --runtime runtime/arc_runtime.c -o "$work/native_lib_cli"
& $clang samples/native_lib_host.c "-I$work" "$work/native_lib_cli.lib" -o "$work/native_lib_host.exe"
& "$work/native_lib_host.exe"
dotnet run --project samples/native_lib_dotnet_host.csproj --artifacts-path "$work/dotnet" -- "$work/native_lib_cli.dll"
```

On Linux or macOS, set `$clang = "clang"` and select the matching
[`--target`](#command-line). Replace the final three commands with the
following and set `$library` to the corresponding `.so` or `.dylib` path.

```powershell
$library = "$work/native_lib_cli.so" # Use native_lib_cli.dylib on macOS.
& $clang samples/native_lib_host.c "-I$work" $library "-Wl,-rpath,$work" -o "$work/native_lib_host"
& "$work/native_lib_host"
dotnet run --project samples/native_lib_dotnet_host.csproj --artifacts-path "$work/dotnet" -- $library
```

Both hosts print `sum=42 mixed=65110 fma=11.5 acc=12`. Both verify that a
divide-by-zero exception returns an error status and that the next call
succeeds. The library prints `library state finalised` and reports
`[arc] alloc=4 dead=4 freed=4 live=0` when shut down in verification mode.

## Implementation decisions

- **No `main` function in library mode.** When `--library` is set, Roslyn binds with `OutputKind.DynamicallyLinkedLibrary` so `Main` is not required, and the LLVM emitter omits the executable `main` wrapper.
- **Position-independent code.** `LlvmObjectWriter` already emits PIC object files, and Clang compiles `runtime/arc_runtime.c` with `-fPIC` on Linux and macOS targets. That runtime object is cached and reused; see [Runtime object cache](runtime-object-cache.md).
- **Incremental SDK builds.** `OutputType` is included in the SDK's build settings fingerprint so switching between `Exe` and `Library` triggers a rebuild.

## Verification

`tools/verify.ps1` checks:

- `native-lib/cli`: compiling `samples/native_lib.cs` with `--library` produces the target shared library.
- `native-lib/cli-reject-run`: combining `--library` and `--run` fails with exit code `2`.
- `native-lib/sdk`: building `samples/sdk/native_lib/native_lib.csproj` with `OutputType=Library` produces the target shared library (and `.pdb` on Windows).
- `native-lib/c-host` and `native-lib/dotnet-host`: exercise the same exports, recover from an escaped exception and check that all sample allocations are freed at shutdown. The C host checks lifecycle and null output rejection. The .NET host checks thread affinity and runtime symbol visibility.
- `native-lib/reject-duplicate` and `native-lib/reject-unsupported`: check duplicate entry points, unsupported scalar signatures and reserved names.
