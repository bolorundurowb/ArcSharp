# Reachable lowering

The compiler still parses and type-checks the whole embedded core library on
every compilation. Lowering now fills a core library type only when a user
type, a reached method body, or the runtime needs it.

## Why

`RoslynLowering.Lower` used to walk every core library tree and fill every
type, including types a small program never uses. As `corelib/` grew, that
work ran on every sample in the verification harness and on every ordinary
compile.

Roslyn's `GetDiagnostics()` still type-checks unused core library source, so
a C# error in an unused method still fails the compile.

## Behaviour

- Types declared in user inputs are still filled even when unused. Cycle
  analysis and definite assignment still see them.
- Core library types are filled on first use, including types reached while
  lowering a method body.
- The runtime exception classes and `TypeInitializationException` are always
  filled, because the runtime and the emitter need their type descriptors.
- `--lower-all` restores the previous behaviour and lowers every core library
  type. The verification harness runs one `--check --lower-all` build so an
  unused library method still goes through lowering.

`--check` without `--lower-all` uses reachable lowering, matching a normal
compile.

## Verification

`tools/verify.ps1` compiles and runs every sample with reachable lowering,
then checks one `--lower-all` build. Sample output, exit codes and `[arc]`
accounting remain the gate. If reachable lowering drops a static allocation
that an unused library type used to make, the harness counts are updated
from that run.
