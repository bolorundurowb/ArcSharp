# ArcSharp — Architecture & Design

ArcSharp is a proof-of-concept compiler for a subset of C# 12. The compiler
that exists today replaces the .NET garbage collector with **ARC (Automatic
Reference Counting)**: every heap object has a count, and it is destroyed when
that count reaches zero. It builds an **LLVM module**, emits native object code and links against a small
**C runtime**, and produces a native executable. The CI matrix includes
Windows x64, Linux x64, Linux ARM64 and macOS ARM64. The compiler itself is written in
C# (.NET 11, LangVersion 12).

> Status: proof of concept. The compiler uses Roslyn and proves selected
> borrows and moves. The direction is a separate
> runtime, not a collector for the CLR: Roslyn at the front, an ownership tree
> rather than CIL, ARC only where a lifetime cannot be proved, deterministic
> finalisation, and the [compatibility target](roadmap.md#compatibility-target)
> rather than the whole language or framework. See
> [Current limits](#7-current-limits),
> [Decisions and remaining questions](#10-decisions-and-remaining-questions),
> and the **[Roadmap](roadmap.md)**.
>
> This document describes the compiler's internals. For the user-facing
> description of the language and the memory model, read the
> [Language reference](language-reference.md) and the
> [Memory model](memory-model.md).

---

## 1. Why ARC instead of GC

A tracing GC discovers liveness by periodically walking the object graph from
roots. ARC instead makes liveness *local and deterministic*: every object
carries a count of how many strong references point at it, the count is adjusted
as references are created and destroyed, and the object is freed the instant the
count reaches zero.

|                 | Tracing GC (.NET)                   | ARC (ArcSharp)                               |
|-----------------|-------------------------------------|----------------------------------------------|
| Reclamation     | Deferred, at collection time        | Immediate, at last release                   |
| Pauses          | Stop-the-world phases               | None (work is spread inline)                 |
| Per-object cost | Amortised                           | A counter field + retain/release traffic     |
| Cycles          | Collected automatically             | Warned, permitted, and a leak if the warning is ignored |
| Determinism     | Finalisers run later, on another thread, and may resurrect | At the last strong release, on that thread. No resurrection |

The same source, compiled both ways, is measured in
[Comparing ArcSharp with the .NET garbage collector](features/gc-comparison.md).
That run is where the peak-memory and pause claims are checked against the
ordinary .NET runtime.

The defining trade-off — and the reason GC exists — is reference cycles. Naive
ARC cannot reclaim them. The architectural decision is to warn, permit, and
document the leak. `ARC3100` warns when the type graph can form a cycle. The
program still compiles. `System.WeakReference<T>` (Section 5) is how a cycle is
broken. If the developer or a library ignores the warning, the objects leak
and that result is intended. There is no backup collector.

Every heap object uses the same header. The lifetime pass skips selected
retain and release pairs when it can prove the lifetime.
Stock CIL is not the representation that pass reads.

---

## 2. Compiler pipeline

The SDK's [source collection task](features/local-source-references.md)
evaluates opted-in library projects and writes the application and labelled
library sources to one response file.

For [source packages](features/source-packages.md), the SDK follows the
restored NuGet dependency graph, including packages that only group other
packages. Only packages with source files contribute labelled compiler inputs.

The frontend associates [origin labels](features/library-diagnostics.md) with
Roslyn syntax trees. Before lowering, the [library boundary check](features/library-boundaries.md)
examines the containing namespace of each type declaration in labelled
trees. A root namespace of `System` produces `ARC2018` and stops lowering.
Cycle and definite-assignment analysis return the
relevant type or method so the frontend can locate the declaration. The
driver filters suppressed warnings before applying `-Werror`.

In [library check mode](features/library-check.md), the frontend binds the inputs as a library. The driver returns after lifetime analysis, before creating an LLVM context.

What the compiler does today:

```
 .cs source
    │
    ▼
┌───────────┐   symbols    ┌────────────┐  bound tree ┌──────────┐
│  Roslyn   │ ───────────▶ │  Lowering  │ ──────────▶ │ Layout   │
└───────────┘              └────────────┘             └────┬─────┘
                                                         │ typed bound tree
                                                         │ + type layouts, vtables
                                                         ▼
                                                ┌───────────────┐
                                                │  ARC model    │  (ownership rules
                                                │  (in CodeGen) │   applied during emit)
                                                └──────┬────────┘
                                                       ▼
                                                ┌───────────────┐   LLVM module
                                                │ LLVM emitter  │ ───────┐
                                                └───────────────┘        │
                                                                         ▼
                    arc_runtime.c ──▶ clang ──▶ cached runtime.obj ──▶ clang ◀── program.obj
                                                    │
                                                    ▼
                                               program.exe
```

The emitter builds and verifies the module in-process with LLVMSharp. It
creates the method bodies, declarations, globals, native entry wrapper and
debug metadata through the LLVM C API. The emitter reuses LLVM handles within
its current module, and the object writer disposes its target machine and
temporary layout after use. With `-O1` or above, the object writer runs the LLVM optimisation pipeline before
writing the object. The optimiser treats every retain and release as an
opaque side effect because the ARC runtime functions are unattributed
`declare`s. See
[LLVM C API object writer](features/llvm-c-api.md) and
[LLVM optimisation pipeline](features/optimisation-pipeline.md). Use
`--emit-llvm` to print the unoptimised module as `.ll`. Clang compiles
the runtime and links it with the object file. The linker drops
[unused runtime code](features/link-size.md).

Roslyn parses and binds, and the lowering builds the same bound tree the
emitter consumes. The lifetime pass analyses that tree before emission. The
bound tree stays the ownership representation. Stock CIL is not
inserted in front of it: the CLR's IL has already dropped the escape and
last-release facts that finalisation and the lifetime pass require. The
emitter uses the lifetime classifications to place ARC operations.

`ref/ArcSharp.References` is the library Roslyn binds against instead of
the .NET base class library. `dotnet build` builds it and copies it beside
the compiler. The compiler loads that copy and lowers declarations and
method bodies into the existing bound tree. It defines `object`, `string`, `void`, `System.ValueType`, the numeric types,
`System.Array`, `System.Console`, `System.WeakReference<T>`, and
`System.IDisposable`. A call written `System.Console.WriteLine` binds to that
type, and so does `Console.WriteLine` after `using System`. Roslyn binds
concatenation through the `String.Concat` and `Object.ToString` surface.
The lowering handles string equality by content and recognises the supported
string methods, primitive conversions and formatting intrinsics.
`System.Enum` and `System.Attribute` exist
because the C# compiler cannot emit the assembly without them, so an enum or a
custom attribute binds here even though the language reference rejects both.
A `using` on a type that has `Dispose()` but does not implement `IDisposable`
is rejected. Method bodies in the assembly are never run. The C# files under
`corelib/` are shared with the reference assembly. ArcSharp binds those types
to the embedded source it compiles with each program.
Transitive lowering and generic implementation discovery determine which
core library types enter the bound program. Scheduler cleanup is included
when discovery reaches the scheduler, including full lowering.

The compiler server reuses immutable embedded syntax trees and reference
metadata, checking the reference assembly contents for changes. Each request
still binds against a fresh compilation. See [Compiler server](features/compiler-server.md).

Source layout:

| Path                             | Responsibility                                                                                                         |
|----------------------------------|------------------------------------------------------------------------------------------------------------------------|
| `src/Frontend/`                  | Roslyn compilation, declaration and body lowering, ArcSharp diagnostic rules                                           |
| `src/Diagnostics/`               | Diagnostic records                                                                                                     |
| `src/Syntax/`                    | `LiteralKind` and `RefKind`                                                                                            |
| `src/Binding/`                   | `TypeSymbol`, `MethodSymbol`, `FieldSymbol`, the bound tree and its operators, definite assignment, and cycle analysis |
| `src/CodeGen/`                   | `Emitter` — bound tree → LLVM IR, with ARC ops woven in. `LlvmObjectWriter` — IR → object file through the LLVM C API  |
| `src/Driver/`                    | `Compilation` — orchestrates the stages, the LLVM C API object writer, and Clang                                       |
| `src/Program.cs`                 | Command-line parsing                                                                                                   |
| `runtime/arc_runtime.c`          | Runtime entry point, object layout, ARC, exceptions, arrays, reflection and diagnostics |
| `runtime/arc_decimal.inc` | Decimal arithmetic, conversions and formatting |
| `runtime/arc_strings.inc` | UTF-16 strings, text formatting and console output |
| `ref/ArcSharp.References/`       | Library surface Roslyn binds against. Built with the compiler and loaded from beside `arcsharp.dll`                    |
| `ref/ArcSharp.References.Check/` | Snippets compiled against that assembly alone. The harness runs them                                                   |
| `samples/`                       | Example `.cs` programs used as tests                                                                                   |

---

## 3. The object model

Every heap value (class instance, array, string) is preceded by a fixed header:

```c
typedef struct ObjHeader {
    intptr_t   strong;   // strong reference count
    intptr_t   weak;     // weak count in the low 32 bits (+1 while object is live), flags above
    TypeInfo*  type;     // pointer to the type descriptor
} ObjHeader;
```

The weak word carries two flags above the count. Bit 32 means
`GC.SuppressFinalize` was called, and bit 33 means a finaliser is running.
Only the runtime reads or writes the word, so the emitter's offsets are
unchanged.

A string stores its UTF-16 code-unit count at byte 24 and its units from byte
32. The payload is length-delimited. Native console output and exception
reporting transcode it to UTF-8.

The object's fields follow immediately after the header. A reference (`T r`) is
just a pointer to the header; field/element access adds the field offset.

`TypeInfo` is a statically emitted, per-type descriptor:

```c
typedef struct ArcSlot {
    intptr_t  offset;             // byte offset from the object, or from the struct
    int32_t   kind;               // 1 = strong reference, 2 = inline struct
    int32_t   flags;              // local-function environment capture flag
    TypeInfo* nested;             // struct TypeInfo when kind is 2
} ArcSlot;

typedef struct TypeInfo {
    const char* name;
    intptr_t    instanceSize;     // header + fields, in bytes
    void      (*deinit)(void*);   // releases all strong fields of an instance
    void**      vtable;           // virtual method slots (function pointers)
    intptr_t    vtableLen;
    void**      itable;           // interface dispatch and membership slots
    intptr_t    itableLen;
    TypeInfo*   base;             // base class, or NULL; used by is/as
    ArcSlot*    slots;            // strong edges; weak fields are omitted
    intptr_t    slotCount;
    void      (*finalizer)(void*); // nearest user finaliser chain, or NULL
    ArcReflection* reflection;   // metadata descriptor, or NULL
} TypeInfo;
```

Unboxed values live in registers, on the stack, or inline inside a containing
object. Struct helpers retain and release any reference fields they contain.
A boxed struct has an ARC header and points to its value type's reflection
metadata.

### Dispatch
- **Non-virtual / static calls** are emitted as direct `call`s to the mangled
  function symbol.
- **Virtual / override calls** load the function pointer from
  `obj->type->vtable[slot]` and call indirectly. Slots are assigned by the
  binder so an override occupies the same slot as the base method.
- **Interface calls** load the function pointer from
  `obj->type->itable[selector]`. The binder gives every interface method a
  selector that is unique across the whole program, and each emitted itable has
  one slot per selector, with `null` for the selectors it does not implement.
  This makes a call a single indexed load, at the cost of itables that grow with
  the number of interface methods in the program. The compiler appends
  membership slots for interface type tests. A non-null entry indicates
  that the class or struct box implements the interface, including through
  inheritance or variance.

---

## 4. The ARC model (ownership rules)

ArcSharp uses a locally checkable ownership discipline and supports parallel tasks on a lazy four-worker native pool. Thread-confined objects use non-atomic counts. Before a worker can observe an object, the runtime publishes its reachable graph and switches its counts to synchronised operations for the rest of its lifetime. Shared reference slots coordinate reads, retains and replacement; weak promotion coordinates with finalisation. Applications must still synchronise compound mutations of shared data. See [Parallel tasks](features/parallel-tasks.md).

### Runtime primitives (in `arc_runtime.c`)

The following pseudocode shows logical ownership effects. Shared counts and slots use the synchronised operations described in [Safe reference acquisition](features/parallel-tasks-safe-acquisition.md).

```
arc_alloc(type)            → strong=1, weak=1, zeroed fields
arc_retain(p)              → if p: ++p->strong
arc_release(p)             → if p && --p->strong == 0: arc_destroy(p), which for each
                             object it destroys, from a worklist:
                                 p->type->finalizer(p)   // user ~T() chain, if any
                                 p->type->deinit(p)      // release strong fields
                                 arc_weak_release(p)     // drop the implicit live-count
arc_weak_retain(p)         → if p: ++p->weak
arc_weak_release(p)        → if p && weak count of p becomes 0: free(p)
arc_assign_take(slot,v)    → old=*slot; *slot=v; release old   // v is already +1
arc_store_strong(slot,v)   → retain v; old=*slot; *slot=v; release old
arc_store_weak(slot,v)     → weak_retain v; old=*slot; *slot=v; weak_release old
arc_load_weak(slot)        → p=*slot; (p && p->strong>0 && no finaliser running) ? (retain p, p) : null
arc_suppress_finalize(p)   → set the "finalisation suppressed" flag in p's header
```

The `weak=1`-at-birth trick keeps the *allocation* alive (so weak slots never
dangle) even after the object is logically dead (`strong==0`); the backing
memory is freed only when the last weak reference also goes away.

### Compile-time discipline (applied by the emitter)

The emitter uses **+1 (owned)** values for allocation, returns and consuming
stores. It retains shared reads by default:

- `new T(...)` and reference-returning calls yield **+1** by convention.
- A proved borrowed read uses its existing slot owner for the duration of the
  use. A proved move consumes the slot's existing +1 and clears the slot.

A +1 value is then *consumed* in exactly one of these ways, or released:

| Context                                  | Disposition of the +1 value                                                                  |
|------------------------------------------|----------------------------------------------------------------------------------------------|
| Stored into a local / field / array slot | Ownership transferred: release the slot's **old** value, write the new one (no extra retain) |
| Passed as a call argument                | Borrowed by callee; caller releases it at **end of statement**                               |
| Used as a call receiver / member target  | Borrowed; released at end of statement                                                       |
| `return`ed                               | Becomes the caller's +1; not released                                                        |
| Discarded (expression statement)         | Released at end of statement                                                                 |

Two cleanup scopes guarantee balance:

1. **Statement temporaries** — every +1 not consumed by a store/return is
   released at the end of the enclosing full statement.
2. **Locals** — each reference-typed local is a stack slot initialised to null
   and released at `func.exit`. Every `return` stores its value in `%retval`
   and branches there, so locals are released once per call on every path.
   A local declared in an inner block therefore lives until the method
   returns, not until the block ends.

Object teardown: the emitter generates `<Type>__deinit` only for classes with fields that need cleanup. It
releases each strong reference field and clears each weak field; the runtime
releases each element when an array of references dies and drops each inline struct when a struct array dies. `arc_release` calls
`arc_destroy` when `strong` hits 0. `__deinit` is the generated teardown. It is
not a C# finaliser.

The [finalisation contract](memory-model.md#finalisation) is implemented in
`arc_destroy`. For each object it runs the user finaliser chain first, derived
class before base, while the children are still alive. It then runs `__deinit`
and drops the implicit weak count. A class that declares `~T()` gets a
generated chain function, and `TypeInfo.finalizer` points at the nearest one.
A child that dies during `__deinit` is queued on a worklist instead of being
destroyed recursively, so a very deep object graph cannot overflow the stack.
`GC.SuppressFinalize` skips the chain through a flag in the header, and
`__deinit` still releases the fields. See
[Deterministic finalisers](features/finalisers.md) for the reasons behind each
choice.

The lifetime pass preserves these cleanup boundaries for shared values and
moves. The [lifetime feature notes](features/lifetime-reads-and-moves.md)
describe the cases handled so far and the ARC fallback.

---

## 5. Weak references (cycle breaking) via `System.WeakReference<T>`

Pure ARC leaks strong reference cycles. Rather than invent syntax, ArcSharp
recognises the **standard BCL type `System.WeakReference<T>`** and lowers it to a
non-owning (weak) handle. This keeps ArcSharp source **idiomatic C# that also
compiles unchanged with Roslyn** (see [Verification](verification.md)).

```csharp
using System;
class Parent { public Child child; }                 // strong
class Child  { public WeakReference<Parent> owner; }  // weak: breaks the cycle

child.owner = new WeakReference<Parent>(parent);
if (child.owner.TryGetTarget(out var p)) { /* p is a live, +1 reference */ }
```

Lowering:

- A `WeakReference<T>` value is itself a small ARC-managed object: a standard
  24-byte header plus one 8-byte slot at offset 24 holding a **weak** reference to
  the target. It is strongly owned by whatever field/local holds it; when that
  owner is released, the `WeakReference` object's destructor weak-releases its
  target. So `Child` strongly owns the `WeakReference`, which only weakly points at
  `Parent` — no cycle.
- `new WeakReference<T>(x)` → `arc_weakref_new(x)` (weak-retains `x`).
- `wr.TryGetTarget(out var p)` → `arc_weakref_try_get(wr)`, which returns a live
  `+1` reference or `null` (via `arc_load_weak`); the result is stored into `p`
  and the call yields `true`/`false`. Under ARC this flips to `false` the instant
  the target's last strong reference is gone — **deterministically**, unlike the
  CLR where it depends on GC timing.
- `wr.SetTarget(x)` → `arc_weakref_set(wr, x)` (`arc_store_weak`).

To support this the compiler also gained minimal **generic-type parsing**
(`Name<T>` in type and `new` positions) and **`out` arguments**
(`out var p`, `out T p`, `out existing`).

This is the mechanism that lets parent⇄child and other cyclic graphs be reclaimed.
The verification suite includes a cycle that leaks under plain strong references
and is fully reclaimed once the back-edge is a `WeakReference<T>`. Weak locals
and an `unowned` (non-zeroing) variant remain future work.

---

## 6. Supported C# 12 subset (first pass)

The [Language reference](language-reference.md) is the authoritative list of
what the compiler accepts, how it differs from .NET, and its known defects.
This section records only how the subset is lowered.

- **Value types** map to LLVM integers and floats: `bool` is `i1`, `byte` and
  `sbyte` are `i8`, `short` and `ushort` are `i16`, `int`, `uint`, and `char`
  are `i32`, `long` and `ulong` are `i64`, `float` is `float`, and `double` is
  `double`. Scalar fields and array elements occupy one 8-byte slot. Inline
  struct fields and elements occupy as many slots as their layout requires.
- **Classes** get a `TypeInfo`, a vtable when they have virtual methods, an
  itable for dispatch or membership, and a generated
  `__deinit` when fields require cleanup. Auto-properties lower to a backing field plus `get_` and `set_`
  methods. Each class and struct `TypeInfo` also lists its strong reference
  slots, including references nested inside an inline struct. Weak fields are
  not slots. Reference-typed static fields are emitted as a root list passed
  to `arc_set_roots` at the start of `main`.
- **Leak reports** exist only in a `--verify` build, and are off unless the
  process environment contains `ARC_LEAKS=1`. The runtime then keeps a side table of allocations (not
  itself reference-counted) and, after the accounting line, prints each
  surviving object with its type, counts, source site, and whether a static
  root reaches it. Unreachable survivors are searched for strong cycles. The
  report includes up to 16 ArcSharp method frames captured at allocation
  time. The frames are linked through stack storage and are left through
  `func.exit` on both return and exception unwind. The report does not
  release or reclaim anything. See [Debug information and allocation
  stacks](features/debug-information.md).
- **Structs** lower to an opaque `[HeapSize / 8 x i64]` value. A field lives at
  slot `ByteOffset / 8`, and a nested struct spans as many slots as its own layout, so the
  fields after it move along. Every struct gets
  `<T>__copy` (value semantics: copy value fields, retain reference fields) and
  only structs with ownership work get `<T>__drop`. A class calls it for
  each such struct field. A struct local is zero-initialised and dropped at
  `func.exit`, and a struct temporary is dropped at the end of its statement.
- **`ref`, `out`, and `in`** lower to pointers to the slot. A reference-typed
  `ref` borrows the slot and does not transfer ownership. When the slot is
  inside a heap object, the caller retains that object until the call returns
  and then releases it. The same pin covers a struct method's `this`. Stack
  slots, static fields, and by-ref parameters borrowed from the caller are not
  pinned. Weak slots and writes through an `in` parameter are rejected before
  emission.
- **`is` and `as`** call `arc_is_instance`, which walks the `TypeInfo` base
  chain. An explicit cast `(T)x` to a class is a `BoundConversion` with
  `CastCheck` set, which calls `arc_cast_check` and raises
  `InvalidCastException`. A cast to an interface has no runtime test.
- **Array stores** into a reference-element array call
  `arc_array_store_check`, which raises `ArrayTypeMismatchException` on a
  mismatch. Value-type arrays stay invariant.
- **Exceptions** use a pending-exception flag, the thread-local `arc_exception`. A
  `throw` stores the exception there and branches to the nearest handler. After
  every call and every runtime check that can fail, the emitter loads the flag
  and, when it is set, releases the statement's temporaries and pins and
  branches to the nearest handler, or to `func.unwind` and then `func.exit` when
  there is none. `try` and `using` build regions on a stack in the emitter, and a
  `finally` block or a `Dispose()` call is emitted once for each way out of its
  region. Hidden stack slots hold the exception a `catch` block is handling.
  If an exception escapes a cleanup during a return, the cleanup's unwind path
  releases the pending return value. The exception classes are the C# source
  in `corelib/Exceptions.cs`. See [Exceptions](features/exceptions.md).
- **Runtime checks that raise exceptions:** `arc_null_check` before a member
  access, call, `.Length`, or element access on a possibly null reference,
  `arc_bounds_check`, `arc_cast_check`, `arc_div_check` for `/` and `%`, and
  `arc_array_store_check`. Null, bounds, division and overflow tests are
  [inline](features/inline-runtime-checks.md), and their helpers run only on
  failure. `main` registers the exception classes with
  `arc_set_exception_types`, then calls `arc_unhandled` if `Main` returns with
  an exception in flight.
- **Generics** are monomorphised during binding. Open declarations remain
  templates; closed types cache an independent substituted AST, layout, vtable,
  itable, and destructor. Closed methods are cached and their bodies enter a
  worklist, allowing recursive calls and types discovered while binding.
  LLVM identifiers use a reserved `$g$` prefix and hex-encoded closed names.
  Constraints are checked before emission; expansion limits report `ARC2013`
  instead of exhausting the compiler stack. ARC operations follow the concrete
  substituted types, including inline struct size and reference-field cleanup.
- **`decimal`** is a synthesised two-slot struct with no references. The built-in
  operators, which Roslyn leaves without a method, map to small synthesised
  methods whose bodies are `BoundDecimalOp` nodes. The emitter lowers each node to
  an `arc_dec_*` runtime call and checks for a pending exception after the
  operations that can overflow or divide by zero. See [Decimal](features/decimal.md).
- **Nullable values** are synthesised structs with a `hasValue` flag and a value.
  A lifted operator, update or conversion reads the operand once into a
  temporary, tests the flag, and produces an absent value without calling the
  operator. A nullable struct has a box type, so boxing yields `null` or the box of
  the struct. See [Nullable values](features/nullable-values.md).
- **Records** are classes whose compiler-written members, such as `Equals`,
  `GetHashCode`, `ToString`, `Deconstruct` and the primary constructor, are given
  bound-tree bodies by the lowering. See [Record classes](features/records.md).
- **`System.WeakReference<T>`** remains a runtime intrinsic, including when
  used as a generic argument or local. It does not require template expansion.
- **`using`** owns the resource value in a scoped local (`arc_assign_take`),
  calls its `Dispose()` method at scope exit — guarded against `null`,
  dispatched through the vtable or itable when the method is `virtual` or the
  resource is interface-typed — and then releases the resource and nulls the
  slot, so the `func.exit` release of that local sees `null`. A `return` inside
  the body runs the same cleanup, innermost first for nested `using`
  statements, before branching to `func.exit`. An exception in the body runs it
  once more on the unwind path.
- **`Console.Write` and `WriteLine`** and **`.Length`** are bound directly to
  runtime functions; there is no library behind them. A `bool` passed to the
  runtime, including one concatenated into a string, is zero-extended from
  `i1` to `i32` so that it matches the C `int` parameter. A `char` is written
  as its UTF-8 character, and the same encoding is used when a `char` is
  concatenated into a string.
- **Process entry and streams.** Roslyn selects `Main`. When it takes
  `string[]`, the native wrapper allocates the array and transfers each
  converted argument into its element slot. It releases the array after
  the managed entry call. Direct standard-stream calls and environment
  lookup lower to runtime operations. Returned text follows the same ARC
  ownership rules as other string expressions.
- **Compilation units** are merged: `using` directives are skipped, namespace
  names are discarded, and a trailing `?` on a type is ignored.
- **Field initialisers** lower to assignments. An instance constructor that
  delegates to another constructor of the same type leaves these assignments
  to the receiving constructor. Static field access runs the declaring type's
  initialisers once.

---

## 7. Current limits

Two lists. The first is inherent in the memory model. The second is inside the
[compatibility target](roadmap.md#compatibility-target) and is simply not built.

### Fundamental tensions with ARC
- **Uncollected reference cycles.** Closed decision: warn with `ARC3100`,
  permit the program, and document the leak. A cycle the developer or a
  library leaves in place is never collected. `WeakReference<T>` breaks it.
  There is no backup collector.
- **Multithreaded sharing.** Correct ARC across threads requires *atomic*
  retain/release (or ownership transfer rules). M17 implements selective atomic reference counting, safe shared-slot acquisition and weak promotion. Applications still coordinate compound mutations.
- **CLR finalisation.** The CLR runs finalisers later, on another thread, and
  allows resurrection. ArcSharp's contract is the opposite, and it is
  documented in the [memory model](memory-model.md#finalisation): synchronous
  finalisation at the last strong release, no resurrection, no finaliser
  queue.   `GC.Collect` and `GC.WaitForPendingFinalizers` are no-ops that report info
  `ARC3200`. `GC.ReRegisterForFinalize` is rejected. User finalisers are
  accepted. See [Deterministic finalisers](features/finalisers.md).
- **Field-like events.** Roslyn event symbols lower to strong backing fields and synthesised subscription and removal methods. The methods use the same delegate combine and remove operations as delegate fields. Access to an event as a value inside its declaring class uses the backing field directly. See [Events](features/events.md).
- **Closure captures.** Shared capture cells and closure environments are ordinary ARC objects. An environment owns its capture cells and any captured receiver. A delegate holds the environment as its target, and the cycle graph follows that edge. See [Lambdas and captures](features/lambdas.md) and [Delegates](features/delegates.md).
- **LINQ and anonymous types.** LINQ to objects is C# source in `corelib/Linq`, compiled with every program, and each operator is an iterator. A query expression is lowered from Roslyn's own translation into method calls. An anonymous type becomes a generated class whose `Equals`, `GetHashCode` and `ToString` are written as bound trees, as for records. Every iterator is an ordinary ARC object, so a source is released when its enumeration ends. See [LINQ and anonymous types](features/linq.md).
- **`async`/`await`.** As with iterator lowering, a generated ARC object records a resume state and saves locals in fields. The scheduler synchronises waiting and runnable continuations across workers. A task holds a result or a pending exception. An async cleanup shares one resumption path across normal exit, return, loop branches and exception unwinding. See [Async methods and tasks](features/async.md). File requests use a separate bounded native executor and scheduler-owned completion records. See [Overlapped file operations](features/async-files.md).

- **Interior references.** A managed address carries its optional heap owner.
  A call borrows the address and owner from its caller. A ref return hands
  back an address and an owned pin. A ref field stores the address and owner
  in two 8-byte slots. Its owner participates in the ordinary struct copy,
  drop and leak traversal rules. A managed local owns its pin through
  protected scope cleanup. Roslyn checks the lifetime of addresses into
  stack storage.

### In the compatibility target, not built yet
The [compatibility target](roadmap.md#compatibility-target) is the bound. These items are inside it and absent from the compiler today.

- **Remaining generic gaps.** Types nested in generic types, generic interface methods on structs, and generic `static abstract` methods are `ARC3001`. Virtual, abstract and interface generic methods dispatch through one selector for each closed instantiation, and static abstract members resolve to the concrete type at compile time. Closed types stay specialised. See [generic dispatch](features/generic-dispatch.md).
- **Unsafe code outside scoped pointer access.** Pointer escapes, casts, unchecked
  offsets, function pointers and fixed-size buffers are rejected. See
  [Scoped pointers and `fixed`](features/unsafe-pointers.md).
- **Struct forms still rejected.** Using a struct resource and self-containing structs are `ARC3001`. They belong to the full struct row.
- **Record gaps.** Record structs, generic records, and records with a struct or array member are `ARC3001`. Record classes, `with`, deconstruction and object initialisers on classes are built. See [records](features/records.md).
- **Nullable and `decimal` gaps.** Boxing a nullable primitive and `??=` are `ARC3001`. `decimal` has no format strings. See [nullable values](features/nullable-values.md), [decimal](features/decimal.md) and [numerics](features/numerics.md).
- **Name handling.** A trailing `?` is accepted and ignored. A namespace is part of the type's identity.

### Not part of the target
- The rest of the .NET base class library beyond `Console`, the core library in the target, and `WeakReference<T>`.
- Threads and cross-thread sharing.
- CLR garbage-collector semantics: a tracing collector, a finaliser thread, and resurrection.
- Loading code at run time, and consuming CIL or precompiled assemblies.
- 32-bit and big-endian targets. The supported 64-bit targets are listed in [Native targets and portability](#9-native-targets-and-portability).

---

## 8. Implementation status (first pass)

| Area                                                   | Status                                |
|--------------------------------------------------------|---------------------------------------|
| Roslyn frontend                                        | Implemented                           |
| Binder: classes, inheritance, fields, methods, statics | Implemented                           |
| Type checking (core)                                   | Implemented (lightweight)             |
| Base interface lists and explicit implementations       | Transitive interface slots with inherited virtual overrides |
| Lambdas and local functions | Implemented. Nested callables share ARC-managed captures. Local functions can be invoked directly or through a delegate. See [Nested closures and local functions](features/nested-closures.md) |
| Virtual / override dispatch (vtables)                  | Implemented                           |
| ARC: retain/release/deinit, statement & scope cleanup  | Implemented                           |
| `WeakReference<T>` fields, locals, and generic arguments | Implemented |
| Arrays (value & reference element types)               | Implemented                           |
| Strings + `Console`                                    | UTF-16 indexing, common methods, formatting, [buffer-backed `StringBuilder`](features/strings.md), [text utilities](features/text-utilities.md), and [process streams and arguments](features/process-and-console.md) |
| Collections                                            | `List<T>`, `Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>`, `Stack<T>`, and the [collection contracts](features/collection-contracts.md) (corelib, specialised per closed type, with [generic enumeration](features/collection-enumeration.md)) |
| Control flow (`if`/`while`/`do`/`for`/`break`/`continue`/`return`, `foreach` over arrays and supported reference enumerators, constant-label `switch`, `lock`)             | Implemented                           |
| Iterator methods and getters (`yield return`, `yield break`)  | Implemented                           |
| LINQ to objects (method and query syntax) and anonymous types | Implemented. See [LINQ and anonymous types](features/linq.md) |
| `async` / `await` and `await using` | Cooperative task and resource cleanup support, with parallel `Task.Run`, [monotonic delays](features/async-timers.md), and [cancellation and task composition](features/cancellation-and-task-composition.md). See [Async methods and tasks](features/async.md) |
| Reflection | Emitted type, field and method metadata. See [Limited reflection](features/reflection.md). |
| `dynamic` | Bound at compile time to the program's classes as a chain of type tests, with `RuntimeBinderException` as the last arm. See [Limited `dynamic`](features/dynamic.md). |
| Scoped pointers | Stack and fixed addresses reuse managed aliases. Fixed array pointers use a retained array local with mandatory bounds checks. Existing protected regions release heap owners on scope exit. |
| `float` / `double`                                     | Implemented                           |
| `byte` / `sbyte` / `short` / `ushort` / `uint` / `ulong` | Implemented                         |
| `ref` / `out` / `in` parameters                        | Implemented                           |
| Interior-reference owner pins                          | Implemented for calls; longer lifetimes rejected |
| Static constructors                                    | Once per type, with cached initialisation failure |
| Properties and indexers                                | Auto-properties and accessor bodies, with class and interface dispatch |
| `is` / `as`                                            | Implemented                           |
| Array covariance (runtime store check)                 | Implemented                           |
| Structs (value types)                                  | Implemented with the restrictions in Section 7 |
| `using` / `IDisposable` (deterministic `Dispose`)      | Implemented                           |
| Interfaces (itable dispatch)                           | Implemented and verified              |
| Roslyn and ArcSharp diagnostics with codes and severities | Implemented                        |
| `ARC3001` unsupported-construct diagnostics            | Implemented (compiler and analyser)   |
| `ARC3100` possible strong-cycle warning                 | Implemented (compiler and analyser)   |
| [Language server](features/language-server.md) | Implemented (diagnostics, hover, definitions, completion and document symbols) |
| Roslyn analyser + unit tests (`analyzers/`)            | Implemented (125 xUnit cases)         |
| Multi-file compilation (merged type declarations)      | Implemented                           |
| Definite-assignment analysis (conservative, warns)     | Implemented                           |
| Field initialisers                                     | Implemented for instance and static fields |
| Verification baseline                                 | Exact ARC accounting and destruction-point checks on Windows x64 |
| Generics | Monomorphisation, inference, virtual and interface generic methods, static abstract members, variance and constraints; remaining limits in Section 7 |
| Record classes, `with`, deconstruction, object initialisers | Implemented for classes. See [Record classes](features/records.md) |
| Delegates over method groups and lambdas, multicast, `?.Invoke` | Implemented. See [Delegates](features/delegates.md). See [Events](features/events.md) for field-like events on classes |
| Nullable values | Implemented, including lifted updates, user-defined lifted operators and nullable struct boxing |
| `decimal` | Implemented as a synthesised struct with `arc_dec_*` runtime support. See [Decimal](features/decimal.md) |
| Leak report (`ARC_LEAKS=1`) | Implemented: survivor list, allocation stacks, static roots, unreachable cycles |
| Native debug information | C# line tables and Windows PDB files |
| Retain and release statistics (`ARC_STATS=1`) | Implemented: opt-in `[arc-stats]` line. The `[arc]` line is unchanged |
| Deterministic finalisers (`~T()`, `GC.SuppressFinalize`, worklist release) | Implemented. `ARC2016` rejects a visible resurrection, and the runtime aborts a hidden one |
| `ARC3200` info for `GC.Collect` and `GC.WaitForPendingFinalizers` | Implemented (compiler and analyser) |
| Exceptions (`try`/`catch`/`finally`/`throw`, runtime checks that raise, `using` while unwinding, a throwing finaliser) | Implemented. Exception filters and throw expressions are `ARC3001`. See [Exceptions](features/exceptions.md) |
| Native backend | LLVMSharp object emission and optimisation, with Clang linking on all four [native targets](features/native-targets.md) |
| Shared source libraries | The CLI supports response files, library checks, labelled diagnostics and [namespace boundaries](features/library-boundaries.md). The SDK follows direct and transitive project and NuGet source references. The [sample applications](features/shared-library-sample.md) verify both routes. |
| Native library exports | Complete in M15. Generated [C ABI wrappers](features/native-shared-libraries.md#runtime-boundary) guard entry with an atomic flag and identify the initialising thread with thread-local storage. The host entry contract remains thread-affine. Generated root tables let shutdown release references in static slots, including nested structs. The harness runs C and .NET hosts on each native target. |
| Extended core library | [Files and text](features/files-and-text.md), [file and stream utilities](features/file-utilities.md), [time and JSON](features/time-and-json.md), [JSON documents and typed serialisation](features/json-documents.md), [synchronisation](features/synchronisation.md), [data transformation](features/data-transformation.md), and process APIs. |
| Networking | DNS, sockets, TCP, UDP, URI, a TLS client, `HttpClient` and `HttpListener`. See [Networking](features/networking.md). |
| Parallel tasks | [Publication, safe acquisition, worker pool and synchronisation](features/parallel-tasks.md). |
| Roslyn frontend | Landed. Roslyn parses and binds, and the lowering builds the bound tree. |
| Lifetime pass | Classification, stable borrows, restricted last-use moves and confined allocation lifetimes implemented. See the [Roadmap](roadmap.md). |

See [Verification](verification.md) for the exact set of sample programs that
compile and run, with ARC alloc/free accounting, and the
[Known issues](language-reference.md#known-issues) for defects found outside the
samples.

---

## 9. Native targets and portability

The emitter puts the selected target triple in every module. The LLVM C API
object writer initialises the x86 or AArch64 backend and sets the data layout
from the target machine. The driver passes the same triple to `clang` when
compiling and linking the C runtime. The [verification harness](verification.md)
runs this path on each platform in the CI matrix.

All four targets are little-endian with 64-bit pointers and share the same
8-byte slot layout and 24-byte object header. LLVM handles each target's
calling convention and object format. The C boundary uses pointer-width
integers, which keeps offsets and counts consistent with Windows LLP64 and
the LP64 platforms. The target set is listed in the
[command-line reference](cli-reference.md#options).

---

## 10. Decisions and remaining questions

The memory-model and frontend choices are recorded in the
[Roadmap](roadmap.md#decisions). In short: Roslyn becomes the frontend before
any new language feature; every heap object keeps its header; a proved lifetime
skips retain and release; every other reference uses ARC; there is no backup
cycle collector. Finalisation runs on the releasing thread when the strong
count reaches zero, before children are released, and it is not tied to
lexical scope. `Dispose()` stays separate. Resurrection is rejected. All of
this is implemented in [M4](roadmap.md#m4--deterministic-finalisers).

Implemented decisions and remaining questions:

1. **Threading.** M17 implements parallel worker-pool tasks with selective atomic counts and safe shared-reference acquisition. Direct OS thread management remains unscheduled.
2. **Library surface.** M8 and M16 implement the documented collections, LINQ, file, text, time and JSON APIs. The full .NET BCL remains outside the compatibility target.
3. **`unowned`.** `WeakReference<T>` is the weak surface. A non-zeroing
   `unowned` reference is not decided.
4. **Exceptions.** Landed in [M5](roadmap.md#m5--exceptions). The unwind path
   releases proved and shared values, and runs `using` cleanup and finalisers.
   A tighter lifetime treatment of the unwind edge is not scheduled.
5. **How precise the first lifetime pass is.** The fallback is ARC, so a weak
   first proof is safe. Which escapes the first version must prove (repeated
   local reads, a call that only borrows, a local-to-local move) and which ones
   fall back immediately is decided at the start of
   [M3](roadmap.md#m3--lifetime-pass).
6. **String representation.** M8 stores UTF-16 code units in ARC strings.
   [Strings and formatting](features/strings.md) describes the layout and
   the supported API surface.
