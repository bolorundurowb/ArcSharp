---
title: Getting started
description: Install the prerequisites, use a published release with ArcSharp.Sdk or build from source, and compile and run your first native program.
---

# Getting started

This guide takes you from a clean machine to a running native executable. You can consume ArcSharp in two ways:

1. **Use a published release with `ArcSharp.Sdk`** (recommended for trying ArcSharp in your own project with `dotnet build` and `dotnet run`).
2. **Build the compiler from source** (recommended if you want to explore the samples, inspect LLVM IR, or run the verification suite).

## Prerequisites

ArcSharp targets **Windows x64**, **Linux x64**, **Linux ARM64**, and **macOS ARM64**. Every platform needs the **.NET 11 SDK**, **LLVM `clang`**, and the platform's native C toolchain.

### Windows x64

| Tool | Why | How to get it |
|---|---|---|
| **.NET 11 SDK** | Runs the compiler and `dotnet build` / `dotnet run` | [Download the .NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) |
| **LLVM `clang`** | Compiles the C runtime and links ArcSharp's object file | [Download LLVM](https://github.com/llvm/llvm-project/releases) or run `winget install LLVM.LLVM` |
| **Microsoft C++ Build Tools** | Supplies the Windows linker (`link.exe`) and C libraries | Install [Visual Studio Build Tools](https://visualstudio.microsoft.com/visual-cpp-build-tools/) with the "Desktop development with C++" workload |

The repository's `global.json` selects the newest installed .NET 11 SDK and does not roll forward to .NET 12 or later. Verify your tools in PowerShell:

```powershell Check tools on Windows
dotnet --list-sdks          # expect at least one 11.x line
& "C:/Program Files/LLVM/bin/clang.exe" --version
```

### Linux (x64 and ARM64)

Install the .NET 11 SDK, `clang`, your distribution's C development toolchain (such as `build-essential` on Ubuntu/Debian) and the OpenSSL development package (`libssl-dev` on Ubuntu/Debian). To run the repository verification harness, also install PowerShell 7 (`pwsh`).

```bash Check tools on Linux
dotnet --list-sdks
clang --version
```

### macOS ARM64 (Apple silicon)

Install the .NET 11 SDK, Xcode Command Line Tools (`xcode-select --install`) and OpenSSL 3 (`brew install openssl@3`). You also need Homebrew's LLVM 22 so the compiler can load its native `libLLVM.dylib`:

```bash Configure native LLVM on macOS ARM64
brew install llvm@22
export ARCSHARP_LLVM_LIBRARY="$(brew --prefix llvm@22)/lib/libLLVM.dylib"
```

Add that `export` line to your shell profile if you use ArcSharp regularly.

---

## Option 1: Use a published release with `ArcSharp.Sdk`

This is the fastest way to build a normal C# project into a native ArcSharp executable.

1. Download a matching version from [GitHub Releases](https://github.com/bolorundurowb/ArcSharp/releases). Run the per-user installer on Windows x64, Linux x64 or macOS ARM64 and open a new terminal. Alternatively, extract the entire portable ZIP for your host (including Linux ARM64) and set `ARCSHARP_HOME` to the extracted directory.
2. Create a new folder with a project file named `hello.csproj`, replacing `VERSION` with your release version (without the leading `v`):

```xml hello.csproj
<Project Sdk="ArcSharp.Sdk/VERSION">
  <PropertyGroup>
    <AssemblyName>hello</AssemblyName>
  </PropertyGroup>
</Project>
```

3. Add `Program.cs`:

```csharp Program.cs
using System;

class Greeter
{
    public string name;

    public Greeter(string name)
    {
        this.name = name;
    }

    public string Greet()
    {
        return "Hello, " + name + "!";
    }
}

class Program
{
    static void Main()
    {
        Greeter greeter = new Greeter("ArcSharp");
        Console.WriteLine(greeter.Greet());
    }
}
```

4. Ensure `nuget.org` is enabled in your NuGet sources, then build and run using `dotnet run`. If you extracted a ZIP and have not set `ARCSHARP_HOME`, you can pass the compiler path explicitly:

```powershell Windows (PowerShell)
dotnet run -p:ArcSharpCompilerPath=C:\tools\arcsharp\arcsharp.dll
```

```bash Linux / macOS
dotnet run -p:ArcSharpCompilerPath=/opt/arcsharp/arcsharp.dll
```

```arc-output Debug run output
Hello, ArcSharp!
[arc] alloc=6 dead=6 freed=6 live=0
```

Debug builds pass `--verify` automatically so you see the `[arc]` accounting line. Use `-c Release` to build an optimised (`-O2`) release binary with no accounting output. See [Projects and tooling](/projects-and-tooling) for all SDK properties, `ArcSharp.Analyzers`, and incremental builds.

---

## Option 2: Build from source and use the CLI

Clone the repository and build the compiler from the repository root:

```powershell Build the compiler
dotnet build -c Release
```

This writes `bin/Release/net11.0/arcsharp.dll` and copies the reference assembly (`ArcSharp.References.dll`) beside it.

Save the `Greeter` program above as `hello.cs`, then compile and run it directly:

### Windows x64

```powershell Compile and run on Windows
dotnet bin/Release/net11.0/arcsharp.dll hello.cs -o hello `
    --clang "C:/Program Files/LLVM/bin/clang.exe" `
    --runtime runtime/arc_runtime.c --verify --run
```

### Linux x64, Linux ARM64, or macOS ARM64

Pass `--target linux-x64`, `--target linux-arm64`, or `--target macos-arm64` to match your host:

```bash Compile and run on Linux or macOS
dotnet bin/Release/net11.0/arcsharp.dll hello.cs -o /tmp/hello \
    --target linux-x64 --verify --run
```

You should see:

```arc-output Compiler progress, program output, and ARC accounting
[arcsharp] wrote hello.obj
[arcsharp] wrote hello.exe
[arcsharp] wrote hello.pdb
[arcsharp] running hello.exe
Hello, ArcSharp!
[arc] alloc=6 dead=6 freed=6 live=0
```

`hello.exe` (or `/tmp/hello` on Linux/macOS) is a self-contained native executable that does not require .NET to run. On Windows, `hello.pdb` provides C# source line information for native debuggers such as LLDB or Visual Studio.

## Understanding the accounting line

When a program is built with `--verify` (or Debug mode in `ArcSharp.Sdk`), the runtime prints one line to standard error when `Main` returns:

```arc-output ARC accounting
[arc] alloc=6 dead=6 freed=6 live=0
```

| Field | Meaning |
|---|---|
| `alloc` | Heap objects created during the run, including strings and arrays |
| `dead` | Objects whose last strong reference was released, so their teardown ran |
| `freed` | Allocations whose memory was returned once weak bookkeeping finished |
| `live` | `alloc` minus `dead`: objects still alive when the program exited |

`live=0` means every allocated object was reclaimed. A non-zero `live` count usually means a reference cycle or an object held in a static field. Set `ARC_LEAKS=1` when running a `--verify` build to print every surviving object with its allocation site and call stack; see [Finding leaks](/memory-model#finding-leaks).

## Useful shortcuts from source

Inspect the generated LLVM IR without linking:

```powershell Emit LLVM IR
dotnet bin/Release/net11.0/arcsharp.dll hello.cs -o hello --emit-llvm
```

Run the full verification suite (compiles and runs every sample, checks diagnostics, runs analyser unit tests, and checks `ArcSharp.Sdk`):

```powershell Run verification suite on Windows
powershell -ExecutionPolicy Bypass -File tools\verify.ps1
```

```bash Run verification suite on Linux or macOS
pwsh -NoProfile -File tools/verify.ps1
```

## Add a source library

For an SDK application, use a [local project reference](/projects-and-tooling#local-source-references). Set `ArcSharpLibrary` to `true` in each .NET library. The following example uses the compiler directly.

From the repository root after a Release build, list application files
first and put `--origin` before the library files.

```powershell
dotnet bin/Release/net11.0/arcsharp.dll samples/mf_main.cs --origin Sample.Library samples/mf_lib.cs --check
```

This checks the combined sources without writing an executable. The
application can call the library's `internal` method because both files
share a compilation. The label identifies the library in diagnostics and
enables the reserved namespace check.

## Next steps

- [Projects and tooling](/projects-and-tooling) to configure `ArcSharp.Sdk` and install `ArcSharp.Analyzers`
- [Language reference](/language-reference) to see the supported C# 12 subset
- [Memory model](/memory-model) before writing classes that hold references to each other
