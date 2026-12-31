# AGENTS.md

Guidance for AI coding agents, and for people, working on ArcSharp. Read this
before changing the compiler, the runtime, the samples, or the documentation.

## What ArcSharp is

ArcSharp is a proof-of-concept compiler for a subset of C# 12. It compiles C#
source to an LLVM module, emits an object file and links it with a small C runtime to produce a
native executable that manages memory with automatic reference counting (ARC)
instead of a garbage collector.

The compiler is written in C# 12 on .NET 11. Clang compiles the runtime as one translation unit. The
native CI matrix includes Windows x64, Linux x64, Linux ARM64 and macOS ARM64.
See `docs/features/native-targets.md` for the macOS LLVM setup.

The project values a small, provably balanced ARC model over performance or
breadth. When a change has to choose between "simple and correct" and "fast or
clever", choose simple and correct, and record the optimisation in
`docs/roadmap.md`.

The direction of the project is that roadmap, not an open-ended C# compiler.
Roslyn is the frontend. A new language feature is lowered from Roslyn, not by
growing a parser. The ownership tree is the intermediate representation; stock
CIL is not a stage, because it drops the lifetime facts the memory model
needs. A proved lifetime skips retain and release on the existing header, and
everything else stays reference-counted. Finalisers run at the last strong
release. `ARC3100` warns on a visible cycle, the program still compiles, and
an ignored warning leaks. The compatibility target bounds the language and
libraries. Do not start work outside that target.

## Quick start

### Prerequisites

- The .NET 11 SDK. `global.json` pins the repository to the newest installed
  11 SDK (`rollForward` is `latestMinor`) and does not roll forward to .NET 12
  or later. Do not change the target framework or the pin unless the task asks
  for it.
- LLVM `clang` and the native C toolchain. On Windows, the examples use the standard path
  `C:/Program Files/LLVM/bin/clang.exe`, and Clang uses the Microsoft linker.
  On Linux, use the distribution's C development toolchain. On macOS, install
  the Xcode Command Line Tools.
- PowerShell 7. The harness also runs on Windows PowerShell 5.1.

### Commands

```powershell
# Build the compiler
dotnet build -c Release

# Compile and run one program (writes <name>.obj, <name>.exe and <name>.pdb).
# --verify builds the accounting, checks and [arc] line into the runtime; omit it for a quiet release build.
dotnet bin/Release/net11.0/arcsharp.dll samples/inherit.cs -o $env:TEMP\inherit `
  --target windows --clang "C:/Program Files/LLVM/bin/clang.exe" `
  --runtime runtime/arc_runtime.c --verify --run

# Emit LLVM IR only, for inspection
dotnet bin/Release/net11.0/arcsharp.dll samples/inherit.cs -o $env:TEMP\inherit --emit-llvm

# Run the full verification suite (the project's only test gate)
powershell -ExecutionPolicy Bypass -File tools\verify.ps1
```

Pass `-o` with a path under `%TEMP%` while experimenting. Without `-o`, output
files are written next to the current directory using the first input's name.
`*.ll`, `*.exe`, `*.obj`, `bin/`, and `obj/` are git-ignored, but do not leave
stray artefacts in `samples/`.

Compiler command-line options (see `src/Program.cs`):

| Option | Meaning |
|---|---|
| `<file.cs> [more.cs ...]` | One or more inputs; their types are merged into one program |
| `-o <base>` | Output base path, without an extension |
| `--target <name>` | `windows` (default), `linux-x64`, `linux-arm64`, or `macos-arm64`. |
| `--emit-llvm` | Stop after writing the `.ll` file |
| `--dump-ownership` | Print ownership classifications and moves to stderr |
| `--clang <path>` | Select the Clang executable used for linking. Defaults to `clang` on `PATH` |
| `--run` | Run the produced executable |
| `--runtime <path>` | C runtime source, default `runtime/arc_runtime.c` |
| `--no-bounds` | Omit array bounds checks |
| `--verify` | Build the runtime with `-DARC_VERIFY`: accounting, checks, leak report and the `[arc]` line. The harness uses it |
| `-Werror` | Treat warnings as errors |

