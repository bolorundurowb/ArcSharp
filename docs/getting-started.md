# Getting started

This guide builds the compiler and a native executable from source. To use the
published compiler and SDK in a project, see
[Install a release](features/releases.md#install-a-release).

## Before you begin

ArcSharp targets Windows x64, Linux x64, Linux ARM64 and macOS ARM64.
Install the native .NET 11 SDK and `clang` for your platform. On Linux, install
`clang`, the C development toolchain and the OpenSSL development package
(`libssl-dev` on Debian and Ubuntu) from your distribution. On macOS, install
the Xcode Command Line Tools with `xcode-select --install` and OpenSSL 3
(`brew install openssl@3`). Use PowerShell 7
(`pwsh`) to run the verification harness on Linux and macOS.

On macOS ARM64, install Homebrew's LLVM 22 and select its native library before
running the compiler or the harness. See [Native LLVM on macOS ARM64](features/native-targets.md#native-llvm-on-macos-arm64).

```sh
brew install llvm@22
export ARCSHARP_LLVM_LIBRARY="$(brew --prefix llvm@22)/lib/libLLVM.dylib"
```

The Windows walkthrough below uses these tools.

| Tool | Why | How to get it |
|---|---|---|
| .NET 11 SDK | The compiler itself is a .NET 11 program | [Download the .NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) |
| LLVM `clang` | Compiles the C runtime and links it with ArcSharp’s object file | [Download LLVM](https://github.com/llvm/llvm-project/releases), or run `winget install LLVM.LLVM` |
| A Windows linker and C libraries | `clang` hands linking to the Microsoft toolchain | Install [Visual Studio Build Tools](https://visualstudio.microsoft.com/visual-cpp-build-tools/) with the "Desktop development with C++" workload |

The repository's `global.json` selects the newest .NET 11 SDK that you have
installed. It rolls forward within the 11 release and does not roll forward to
.NET 12 or later, so a machine with only an older SDK, or only a later major,
cannot build the compiler until you add an 11 SDK.

The scripts and the examples below assume that `clang` is installed at
`C:/Program Files/LLVM/bin/clang.exe`, which is the LLVM installer's default.
If yours is elsewhere, pass its path wherever these pages use `--clang` or
`-Clang`.

Check the tools from a PowerShell prompt:

```powershell
dotnet --list-sdks          # expect at least one 11.x line
& "C:/Program Files/LLVM/bin/clang.exe" --version
```

## Build the compiler

From the repository root:

```powershell
dotnet build -c Release
```

The compiler is written to `bin/Release/net11.0/arcsharp.dll`. Run this
local build with `dotnet`. The release installer provides an `arcsharp`
command on `PATH`. The build restores
`Microsoft.CodeAnalysis.CSharp` 4.8.0 and also builds `ref/ArcSharp.References`,
the library surface the Roslyn frontend will bind against. The compiler does
not load that assembly yet.

## Build and run on Linux or macOS

For Linux x64, run the following from the repository root. Use
`linux-arm64` for Linux ARM64 or `macos-arm64` for Apple silicon.

```sh
dotnet build -c Release
dotnet bin/Release/net11.0/arcsharp.dll samples/inherit.cs \
    -o "${TMPDIR:-/tmp}/inherit" --target linux-x64 --verify --run
pwsh -NoProfile -File tools/verify.ps1
```

## Write a program

Save this as `hello.cs`:

```csharp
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

This is ordinary C#. It also builds and runs with `dotnet run`, which is a
useful way to compare behaviour.

## Compile and run it

```powershell
dotnet bin/Release/net11.0/arcsharp.dll hello.cs -o hello `
    --clang "C:/Program Files/LLVM/bin/clang.exe" `
    --runtime runtime/arc_runtime.c --verify --run
```

The `--verify` flag builds the accounting line shown below. Without it, the
program prints only `Hello, ArcSharp!`. See [Verify build mode](features/verify-build-mode.md).

You should see:

```text
[arcsharp] wrote hello.obj
[arcsharp] wrote hello.exe
[arcsharp] wrote hello.pdb
[arcsharp] running hello.exe
Hello, ArcSharp!
[arc] alloc=6 dead=6 freed=6 live=0
```

`hello.exe` is a self-contained native program. It does not need .NET to run.
`hello.pdb` holds its C# source line information for native debuggers.
Lines that start with `[arcsharp]` are compiler progress messages.

## Read the accounting line

When `Main` returns, a program built with `--verify` prints one line to standard error:

```text
[arc] alloc=6 dead=6 freed=6 live=0
```

| Field | Meaning |
|---|---|
| `alloc` | Heap objects created, including strings and arrays |
| `dead` | Objects whose last strong reference was released, so their destructor ran |
| `freed` | Allocations whose memory was returned |
| `live` | `alloc` minus `dead`: objects still alive when the program ended |

`live=0` means that every object was reclaimed. A higher number usually means a
reference cycle. The compiler warns about cycles it can see, and it still
allows them. A cycle that remains is a leak, and nothing collects it later.
See [Memory model](memory-model.md).

The `hello` program allocates six objects: the `Greeter`, the strings, and the
intermediate strings that concatenation builds.

## Shortcuts

`tools/build-windows.ps1` builds the compiler and compiles one file in a single
step:

```powershell
powershell -ExecutionPolicy Bypass -File tools\build-windows.ps1 hello.cs -Run
```

Use `--emit-llvm` to stop after writing the LLVM IR, which is useful when you
want to see what the compiler generated:

```powershell
dotnet bin/Release/net11.0/arcsharp.dll hello.cs -o hello --emit-llvm
```

## Run the test suite

```powershell
powershell -ExecutionPolicy Bypass -File tools\verify.ps1
```

The harness builds the compiler, compiles every program in `samples/`, runs
each one, and checks both its output and its `live=` count. It also compiles
the programs under `samples/negative/`, checks that a bad command line is
reported instead of crashing the compiler, checks the `ARC3100` cycle
warnings, and runs the analyser unit tests. It ends with a line such as
`164 passed, 0 failed`. See [Verification](verification.md) for what each sample
tests.

## Add a source library

The [shared library sample](features/shared-library-sample.md) shows how to build the same helper through a project reference and through a local NuGet feed.

For an SDK application, use a [local project reference](features/local-source-references.md) and set `ArcSharpLibrary` to `true` in the referenced .NET library. The following example uses the compiler directly.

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

- Read the [Language reference](language-reference.md) to see which C# features
  you can use. Several constructs, including custom event accessors and async lambdas, are not
  supported yet.
- Read the [Memory model](memory-model.md) before you write classes that refer
  to each other.
- Browse `samples/` for small, working programs.
