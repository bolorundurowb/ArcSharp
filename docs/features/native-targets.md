# Native platform targets

[M12](../roadmap.md#m12--production-backend) expands the native backend and
runs the same verification harness across four platforms.

| Platform | CLI target | LLVM triple | GitHub runner |
|---|---|---|---|
| Windows x64 | `windows` | `x86_64-pc-windows-msvc` | `windows-2025` |
| Linux x64 | `linux-x64` | `x86_64-pc-linux-gnu` | `ubuntu-24.04` |
| Linux ARM64 | `linux-arm64` | `aarch64-unknown-linux-gnu` | `ubuntu-24.04-arm` |
| macOS ARM64 | `macos-arm64` | `arm64-apple-macosx11.0.0` | `macos-15` |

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