The compiler writes progress lines such as `[arcsharp] wrote ...` to **stderr**.
Program output goes to stdout. The runtime's ARC accounting line also goes to
stderr, but only in a `--verify` build. Scripts that invoke the compiler must not treat stderr as failure; see
how `tools/verify.ps1` captures both streams.

## Repository map

| Path | Responsibility |
|---|---|
| `src/Program.cs` | Command-line parsing |
| `src/Driver/Compilation.cs` | Orchestrates lowering, emission, and the Clang invocation |
| `src/Frontend/` | Roslyn compilation and the lowering into the bound tree |
| `src/Diagnostics/Diagnostic.cs` | Diagnostic records |
| `src/Syntax/Kinds.cs` | `LiteralKind` and `RefKind` |
| `src/Binding/Symbols.cs` | `TypeSymbol`, `FieldSymbol`, `MethodSymbol`, layout and name mangling |
| `src/Binding/BoundTree.cs`, `src/Binding/OperatorKind.cs` | Typed bound-tree nodes and operators consumed by the emitter |
| `src/Binding/DefiniteAssignment.cs` | Conservative read-before-assignment analysis (warning `ARC2100`) |
| `src/Binding/CycleAnalysis.cs` | Strong-field graph and strongly connected components (warning `ARC3100`) |
| `src/CodeGen/Emitter.cs` | Builds and verifies the LLVM module through LLVMSharp, with every ARC operation woven in |
| `src/CodeGen/LlvmObjectWriter.cs` | Optimises the LLVM module and writes the object file |
| `runtime/arc_runtime.c` | Runtime entry point, object layout, ARC, exceptions, arrays, reflection and diagnostics |
| `runtime/arc_decimal.inc` | Decimal arithmetic, conversions and formatting |
| `runtime/arc_strings.inc` | UTF-16 strings, text formatting and console output |
| `ref/ArcSharp.References/` | Reference assembly Roslyn binds against. Copied beside the compiler |
| `corelib/Exceptions.cs` | The `System` exception classes, as C# source. The build embeds it in the compiler, and every compilation parses it with the user files. `Exception.Message` must stay the first field (the runtime writes it at offset 24) |
| `ref/ArcSharp.References.Check/` | Checks what Roslyn accepts and rejects against that assembly |
| `analyzers/ArcSharp.Diagnostics/` | Shared `ARC3xxx` ids and messages, with no Roslyn dependency |
| `analyzers/ArcSharp.Analyzers/` | Roslyn analyser for `ARC3001` and `ARC3100` |
| `analyzers/ArcSharp.Analyzers.Tests/` | xUnit tests that run the analyser over in-memory compilations |
| `samples/*.cs` | Test programs; each one is run by `tools/verify.ps1` |
| `samples/negative/*.cs` | Programs that must be rejected with a specific diagnostic |
| `bench/` | Workloads compiled by both ArcSharp and the .NET GC runtime. Not part of `tools/verify.ps1` |
| `tools/verify.ps1` | End-to-end verification harness |
| `tools/compare-gc.ps1` | Peak memory and GC pause comparison. See `docs/features/gc-comparison.md` |
| `tools/build-windows.ps1` | Convenience script: build and compile one file |
| `tools/env.ps1` | Environment variables and LLVM on `PATH` |
| `README.md` | Landing page |
| `docs/` | User guides, architecture, roadmap, verification results, and the logo (see "Documentation" below) |

`ArcSharp.csproj` excludes `samples/**/*.cs`, `bench/**/*.cs`,
`analyzers/**/*.cs`, and `ref/**/*.cs` from compilation, so those files are
never built as part of the compiler. The reference assembly is its own
project. Keep it that way.

## The compiler pipeline

