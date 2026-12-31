---
title: Architecture
description: Compiler pipeline, object header and TypeInfo layout, ARC ownership rules, the lifetime pass, and the C runtime boundary.
---

# Architecture

ArcSharp compiles C# 12 directly to native object files via Roslyn, an ownership-aware bound tree, and LLVMSharp, then links with a small portable C runtime. Stock CIL is deliberately not used as an intermediate stage because CLR IL discards the escape and last-release facts that the lifetime pass and deterministic finalisation require.

## Compiler pipeline

```text Pipeline stages
.cs source (+ embedded corelib/*.cs)
   │
   ▼
Roslyn (Microsoft.CodeAnalysis.CSharp 4.8.0)
   │  binds against ref/ArcSharp.References.dll
   ▼
Lowering (src/Frontend/)
   │  typed bound tree, layouts, vtables, itables, ARC3001
   ▼
Analysis (src/Binding/)
   │  DefiniteAssignment (ARC2100), CycleAnalysis (ARC3100),
   │  LifetimeAnalysis (borrows, moves, confined allocations)
   ▼
LLVM Emitter & Object Writer (src/CodeGen/)
   │  LLVMSharp in-process module, ARC ops, debug metadata, -O0..-O3 -> .obj / .o
   ▼
Clang + C runtime (runtime/arc_runtime.c)
   │  links native executable (+ .pdb on Windows)
   ▼
Native executable
```

### Source layout

| Directory | Responsibility |
|---|---|
| `src/Frontend/` | Roslyn compilation, symbol and `IOperation` lowering, `ARC3001` checks |
| `src/Binding/` | `TypeSymbol`, `FieldSymbol`, `MethodSymbol`, bound tree, definite assignment, cycle analysis, and lifetime pass |
| `src/CodeGen/` | `Emitter` (bound tree → LLVM module via LLVMSharp) and `LlvmObjectWriter` (optimisation pipeline + object emission) |
| `src/Driver/` | `Compilation` orchestrating frontend, emitter, object writer, and Clang |
| `runtime/` | `arc_runtime.c`, `arc_strings.inc`, and `arc_decimal.inc` |
| `corelib/` | Embedded C# sources (`Exceptions.cs`, `Collections/`, `Linq/`, `Tasks.cs`, `Span.cs`, `Memory.cs`, `AsyncDisposable.cs`) |
| `ref/ArcSharp.References/` | Reference assembly Roslyn binds against |
| `sdk/ArcSharp.Sdk/` | MSBuild SDK for `dotnet build` and `dotnet run` |
| `analyzers/` | Shared `ArcSharp.Diagnostics` catalogue, `ArcSharp.Analyzers`, and xUnit tests |

## Object layout

Every heap object uses uniform 8-byte slots and starts with the same 24-byte header:

```c ObjHeader in runtime/arc_runtime.c
typedef struct ObjHeader {
    intptr_t   strong;   // strong reference count
    intptr_t   weak;     // low 32 bits: weak count (+1 while live); bits 32-33: finaliser flags; bit 34: shared; bit 35: monitor
    TypeInfo*  type;     // pointer to static type descriptor
} ObjHeader;
```

- **Bit 32** of `weak` records `GC.SuppressFinalize`.
- **Bit 33** of `weak` marks that the finaliser chain is currently executing.

| Heap object | Layout (byte offsets) |
|---|---|
| **Header (all heap objects)** | `strong` at 0, `weak` at 8, `TypeInfo*` at 16 |
| **Class instance** | Field `i` at `24 + 8 * i` (`FieldSymbol.ByteOffset`) |
| **Struct value** | Inline at `ByteOffset` (whole 8-byte slots, no header unless boxed) |
| **Array** | Length at 24, element `TypeInfo*` at 32, exact element identity at 40, elements at 48 |
| **String** | UTF-16 code-unit count at 24, length-delimited UTF-16 code units at 32 |
| **`WeakReference<T>`** | One weak slot at 24 |
| **Delegate node** | Target at 24, function pointer at 32, next node at 40 (immutable linked list) |

### Type descriptors (`TypeInfo`)

Each emitted type has a static `TypeInfo` descriptor with 12 fields: name, instance size, generated `deinit` function, vtable pointer and length, itable pointer and length, base `TypeInfo*`, strong-slot metadata (`ArcSlot*`) and count, user finaliser chain pointer (or `NULL`), and optional reflection metadata.

