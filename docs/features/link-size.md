# Smaller native binaries

A native program contains only the parts of the runtime that it uses. On
Windows, a program without networking does not load the network and TLS
libraries.

## Behaviour

- Clang compiles each runtime function and data object into its own section.
- The linker drops every section that nothing refers to. It uses `/OPT:REF` on
  Windows, `--gc-sections` on Linux and `-dead_strip` on macOS.
- Generated functions and globals have internal linkage in the LLVM module.
  Only the entry point and the native library exports stay external, so LLVM
  can remove a generated definition that nothing uses.
- On Windows, the imports disappear with the code that used them.

These rules apply at every optimisation level, to executables and libraries.

## Limits

Linux and macOS programs still depend on OpenSSL, even when they do not use
TLS. On Linux, `--as-needed` does not help: GNU ld and gold decide which shared
libraries are needed before they discard unused sections. On macOS, the
executable still named OpenSSL when CI linked it with `-dead_strip_dylibs`.
Neither option is used.

## Decisions

- **Identical functions are not merged.** Delegate equality compares function
  addresses. Merging two methods with the same machine code would make
  different delegates equal, so Windows links pass `/OPT:NOICF`.
- **Debug information stays on.** Windows links still use `/DEBUG:FULL` and
  write a PDB. In the prototype, removing debug information reduced link time
  from about 160 ms to between 103 and 109 ms. That saving would break
  debugging and the allocation stacks described in
  [Debug information](debug-information.md).
- **The runtime stays one source file.** Sections give the linker enough detail
  to drop networking, so no build option or separate component is needed.
- **Link-time optimisation is not used or measured.** The emitter relies on
  `arc_retain` and `arc_release` being opaque calls, so that LLVM cannot move or
  remove a release that runs a finaliser. Link-time optimisation would expose
  their bodies and needs its own proof first.

## Measurements

These results are from Windows x64 with Clang 22.1.8, using release builds at
`-O2`. Link time is the median of seven runs of the compiler's own link command,
after one warm-up. Memory is the median peak working set of five runs. Sizes are
in bytes. The library row measures a C host that loads the library.

| Program | Link time before / after | Image before / after | PDB before / after | Peak memory before / after |
|---|---:|---:|---:|---:|
| Empty `Main` | 161.2 / 155.4 ms | 824,320 / 171,520 | 7,876,608 / 4,530,176 | 5,948 / 4,520 KB |
| `bench/churn.cs` | 162.9 / 152.0 ms | 826,368 / 179,712 | 7,876,608 / 4,550,656 | 38,532 / 37,236 KB |
| `bench/networking.cs` | 170.5 / 156.7 ms | 1,465,344 / 717,824 | 8,585,216 / 4,988,928 | 7,020 / 6,728 KB |
| `samples/native_lib.cs` | 167.5 / 150.0 ms | 826,880 / 170,496 | 7,847,936 / 4,460,544 | 6,180 / 4,744 KB |

Before the change, all four images imported `WS2_32.dll`, `Secur32.dll`,
`CRYPT32.dll` and `KERNEL32.dll`. Now only the networking program imports the
first three. The library exports the same eight functions as before.

A prototype measured each step separately. The table shows image sizes.

| Program | Before | Sections and dead stripping | With internal linkage |
|---|---:|---:|---:|
| Empty `Main` | 824,320 | 179,712 | 172,032 |
| `bench/churn.cs` | 826,368 | 184,832 | 179,712 |
| `bench/networking.cs` | 1,465,344 | 918,016 | 717,824 |
| `samples/native_lib.cs` | 826,880 | 179,200 | 170,496 |

The run time of churn did not change in a meaningful way: the medians were
114.2 ms before and 113.4 ms after.

## Verification

`tools/verify.ps1` checks that `samples/inherit.cs` has no network code in its
executable and that `samples/m20_tls.cs` still has it. The check looks for the
network library imports on Windows and for the runtime function `arc_tls_create`
on Linux and macOS. The existing C and
.NET hosts check library exports, and the other samples cover reflection,
virtual dispatch, delegates and runtime callbacks.

On Windows x64 the harness passed 406 checks at `-O2` and 406 at `-O0`.
`llvm-symbolizer` resolved `Program.Total` and `Program.Main` to their lines in
`samples/inherit.cs` from the stripped executable and its PDB.
