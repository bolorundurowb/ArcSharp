# Native platform targets

[M12](../roadmap.md#m12--production-backend) expands the native backend and
configures the same verification harness across four platforms.

| Platform | CLI target | LLVM triple | GitHub runner | Verified |
|---|---|---|---|---|
| Windows x64 | `windows` | `x86_64-pc-windows-msvc` | `windows-2025` | Yes |
| Windows ARM64 | `windows-arm64` | `aarch64-pc-windows-msvc` | `windows-11-arm` | Pending CI |
| Linux x64 | `linux-x64` | `x86_64-pc-linux-gnu` | `ubuntu-24.04` | Yes |
| Linux ARM64 | `linux-arm64` | `aarch64-unknown-linux-gnu` | `ubuntu-24.04-arm` | Yes |
| macOS ARM64 | `macos-arm64` | `arm64-apple-macosx11.0.0` | `macos-26` | [Yes](https://github.com/bolorundurowb/ArcSharp/actions/runs/47576012092/job/145849374523) |

The CLI defaults to `windows`. The verification harness defaults to the native platform so
`pwsh -NoProfile -File tools/verify.ps1` works from the repository root.

The SDK's host runtime identifier selects the native LLVM library that the
compiler loads. Separately, the CLI target selects the object format and LLVM
backend. The driver uses the same triple for object emission and the
`clang` compile and link. Linux links the maths library for operations that
LLVM lowers to library calls. All four targets retain the same 64-bit object
layout and ARC rules.

The CI jobs compile and run every sample with ARC checking enabled. They check
output, exit codes and ARC accounting, then report failures independently for
each architecture. Platform-independent checks run once on Linux x64. A new push to a pull request cancels the previous
`Verify samples` run for that pull request, so superseded four-platform
matrices do not keep occupying runners. Tagged release runs are not cancelled.
See [Verification](../verification.md) for recorded results
and [Getting started](../getting-started.md) for native toolchain setup. The
[GitHub-hosted runner reference](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)
lists the runner architectures.

## Native LLVM on macOS ARM64

`LLVMSharp.Interop` loads its native library from the `libLLVM.runtime.<rid>`
package. The macOS ARM64 package, `libLLVM.runtime.osx-arm64` 22.1.8, is not
portable. Its `libLLVM.dylib` links against absolute Homebrew paths:

```text
/opt/homebrew/opt/z3/lib/libz3.4.16.dylib
/opt/homebrew/opt/zstd/lib/libzstd.1.dylib
```

The previous `macos-15` runner lacked those libraries and was older than the
dylib's macOS 26.0 minimum. The `macos-26` job installs Homebrew's
[`llvm@22`](https://formulae.brew.sh/formula/llvm@22), which ships LLVM 22.1.8
with dependencies managed by Homebrew. On macOS,
`ARCSHARP_LLVM_LIBRARY` selects a dylib for the object writer. The compiler
uses LLVMSharp's normal library resolution when the variable is unset.