## ARC ownership rules

The emitter enforces these invariants to guarantee balanced counts (`live=0` for acyclic programs):

1. **Owned (+1) by default:** `new` and reference-returning calls yield +1. Shared reads retain to +1. The lifetime pass skips retains and releases when it proves a borrow, a last-use move, or a confined allocation.
2. **Consume +1 exactly once:** storing an owned value into a local, field, or array element transfers ownership with `arc_assign_take` (releases old slot, does not retain new). Storing a borrowed value uses `arc_store_strong` (retains then stores).
3. **Statement temporaries:** unstored reference temporaries are tracked in `_stmtTemps` and released at the end of the full statement.
4. **Exception unwinding:** exceptions use a thread-local pending flag (`arc_exception`) checked after calls. Null, bounds, division and overflow checks are inline and call the runtime only on failure. On throw or a failed check, the emitter releases `_stmtTemps`, open owner pins, and struct temporaries before branching to the nearest handler or `func.unwind`. `try` and `using` run protected cleanup on every path.
5. **Single exit:** reference-typed locals start as `null` and are released at `func.exit`.
6. **Iterative destruction:** `arc_release` invokes `arc_destroy` when `strong` hits zero. `arc_destroy` runs the user finaliser chain (derived before base) and then `<Type>__deinit`. Nested zero-count releases during teardown are queued on an explicit worklist so deep graphs never overflow the stack.

In compiler server mode, embedded syntax trees, syntax-only declaration inventories and reference metadata are reused across requests. User sources, semantic models and diagnostics are evaluated for each compilation; reference metadata is refreshed when the assembly content changes.

## Lifetime pass and LLVM optimisation

The lifetime pass (`src/Binding/LifetimeAnalysis.cs`) classifies reference values before emission:

- **Borrowed reads:** stable local or parameter reads, call receivers, and non-escaping arguments skip retain/release pairs.
- **Last-use moves:** direct returns, final local initialisations, and final single-argument calls transfer the local's +1 ownership and clear its slot.
- **Confined allocations:** fresh class or array locals that never escape skip intermediate count traffic while preserving exact destruction timing.
- **Conservative fallback:** anything else stays ordinary ARC on the same object header.

The emitter caches function and global handles within each module and builds string constants from contiguous UTF-8 or UTF-16 data. The object writer releases its target machine and temporary data layout on completion or failure. During `-O1` to `-O3`, LLVM optimises the generated module in-process via LLVMSharp and verifies the optimised module. Clang compiles the cached C runtime at the same requested level. `arc_retain`, `arc_release`, and related runtime functions remain opaque external declarations so LLVM cannot reorder or elide releases that trigger finalisers.

Core library types are discovered through transitive body lowering and generic implementation resolution. The managed scheduler cleanup is included when discovery reaches the scheduler, including full lowering.

## Parallel execution

ArcSharp supports parallel tasks on a lazy four-worker native pool. Thread-confined objects use non-atomic counts. Before a worker can observe an object, the runtime publishes its reachable graph and switches its counts to synchronised operations for the rest of its lifetime. Shared reference slots coordinate reads, retains and replacement; weak promotion coordinates with finalisation. Applications must still synchronise compound mutations of shared data. The worker pool isolates pending exceptions and destruction worklists per thread and synchronises task completion. See [Parallel tasks](/delegates-and-async#parallel-tasks).

## Runtime boundary

`runtime/arc_runtime.c` (with `arc_strings.inc` and `arc_decimal.inc`) is portable C11 using only the standard library. Verification accounting, `ARC_CHECK`, `ARC_LEAKS`, and `ARC_STATS` are guarded by `#ifdef ARC_VERIFY` (enabled only with `--verify`), with minimal stubs in the `#else` branch so release builds link cleanly with zero accounting overhead.

[Native library exports](/projects-and-tooling#native-shared-libraries) use
an atomic entry flag and thread-local ownership to keep calls on a single
native thread. ARC counts are non-atomic for confined objects and synchronised for published graphs. At shutdown,
the runtime uses compiler-generated tables of static reference slots,
including references inside static structs.

For [process entry points with arguments](/core-library#process-and-console),
the native wrapper creates the managed string array and releases its
reference after the managed entry returns. Standard stream calls and
environment lookup lower to runtime helpers.

The file executor uses two lazy native worker threads, bounded request
staging and the scheduler condition variable. Managed completion records
retain stream and buffer roots until the result is applied.