```
.cs files -> Roslyn -> lowering (bound tree, layouts, vtables)
          -> DefiniteAssignment (warnings) -> Emitter (LLVM module)
          -> LLVM C API (module -> object) -> clang (object + arc_runtime.c -> executable)
          -> run -> [arc] accounting on stderr (--verify builds only)
```

Roslyn parses and binds every file against `ref/ArcSharp.References`, and the
lowering in `src/Frontend` builds the bound tree. `using` directives are
honoured, and a namespace is part of a type's identity. A global
`using System` is added so `Console` resolves without one.

The verification baseline, the lifetime pass, deterministic finalisers, and
exceptions have landed, and so has M6, the ordinary C# surface. The
[Roadmap](docs/roadmap.md) records M1 through M20 as complete. A defect in
the emitter or the runtime may still
be fixed. A defect in binding is fixed in the Roslyn lowering.

### Adding or changing a language feature

Follow the milestone order in the roadmap. Lower new language features from
Roslyn operations in `src/Frontend`.

When a change does touch the current pipeline, work through this list in order:

1. **Lowering**: handle the Roslyn symbol or `IOperation` in `src/Frontend`,
   produce a bound node from `BoundTree.cs`, and type-check it. An operation
   the lowering does not handle reports `ARC3001`. Report other errors with a
   diagnostic code (see "Diagnostics").
2. **Definite assignment**: if the feature reads or writes locals, or changes
   control flow, update `DefiniteAssignment.cs` so the analysis stays
   conservative.
3. **Emitter**: add a case to `EmitStmt` or `EmitR` and follow the ARC rules
   below exactly.
4. **Runtime**: if new runtime support is needed, add the C function **and**
   its matching LLVM function declaration in `Emitter.EmitRuntimeDecls`.
5. **Sample and harness**: add a sample and an `Invoke-Sample` line (see
   "Testing").
6. **Documentation**: update `docs/language-reference.md`, the status in
   `docs/architecture.md` and `docs/roadmap.md`, `docs/verification.md`, and
   `README.md` (see "Documentation").

**Unhandled nodes fail silently. This is the most important pitfall in the
codebase.**

- The lowering's unknown-operation path must report `ARC3001`. A missing case
  that returns an empty block or a null literal drops the statement.
- `Emitter.EmitR` returns the constant `"0"` for an unknown bound expression,
  and `Emitter.EmitStmt` has no default case.

So a new node that is missing from one of these switches can compile cleanly
and still produce a wrong program. After adding a node, confirm that it reaches
the emitter. Inspect the `.ll` output with `--emit-llvm`, and make sure a sample
checks the program's observable output.

## Invariants you must preserve

### ARC ownership rules

These rules are what keep every sample at `live=0`. They are described in
`docs/architecture.md` section 4, and the emitter applies them as follows.

- **Reference expressions yield an owned (+1) value by default.** `new`
  and reference-returning calls already return +1. Shared reads retain to
  +1. The lifetime pass can prove a borrow for a limited use or move a
  local's existing +1 and clear its slot.
- **A +1 value is consumed exactly once.** Storing it in a local, field, or
  array element transfers ownership with `arc_assign_take`, which releases the
  slot's old value and does not retain the new one. Returning it hands it to
  the caller. Anything else is a temporary.
- **Temporaries are released at the end of the full statement.** The emitter
  records them in `_stmtTemps`. Each statement takes a `mark`, emits its
  expressions, and calls `ReleaseTemps(mark)`. A new emit path that produces a
  reference temporary must add it to `_stmtTemps` unless ownership was
  transferred or the lifetime pass proved a borrow.
- **Exceptions unwind through a pending flag.** `throw` stores the exception in
  the thread-local `arc_exception` through `arc_set_exception`. Null, bounds, division and overflow tests are inline
  and call their runtime helper only on failure (`EmitFailureCheck`). After every other call and runtime check that can
  fail, the emitter calls `EmitPendingCheck`, which releases `_stmtTemps`, the
  open pin lists and the struct temporaries, then branches to the nearest
  handler or to `func.unwind`. An owned value that is in flight and not yet in
  `_stmtTemps` (a new object while its constructor runs, the value of a store
  while its target is evaluated, the left operand of a concatenation, the
  operand of a failing cast) must be added to `_stmtTemps`, or passed as
  `extra`, before anything that can throw. Wrap call pins in
  `BeginPins`/`EndPins`, not in a bare list. `try` and `using` are regions: use
  `EmitProtected` for a body whose cleanup must run on every path.
