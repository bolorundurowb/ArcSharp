# Runtime object cache

The compiler still links every native program with `runtime/arc_runtime.c`.
Clang now compiles that translation unit once for each distinct set of
inputs, and later links reuse the object file.

## Why

A native build used to pass the C source to Clang on every link. The
verification harness does that for every sample, and the runtime has grown
with the core library. The C source, the target, and the `-DARC_VERIFY` and
`-DARC_LIBRARY` defines do not change from one sample to the next, so
recompiling the same translation unit added time without adding a check.

## Behaviour

On the first native link, the compiler hashes:

- the runtime source and every `.inc` file beside it
- the Clang path, the target triple, and whether the host object format is
  Windows
- `--verify` and `--library`

It compiles the runtime to an object under `arcsharp-runtime-cache` in the local application data directory for the current user and links that object with the program.
A later compile with the same inputs reuses the object. Changing the runtime
sources, the target, or the verify or library flags produces a new object.

Windows objects still compile with `-g` and `-gcodeview`. Linux and macOS
library objects still compile with `-fPIC`. The linked program is unchanged:
the same runtime, the same defines, and the same accounting in a `--verify`
build.

`--emit-llvm` and `--check` do not compile the runtime.

## Verification

`tools/verify.ps1` still compiles and runs every sample. The first native
sample compiles the runtime; later samples reuse the cached object. The
harness still checks output, exit codes and `[arc]` accounting, including
release builds and native libraries.
