# Native platform targets

[M12](../roadmap.md#m12--production-backend) expands the native backend and
runs the same verification harness across three platforms.

| Platform | CLI target | LLVM triple | GitHub runner | Verified |
|---|---|---|---|---|
| Windows x64 | `windows` | `x86_64-pc-windows-msvc` | `windows-2025` | Yes |
| Linux x64 | `linux-x64` | `x86_64-pc-linux-gnu` | `ubuntu-24.04` | Yes |
| Linux ARM64 | `linux-arm64` | `aarch64-unknown-linux-gnu` | `ubuntu-24.04-arm` | Yes |
| macOS ARM64 | `macos-arm64` | `arm64-apple-macosx11.0.0` | none | No |

The CLI defaults to `windows`. The legacy `host` name remains an alias for
`linux-x64`. The verification harness defaults to the native platform so
`pwsh -NoProfile -File tools/verify.ps1` works from the repository root.

The SDK's host runtime identifier selects the native LLVM library that the
compiler loads. Separately, the CLI target selects the object format and LLVM
backend. The driver uses the same triple for object emission and the
`clang` compile and link. Linux links the maths library for operations that
LLVM lowers to library calls. All four targets retain the same 64-bit object
layout and ARC rules.

The CI jobs compile and run every sample with ARC checking enabled. They check
output, exit codes and ARC accounting, then report failures independently for
each architecture. See [Verification](../verification.md) for recorded results
and [Getting started](../getting-started.md) for native toolchain setup. The
[GitHub-hosted runner reference](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)
lists the runner architectures.

## Why macOS ARM64 is not verified

`LLVMSharp.Interop` loads its native library from the `libLLVM.runtime.<rid>`
package. The macOS ARM64 package, `libLLVM.runtime.osx-arm64` 22.1.8, is not
portable. Its `libLLVM.dylib` links against absolute Homebrew paths:

```text
/opt/homebrew/opt/z3/lib/libz3.4.16.dylib
/opt/homebrew/opt/zstd/lib/libzstd.1.dylib
```

The `macos-15` runner has neither, so `dlopen` fails and every sample crashes
with exit code 134. The library is also built for macOS 26.0, which is newer
than the runner's OS. The Windows and Linux packages have no such paths.

The macOS ARM64 target stays in the CLI because the compiler, the emitter and
`clang` all support the triple. It is unverified until a portable native LLVM
library is available for it. The candidate fixes are a self-contained
`LLVM.dylib` built in CI, or loading the Homebrew release on macOS, which would
couple the macOS object output to a different LLVM version.