- **Reference-typed locals start as null and are released at `func.exit`.**
  Every `return` stores its value in `%retval` and branches to `func.exit`; do
  not emit a `ret` anywhere else.
- **Use the right store primitive.** `arc_assign_take` stores a value that is
  already +1. `arc_store_strong` retains and then stores a value that is
  borrowed. `arc_store_weak` and `arc_load_weak` handle weak slots;
  `arc_load_weak` returns +1 or null.
- **Destructors and finalisers.** The emitter generates `<Type>__deinit` for
  every class. It releases each strong reference field and clears each weak
  field. This is generated teardown, not a C# finaliser. `arc_release` calls
  `arc_destroy` when the strong count reaches zero. For each dying object,
  `arc_destroy` runs the user finaliser chain (`TypeInfo.finalizer`, derived
  before base) and then `__deinit`, on the releasing thread. A release that
  reaches zero during `__deinit` is queued on a worklist, not recursed, so do
  not add a recursive release path. A release made by user code drains the
  worklist at once, so a finaliser's own releases finalise at that statement.
  While the chain runs the runtime holds `strong` at `ARC_FINALISE_BIAS`, and a positive count after removing that bias aborts the process (`ResurrectionException`, exit code 70).
  `~T()` is accepted on classes only. `GC.SuppressFinalize` sets a flag bit in
  the weak word, and `GC.ReRegisterForFinalize` stays rejected.
- **Confined objects use non-atomic counts; published objects use synchronised counts.** Preserve the [publication](docs/features/parallel-tasks-publication.md) and [safe acquisition](docs/features/parallel-tasks-safe-acquisition.md) protocols. Publish reachable graphs before workers observe them, keep shared mode permanent, coordinate shared slot acquisition and replacement, and keep pending exceptions and destruction worklists thread-local.

Over-retaining is acceptable. Eliding ARC operations requires a lifetime
proof that preserves destruction timing. Every heap object keeps the same
header, and the emitter uses ordinary ARC wherever the pass cannot prove a
lifetime.

### Object layout

The layout uses uniform 8-byte slots and must stay identical in the emitter,
the symbols, and the runtime.

| Object | Layout (byte offsets) |
|---|---|
| Header (all heap objects) | `strong` at 0, `weak` at 8, `TypeInfo*` at 16. The weak word holds the weak count in its low 32 bits, the "finalisation suppressed" flag at bit 32, the "finaliser running" flag at bit 33, and the shared flag at bit 34. Only the runtime touches those bits |
| Class instance | Field `i` at `24 + 8 * i` (`FieldSymbol.ByteOffset`) |
| Struct value | Field at `ByteOffset` (`8 * i` when no earlier field is a struct; a nested struct spans several slots); size is `HeapSize` bytes (whole 8-byte slots) |
| Array | Length at 24, element `TypeInfo*` at 32, exact element-type identity at 40, elements at 48 |
| String | UTF-16 code-unit count at 24, length-delimited UTF-16 code units at 32 |
| `WeakReference<T>` | One weak slot at 24 |
| Delegate | One handler node: target at 24, function address at 32, next node at 40. A multicast delegate is an immutable list of nodes |

`TypeInfo` has twelve fields: name, instance size, deinit, vtable, vtable
length, itable, itable length, base, strong-slot metadata, slot count,
finaliser chain (a function pointer, or null), and optional reflection metadata.
The slot record (`ArcSlot`) is a strong reference or an inline struct. It is
declared in two places that must match: the `%TypeInfo` and `%ArcSlot` types
emitted at the top of every module in `Emitter.Emit`, and `struct TypeInfo`
and `struct ArcSlot` in `runtime/arc_runtime.c`. Change both together or
neither. When documentation shows a different layout, the code is correct;
update the documentation.

