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
- `--verify`, `--library`, and the requested optimisation level (`-O0` to `-O3`)

It compiles the runtime to an object under `arcsharp-runtime-cache` in the local application data directory for the current user and links that object with the program.
A later compile with the same inputs reuses the object. Changing the runtime
sources, the target, optimisation level, or the verify or library flags produces a new object.

Clang uses the same requested optimisation level as the LLVM backend.

Windows objects still compile with `-g` and `-gcodeview`. Linux and macOS
library objects still compile with `-fPIC`. Caching does not change the linked
program: it has the same runtime, the same defines, and the same accounting in a
`--verify` build. Each function and data object has its own section, so the
linker can drop unused runtime code. See [Smaller native binaries](link-size.md).

`--emit-llvm` and `--check` do not compile the runtime.

## Verification

`tools/verify.ps1` still compiles and runs every sample. The first native
sample compiles the runtime; later samples reuse the cached object. The
harness still checks output, exit codes and `[arc]` accounting, including
release builds and native libraries.

On Windows x64, the full `-O2` verification harness reported 382 passed and
0 failed. A warm-cache comparison of `bench/churn.cs` and `bench/types.cs`
used one warm-up and five measured process launches per build. Both builds
optimised the generated LLVM module at `-O2`; the change also optimises the
runtime at `-O2`.

| Runtime build | Before median | After median |
|---|---:|---:|
| Release | 172.6 ms | 122.1 ms |
| Verify | 273.1 ms | 231.4 ms |

Every run printed `checksum=7199100000`; all verification runs reported
`alloc=1400360 dead=1400360 freed=1400360 live=0`. Release runs were quiet.

Alternating `-O0`, `-O2`, `-O0`, `-O2` with a fresh runtime source
copy created one object at each first level and reused both on subsequent
links, independently in release and verification mode.
