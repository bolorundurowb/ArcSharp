<p align="center">
  <img src="assets/logo.svg" alt="ArcSharp" width="360">
</p>

# ArcSharp documentation

ArcSharp compiles a subset of C# 12 to native executables for Windows x64,
Linux x64, Linux ARM64 and macOS ARM64. Roslyn binds the source, ArcSharp
lowers it to a bound tree with ownership information, and LLVM emits native
object files. Reference counting destroys an object at its last strong
release. [Architecture](architecture.md) · [Native verification](verification.md#native-target-checks)

ArcSharp is a proof of concept. See the [language reference](language-reference.md)
for supported constructs and known issues.

## Using ArcSharp

| Guide | What it covers |
|---|---|
| [Install a release](features/releases.md#install-a-release) | Use the published compiler and SDK |
| [What to build with ArcSharp](https://bolorundurowb.github.io/ArcSharp/why-arcsharp#what-to-build-with-arcsharp) | Native engines, project ideas, implementation boundaries and suggested measurements |
| [Getting started](getting-started.md) | Install the prerequisites, build the compiler, and run your first program |
| [Language reference](language-reference.md) | The supported C# subset, how it differs from .NET, and known issues |
| [Memory model](memory-model.md) | When objects die, why cycles leak, `WeakReference<T>`, and the finalisation contract |
| [Command-line reference](cli-reference.md) | Every compiler option, the files it writes, and its exit codes |
| [Diagnostics](diagnostics.md) | Every error and warning code, and what to do about each |
| [Troubleshooting](troubleshooting.md) | Build failures, crashes, leaks, and wrong output |
| [Agent skills](../skills/README.md) | Guidance for AI coding assistants and skill installation |

## Working on ArcSharp

| Document | What it covers |
|---|---|
| [Architecture](architecture.md) | The pipeline as it is today, the object layout, the ARC rules, and the decisions that bound the direction |
| [Roadmap](roadmap.md) | M1–M20 are complete. M21 plans freestanding and bare-metal support. |
| [Verification](verification.md) | The test harness and the results of the latest recorded run |
| [`analyzers/`](../analyzers/) | The Roslyn analyser, the shared `ARC3xxx` catalogue, and their xUnit tests |
| [`AGENTS.md`](../AGENTS.md) | Contributor guide: the invariants you must preserve and the change checklist |

## Feature implementation

- [NuGet analyser package](features/analyser-package.md)
- [Runtime cost investigation](features/runtime-costs.md)
- [Runtime optimisation follow-up investigations](features/runtime-cost-followups.md)
- [ARC checking mode](features/arc-checking-mode.md)
- [Release allocation sites and verification costs](features/release-allocation-sites.md)
- [Retain and release statistics](features/arc-statistics.md)
- [M2 verification baseline](features/verification-baseline.md)
- [Lifetime classification, borrows and moves](features/lifetime-reads-and-moves.md)
- [Confined allocation lifetimes](features/confined-allocation-lifetimes.md)
- [Discarded assignments and stable reads](features/discarded-assignments.md)
- [Deterministic finalisers](features/finalisers.md)
- [Exceptions](features/exceptions.md)
- [Empty teardown and interface tables](features/empty-teardown.md)
- [Post-test loops, loop branches, and array iteration](features/do-while.md)
- [Numeric updates](features/increment.md)
- [Bitwise operators and shifts](features/bitwise.md)
- [Checked arithmetic](features/checked.md)
- [Operator overloads and member declarations](features/operators-members.md)
- [Named, optional and parameter-array arguments](features/arguments.md)
- [Properties and indexers](features/accessors.md)
- [Updates through accessors](features/accessor-updates.md)
- [Extension methods and partial types](features/extensions-partial.md)
- [Static constructors](features/static-constructors.md)
- [Enums](features/enums.md)
- [Base interfaces](features/base-interfaces.md)
- [Struct parameters and return values](features/struct-calls.md)
- [Struct storage](features/struct-storage.md)
- [Struct interfaces, boxing and printing](features/struct-interfaces.md)
- [Patterns and switch guards](features/patterns.md)
- [Conditional values](features/conditional-values.md)
- [Overloaded storage updates](features/operator-updates.md)
- [Nullable values](features/nullable-values.md)
- [Generic interface variance and constraints](features/generic-variance.md)
- [Generic methods in virtual dispatch, and static abstract members](features/generic-dispatch.md)
- [Object initialisers](features/object-initialisers.md)
- [Record classes](features/records.md)
- [Decimal](features/decimal.md)
- [Constant-label switch statements](features/switch-statement.md)
- [Lambdas and captures](features/lambdas.md)
- [Nested closures and local functions](features/nested-closures.md)
- [Delegates](features/delegates.md)
- [Events](features/events.md)
- [Core library sources](features/core-library.md)
- [Reachable lowering](features/reachable-lowering.md)
- [Strings and formatting](features/strings.md)
- [Collections](features/collections.md)
- [Collection enumeration](features/collection-enumeration.md)
- [Enumerable foreach](features/enumerable-foreach.md)
- [Iterators](features/iterators.md)
- [LINQ and anonymous types](features/linq.md)
- [Async methods and tasks](features/async.md)
- [Async timers and external completion](features/async-timers.md)
- [Cancellation and task composition](features/cancellation-and-task-composition.md)
- [Overlapped file operations](features/async-files.md)
- [Array-backed Memory<T>](features/memory.md)
- [Managed references](features/array-ref-locals.md)
- [Spans and stack allocation](features/array-spans.md)
- [Limited reflection](features/reflection.md)
- [Limited `dynamic`](features/dynamic.md)
- [Scoped pointers and `fixed`](features/unsafe-pointers.md)
- [LLVM C API object writer](features/llvm-c-api.md)
- [LLVM optimisation pipeline](features/optimisation-pipeline.md)
- [Verify build mode](features/verify-build-mode.md)
- [Compiler server](features/compiler-server.md)
- [Shared CI checks](features/shared-ci-checks.md)
- [Runtime object cache](features/runtime-object-cache.md)
- [Smaller native binaries](features/link-size.md)
- [Parallel verification](features/parallel-verify.md)
- [Inline runtime checks](features/inline-runtime-checks.md)
- [Debug information and allocation stacks](features/debug-information.md)
- [Native platform targets](features/native-targets.md)
- [Cancel superseded CI runs](features/cancel-superseded-ci.md)
- [Checking source libraries](features/library-check.md)
- [Library diagnostics](features/library-diagnostics.md)
- [Source library boundaries](features/library-boundaries.md)
- [Response files and input origins](features/response-files.md)
- [ArcSharp SDK](features/arcsharp-sdk.md)
- [Local source references](features/local-source-references.md)
- [Source packages](features/source-packages.md)
- [Shared library sample](features/shared-library-sample.md)
- [Native shared libraries](features/native-shared-libraries.md)
- [Process arguments, console and environment](features/process-and-console.md)
- [Files and text](features/files-and-text.md)
- [Time and JSON](features/time-and-json.md)
- [Numerics and primitive conversions](features/numerics.md)
- [Strings, characters, Guid and regular expressions](features/text-utilities.md)
- [Arrays, memory and collection contracts](features/collection-contracts.md)
- [File and stream utilities](features/file-utilities.md)
- [JSON documents and typed serialisation](features/json-documents.md)
- [Synchronisation and concurrent collections](features/synchronisation.md)
- [Data transformation closeout](features/data-transformation.md)
- [Networking](features/networking.md)
- [TLS client transport](features/tls.md)
- [Parallel tasks: publication protocol](features/parallel-tasks-publication.md)
- [Parallel tasks: safe reference acquisition](features/parallel-tasks-safe-acquisition.md)
- [Parallel tasks: native worker pool and unwinding](features/parallel-tasks-worker-pool.md)
- [Parallel tasks and selective atomic reference counting (M17)](features/parallel-tasks.md)
- [Incremental SDK builds](features/incremental-builds.md)
- [Language server](features/language-server.md)
- [SDK, analyser and compiler releases](features/releases.md)
- [Distribution and portable archives](features/distribution.md)
- [Installer](features/installer.md)
- [Comparing ArcSharp with the .NET garbage collector](features/gc-comparison.md)

- [Shared source libraries design](features/source-libraries.md)

## Logo

The logo is in [`assets/`](assets/). `logo.svg` is the horizontal lockup and
adapts its wordmark colour to light and dark themes. `logo-mark.svg` is the
square mark on its own, for icons and avatars. The ring stands for a reference
count, and the detached dot is a reference being released.