Symbol names in the IR are useful when you read `.ll` files: methods are
`<Type>__<Name>__<paramCount>`, constructors are `<Type>__ctor__<paramCount>`,
static fields are `@<Type>__sf__<Name>`, type descriptors are `@<Type>__ti`,
destructors are `@<Type>__deinit`, and a `~T()` body is `<Type>__$finaliser__0`
with its chain function `@<Type>__finalisers`.

### Runtime boundary

- Each runtime function called from IR needs a `declare` in
  `EmitRuntimeDecls`, with a signature that matches the C definition: `ptr` for
  object pointers, `i64` for `intptr_t`, `i32` for C `int`. A mismatch compiles
  and links but corrupts arguments at run time.
- A null dereference, an index out of range, an invalid class cast, a
  division by zero, an array type mismatch, and a negative array length raise
  exceptions through `arc_raise`. A failed allocation prints
  `OutOfMemoryException` and exits with code 70. The classes come from `corelib/Exceptions.cs`, and the order in
  `Emitter.RuntimeExceptionTypes` must match the `ARC_EXC_*` enum in the
  runtime. An exception that nothing catches prints `Unhandled exception.`,
  calls `arc_report()`, and exits with code 70. A finaliser that resurrects
  its object calls `arc_report()` before exiting with code 70. An ARC
  checking mode violation prints its diagnostic and exits with code 70.
  A finaliser that throws is reported and ignored.
- `arc_report()` prints `[arc] alloc=A dead=D freed=F live=L` to stderr at the
  end of `Main`, but only in a `--verify` build (`-DARC_VERIFY`). The harness
  depends on that exact format. Do not change it without updating
  `tools/verify.ps1`. `ARC_STATS=1` prints
  `[arc-stats] retain=R release=S` on the following line. That line is not
  part of the harness format.
- Accounting counters go through `ARC_ACCOUNT(...)`, and every function that
  exists only for verification has an empty or minimal stub in the `#else`
  branch of `ARC_VERIFY` in `runtime/arc_runtime.c`. A new verify-only function
  needs a matching stub, or a release build fails to link. Anything that changes
  program output or exit codes must stay outside `ARC_VERIFY`.
- Keep the runtime portable C with only the standard library. It is compiled
  with Clang in CI.
- Windows x64 uses the LLP64 model: C `long` is 32 bits there, while it is 64
  bits on Linux. Never use `long` or `%ld` for a C# `long` or for a pointer-sized
  value. Use `intptr_t` or `long long`, and format with `%lld` after a cast to
  `long long`.

### Source compatibility with Roslyn

ArcSharp source should also be valid C# that the normal .NET toolchain
accepts. Cycle breaking uses the standard `System.WeakReference<T>` for this
reason. Do not invent non-standard syntax.

### Diagnostics

Each diagnostic has a stable code and a severity (`Diagnostic` in
`src/Diagnostics/Diagnostic.cs`). The driver fails compilation when the error count is non-zero;
warnings fail it only with `-Werror`.

| Range | Stage | Codes in use |
|---|---|---|
| `CS` | Roslyn | C# syntax, binding and type checking |
| `ARC2xxx` | ArcSharp compiler | `ARC2001` binding or lowering failure, `ARC2002` unresolved lowered member or parameter, `ARC2011` invalid `using` resource, `ARC2012` abstract class instantiation, `ARC2013` generic specialisation, `ARC2015` managed-reference lifetime, `ARC2016` finaliser stores `this`, `ARC2017` dynamic access no program class can satisfy, `ARC2018` library type in a reserved namespace, `ARC2050` no entry point, `ARC2100` definite assignment (warning) |
| `ARC3xxx` | Shared catalogue | `ARC3001` unsupported construct (error), `ARC3100` possible strong cycle (warning), `ARC3200` a `GC` call that does nothing (info). `ARC3300` is reserved in the catalogue for a planned rule; do not allocate `ARC3xxx` for other errors. |

