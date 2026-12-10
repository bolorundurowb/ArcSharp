# Installer

ArcSharp uses [PolyInstall v3.0.0](https://github.com/bolorundurowb/PolyInstall/releases/tag/v3.0.0)
to build per-user command-line installers for Windows x64, Linux x64 and
macOS ARM64. Linux ARM64 uses the portable ZIP because PolyInstall v3.0.0
does not publish a stub for that host.

The installer wraps the portable compiler payload. It adds the install
directory to the user’s `PATH` and sets `ARCSHARP_HOME` to the same directory.
In a fresh shell that loads the updated profile, `arcsharp` can compile from
any working directory using the bundled C runtime. The matching ArcSharp SDK
finds `arcsharp.dll` through `ARCSHARP_HOME`. An explicit
`ArcSharpCompilerPath` takes precedence.

The [native prerequisites](../getting-started.md#before-you-begin) still
apply, including .NET 11, Clang and the platform linker. Set up LLVM as
described in [Native targets](native-targets.md) on macOS.

## Install and uninstall

Run `arcsharp-<version>-<rid>-setup` (`.exe` on Windows). The default
destination is `ArcSharp` under the platform’s local application data
directory. Setup is a standalone executable and runs from a terminal. To
choose another destination, pass `--install-dir` with an
absolute path. On Linux and macOS, mark the downloaded setup binary
executable before running it.

On Windows, use Installed Apps or run `Uninstall.exe --uninstall --quiet`
from the install directory. On Linux and macOS, keep the original setup binary
and run it with `--uninstall --install-dir` and the absolute install directory.
Run uninstall under the same account that installed ArcSharp. PolyInstall
removes the recorded payload files and the user environment settings it owns.

## Build and verify

With PolyInstall v3.0.0 on `PATH`, run `tools/build-installer.ps1` with the
release version, host RID, verified compiler ZIP and a fresh work directory.
It expands the payload and builds the setup binary in the work directory’s
`dist` folder.

Run `tools/test-installer.ps1` on the matching native host with the setup
binary, release version, directory containing the matching SDK package,
and a fresh work directory. On Windows, use a clean test user. The smoke
test installs to a path containing spaces, resolves the CLI through
`PATH`, builds and runs a project through the SDK, and checks payload
and environment cleanup after uninstall.