Never renumber or reuse an existing code. The former lexer and parser ranges
are retired and stay reserved. A new ArcSharp diagnostic gets a new code in
the applicable active range. Definite-assignment warnings point to the
enclosing method because bound nodes do not carry source positions.

## Testing

`tools/verify.ps1` is the only test gate. GitHub Actions runs it on Windows x64,
Linux x64, Linux ARM64 and macOS ARM64 for pull requests targeting `master`.
The harness builds the compiler and
compiles every sample with clang. It runs each executable and
checks three things:

1. The program's stdout contains an expected substring.
2. The complete `[arc]` line matches the expected `alloc`, `dead`, `freed`, and `live` counts.
3. The executable returns the expected exit code, which defaults to zero.

It also compiles the must-fail samples and checks the expected diagnostic code,
checks that `ARC3100` appears for the leaking cycle samples and not for the
broken ones, runs the analyser's xUnit project with `dotnet test`, and runs
`ref/ArcSharp.References.Check` against the reference assembly.

Run it after every change to the compiler or the runtime. All samples must
pass. `cycle_strong` and `cycle_struct` are expected to report `live=2`; those
leaks are deliberate. Cycles are a closed decision: `ARC3100` warns, the
program stays legal, and an ignored warning leaks, including when the cycle
comes from a library. Do not turn `ARC3100` into an error, and do not add a
cycle collector. `WeakReference<T>` is how a cycle is broken.

When you finish a milestone in `docs/roadmap.md`, re-run
`powershell -ExecutionPolicy Bypass -File tools\compare-gc.ps1 -Runs 5` and add
the new medians to the table in `docs/features/gc-comparison.md`, in the same
change. This applies to every `M*` section. The comparison is not part of
`tools\verify.ps1`, so it does not replace the harness run.

### Adding a sample

1. Add `samples/<name>.cs`, with a supported `static Main` entry point.
   Print a distinctive line that proves the feature worked, not only that the
   program ran.
2. Add a line to `tools/verify.ps1`:

   ```powershell
   Invoke-Sample <name> "alloc=A dead=D freed=F live=L" "<expected stdout substring>" @("<name>")
   ```

   For a multi-file sample, list every file, as `multifile` does.
3. Run the harness, then copy the **actual** alloc, dead, and live counts and the
   output into the table in `docs/verification.md`.

### Reading ARC accounting

| Symptom | Usual cause |
|---|---|
| `live` greater than expected | A missing release: a temporary not added to `_stmtTemps`, a local not released, or a missing destructor field |
| A crash, or `dead` and `freed` counts that make no sense | A double release, or a +1 value consumed twice |
| Exit code 70 and `Unhandled exception.` | An exception reached the end of `Main`; the `[arc]` line is still printed in a `--verify` build, and `live` should be 0 |
| Exit code 70 and another message | A finaliser resurrected its object, or checking mode found a violation |
| No `[arc]` line | The program was built without `--verify`, the program crashed before `Main` returned, or the build failed before anything ran |
| The output is wrong but `live=0` | Often a node the binder or emitter dropped silently; inspect the `.ll` |

The clang warning `overriding the module target triple ... [-Woverride-module]`
is expected and harmless.

### Honesty about verification

Report only what was actually run. If the .NET 11 SDK or clang is not available
in your environment, say that the harness could not be run. Never write
accounting numbers or "passed" into `docs/verification.md` or a commit message
without a real run. Report which platforms ran the harness. CI exercises the
LLVM C API and clang path on each platform.

## Code style

Follow `.editorconfig`. The points that matter most:

- CRLF line endings, UTF-8, four-space indentation, and a final newline.
- Braces on their own lines, and braces required for every control block
  (`IDE0011` is a warning).
- File-scoped namespaces that match the folder (`ArcSharp.Binding` for
  `src/Binding`; `IDE0130` is a warning).
- `var` when the type is apparent; keyword types (`int`, `string`) instead of
  BCL names.
- Private fields are `_camelCase`. Interfaces start with `I`.
- Name C# test methods in PascalCase and describe the scenario and expected
  behaviour, for example `ReportsArc3100WhenEventHandlerCapturesPublisher`.
- Nullable reference types are enabled. Do not suppress warnings with `!`
  unless the value is guaranteed non-null.
- Target C# 12 and .NET 11. Do not use C# syntax newer than C# 12.
- The compiler references `Microsoft.CodeAnalysis.CSharp` 4.8.0, the same
  version as the analyser. Do not add any other package unless the roadmap
  says so. The backend uses the repository's pinned LLVMSharp interop package.
  `analyzers/ArcSharp.Diagnostics` stays free of Roslyn.

Match the surrounding code. Use the emitter's LLVM builder helpers to create
instructions and update basic-block termination state. Use `Label` to position
the builder in a block.

Comments should explain constraints that the code cannot show, such as an LLVM
quirk, an ARC invariant, or a runtime layout dependency. Do not restate what
the code does.

## Documentation

For every feature you implement, add a feature document under `docs/features/`
in the same change and link it from `docs/README.md`. Record the implementation
decisions and why they were made, including relevant constraints, trade-offs,
and how the behaviour is verified.

For every feature addition, change or removal, update the affected documentation
website pages under `site/content/` in the same change as the implementation and
the guides under `docs/`. Keep supported APIs, examples, limits and milestone status
consistent across both. When adding or moving a website page, update links and
navigation in `site/.vitepress/config.mts` as needed. Run `npm run build` from
`site/` and check that the affected pages are reachable before marking the change complete.

The documentation lives in `docs/`, with `docs/README.md` as its index.
`README.md` at the root is the landing page, and this file stays at the root
for tools that look for it there.

| Document | Update it when |
|---|---|
| `README.md` | The feature summary, the status, the prerequisites, or the quick-start commands change |
| `docs/getting-started.md` | The prerequisites, the build steps, or the first-run output change |
| `docs/language-reference.md` | A language feature is added, a difference from .NET changes, or a known issue is found or fixed |
| `docs/memory-model.md` | The user-visible lifetime rules or `WeakReference<T>` support change |
| `docs/cli-reference.md` | A command-line option, an output file, or an exit code changes |
| `docs/diagnostics.md` | A diagnostic code or message is added or changed |
| `docs/troubleshooting.md` | A new failure mode and its fix are known |
| `docs/architecture.md` | The lowering of the subset (section 6), the unsupported list (section 7), the status table (section 8), the object model, or the ARC rules change |
| `docs/roadmap.md` | A milestone is done (move it to "Where we are"), or the plan changes |
| `docs/verification.md` | Samples are added or changed, or the harness is re-run with different results |

Every example program in the user guides must compile and run with the
current compiler. When you change behaviour, re-run the affected examples and
update the output shown on the page. When a known issue is fixed, remove it
from `docs/language-reference.md` and from the defect list in the roadmap's
M2 milestone.

Write prose in UK English (for example "finalisation", "behaviour",
"recognise"). Keep established identifiers and external API names as they are
(`Initializer`, `WeakReference`). Use plain, complete sentences.

## Current limits

The [compatibility target](docs/roadmap.md#compatibility-target) is the language surface the project is aiming at. Do not treat it as implemented, and do not start work outside it. Do not assume that these work today. Each is unimplemented or deliberately limited:

- Generic `static abstract` methods, generic interface methods on structs, and
  types nested in generic types (`ARC3001`)
- Exception filters, throw expressions, and any exception type outside
  `corelib/Exceptions.cs`
- Self-containing inline structs, `using` on a struct resource, and ref
  locals outside ordinary block declarations (`ARC3001`)
- Record structs, generic records, records with a struct or array member,
  collection initialisers, and object initialisers on structs (`ARC3001`)
- Boxing a primitive, an enum or a nullable primitive, and `??=` (`ARC3001`)
- Non-virtual field-like events on classes and delegates over method groups and lambdas work. Custom accessors, virtual, abstract, override and extern events, and events on interfaces or structs report `ARC3001`.
- A delegate cannot bind to a library method or a struct instance method (`ARC3001`), and a lambda cannot take a `ref` or `out` parameter (`ARC3001`)
- Anonymous methods, async lambdas, async local functions,
  async iterators, `async void`, and async or iterator methods in structs.
  See [Async methods and tasks](docs/features/async.md) for the supported awaitables and expression positions.
- `dynamic` binds at compile time to members of the program's own classes
  (see [Limited `dynamic`](docs/features/dynamic.md)). Operators, indexers,
  constructors, delegate invocation, `await`, named or `ref` arguments, explicit
  type arguments and conversions to primitives, strings or interfaces report
  `ARC3001`. A member no program class has reports `ARC2017`, and a receiver of
  another class raises `RuntimeBinderException`.
- Unsafe code outside [scoped pointers and `fixed`](docs/features/unsafe-pointers.md),
  including pointer escapes, casts, fixed-size buffers and function pointers
  (`ARC3001`)
- Null safety: a trailing `?` is accepted and ignored
- Reassigning a reference-typed parameter (rejected by the binder)
- Any BCL beyond the [process and console APIs](docs/features/process-and-console.md), the strings and formatting APIs
 listed in the language reference, `WeakReference<T>`, the collections in
 `corelib/Collections` (with generic enumeration), LINQ to objects in
  `corelib/Linq`,
  the tasks and asynchronous disposal APIs in `corelib/Tasks.cs` and
  `corelib/AsyncDisposable.cs`, `decimal` arithmetic and conversions (no format
  strings), [numerics](docs/features/numerics.md), [text utilities](docs/features/text-utilities.md), [collection contracts](docs/features/collection-contracts.md), [limited reflection](docs/features/reflection.md), the exception
  types in `corelib`, the [file, text](docs/features/files-and-text.md) and [time and JSON](docs/features/time-and-json.md) APIs, the [parallel task and Interlocked APIs](docs/features/parallel-tasks.md), [synchronisation and concurrent collections](docs/features/synchronisation.md), [data transformation](docs/features/data-transformation.md), [networking](docs/features/networking.md), and the `GC` calls
  `SuppressFinalize`, `Collect` and `WaitForPendingFinalizers`
- Direct OS thread management and threading APIs outside the documented worker-pool subset

The Roslyn analyser in `analyzers/ArcSharp.Analyzers` flags the unsupported
constructs and possible strong cycles from an ordinary `dotnet build`. It does
not replace compiler diagnostics. The compiler has to report the same rules,
because the analyser is optional. `ARC3xxx` is the shared catalogue.

The known-issues table of `docs/language-reference.md` records defects found
outside this list.

See `docs/roadmap.md` for the milestone that delivers each item and the order
of the milestones.

## Git workflow

- New branch names must start with `ft/` for features, `bg/` for bug fixes,
  `doc/` for documentation, or `ch/` for other changes. These are the only
  allowed branch prefixes.
- Make small commits, each grouped by one effect on the code.
- Commit messages use a type prefix and a lower-case summary:
  `ft:` feature, `ch:` change, `bg:` bug fix, `doc:` documentation, `tst:` tests.
  Example: `bg: stop verify.ps1 aborting on compiler stderr output`. When a
  GitHub issue exists, use its number as the prefix instead (`#12: ...`).
- Do not add AI tool attribution: no `Co-authored-by` trailers, and no
  "made with" lines that name an assistant or a tool.
- Never commit generated files (`*.ll`, `*.exe`, `*.obj`, `bin/`, `obj/`) or
  IDE folders (`.idea/`).
- Run `tools\verify.ps1` before committing a compiler or runtime change.
- Do not commit or push unless the person you are working for has asked you to.
