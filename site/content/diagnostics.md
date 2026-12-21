---
title: Diagnostics
description: Roslyn CS diagnostics, ArcSharp ARC2xxx compiler codes, shared ARC3xxx analyser codes, and Clang errors.
---

# Diagnostics

ArcSharp reports standard C# syntax, binding, and type errors with Roslyn's `CS` codes and ArcSharp-specific diagnostics with stable `ARC` codes:

```text Example diagnostics
C:\src\app.cs(6,19): error CS1002: ; expected
(0,0): error ARC2050: no supported static 'Main' entry point found
```

Errors fail compilation with exit code `1`. Warnings fail compilation only when `-Werror` (or `TreatWarningsAsErrors=true`) is enabled. Info diagnostics never fail the build.

Diagnostics from a file labelled with `--origin` end with `[from <label>]`.
Duplicate-type errors identify both declarations. A cycle warning points to
the declaration of the first type listed in the warning.

Use `--nowarn ARC3100` to suppress that warning across the entire compilation,
including application code. Repeat `--nowarn` for each uppercase code, such as
`CS0169`. The driver filters warnings before counting them or applying
`-Werror`. Errors and informational diagnostics remain visible. Suppression
does nothing to reclaim a real cycle.

| Range | Stage |
|---|---|
| `CS` | Roslyn C# syntax, type checking, ref-safety, and binding against `ArcSharp.References` |
| `ARC2xxx` | ArcSharp lowering, configuration, entry point, and definite-assignment checks |
| `ARC3xxx` | Shared catalogue reported by both the compiler and [`ArcSharp.Analyzers`](/projects-and-tooling#using-arcsharpanalyzers-in-ordinary-net-projects) |

## Compiler diagnostics (`ARC2xxx`)

### `ARC2001`

**Error — Binding or lowering failure.** The message names the cause, such as a missing `ArcSharp.References.dll`, a missing property getter, or reassigning a reference-typed parameter (copy the parameter to a local first).

### `ARC2002`

**Error — Unresolved lowered member or parameter.** ArcSharp could not map a Roslyn member or parameter to its lowered symbol.

### `ARC2011`

**Error — Invalid `using` resource.** The resource in a `using` statement must be a reference type with a parameterless instance `void Dispose()` method (structs are not yet supported as `using` resources).

### `ARC2012`

**Error — Abstract class instantiated.** `new Shape()` where `Shape` is `abstract`. Instantiate a concrete derived class instead.

### `ARC2013`

**Error — Generic specialisation failed.** A generic type argument could not be materialised, or specialisation exceeded the cap of 64 nested or 1,024 total instantiations.

### `ARC2015`

**Error — Managed reference is not safe for this call.** An `in` parameter (including fields of an `in` struct) is read-only and cannot be assigned, passed as `ref`/`out`, or have instance methods called on it. Copy it into a local first.

### `ARC2016`

**Error — A finaliser stores `this`.** Storing `this` (or a value derived from `this`) into a field, property, or array element inside `~T()` is prohibited because objects cannot be resurrected.

```csharp Rejected with ARC2016
class Item
{
    public static Item Last;
    ~Item() { Last = this; } // ARC2016
}
```

If resurrection is hidden behind another method call, the runtime aborts with `ResurrectionException` and exit code `70`.

### `ARC2017`

**Error — Dynamic access cannot be bound.** No concrete, non-generic class declared in the program has an accessible member matching the dynamic call, the call is ambiguous between overloads, a `void` result was used as a value, or the result cannot convert to the target type. See [Limited `dynamic`](/low-level-and-interop#limited-dynamic).

### `ARC2018`

**Error. A library declares a type in a reserved namespace.** Move the type
out of `System` or its child namespaces and update its callers. The origin
label identifies the project or package to change. The embedded core
library can add types in these namespaces as it grows. A `using System`
directive is allowed.

### `ARC2050`

**Error — No entry point.** Declare `static Main()` or `static Main(string[] args)` returning `void`, `int`, `Task` or `Task<int>`.

### `ARC2019`

**Error. An explicit native export has an unsupported signature or name.**
Use a supported scalar signature and a C entry point name outside the
reserved `arc_` and `ARCSHARP_` prefixes.
See [Native shared libraries](/projects-and-tooling#native-shared-libraries).

### `ARC2100`

**Warning — Local may be used before assignment.** Conservative definite-assignment check pointing at the enclosing method. Initialise the local when declaring it.

---

## Shared catalogue (`ARC3xxx`)

Both the compiler and `ArcSharp.Analyzers` share `analyzers/ArcSharp.Diagnostics` so diagnostics never drift apart.

### `ARC3001`

**Error — Construct is not supported by ArcSharp.** The message names the specific unsupported feature, such as:

- Open generic `typeof(List<>)`, unsupported `dynamic` forms, or unsupported `unsafe` pointer operations.
- Exception filters (`catch ... when`), throw expressions, `goto`, `lock`, top-level statements, attributes, `sealed`, `??=`, `?.` with a value result, tuples, or collection initialisers.
- Structs used in `using`, self-containing structs, record structs, generic records, records with struct/array members, generic `static abstract` methods, or generic interface methods on structs.
- `async void`, async lambdas/local functions/iterators, async or iterator methods in structs, anonymous methods, lambdas with `ref`/`out` parameters, delegates over library or struct instance methods, or custom/virtual/interface events.
- Collection elements or LINQ keys lacking equality/hash (`float`, `double`, `decimal`, `object`, delegates, or structs without `Equals(T)` and `GetHashCode()`), or LINQ `OrderBy` keys without `CompareTo`.
- `GC.ReRegisterForFinalize`.

### `ARC3100`

**Warning — Possible strong reference cycle.** Reported when a strongly connected component exists in the declared strong-field graph (including arrays, static fields, inline structs, and lambdas/event handlers that capture their owner).

The program remains legal, but an intact cycle leaks at run time. Break real cycles with `WeakReference<T>`. For acyclic recursive types such as trees or singly linked lists, suppress the analyser warning with `#pragma warning disable ARC3100` or `[SuppressMessage]`.

### `ARC3200`

**Info — `GC` call has no effect under ArcSharp.** Reported for `GC.Collect()` and `GC.WaitForPendingFinalizers()`, which compile as no-ops because ARC destroys objects deterministically at their last strong release. Info diagnostics do not fail the build, even with `-Werror`.

### `ARC3300` *(reserved)*

**Warning — Reserved for future cross-thread sharing checks.** M17 supports parallel worker-pool tasks. Direct OS thread management is outside the compatibility target. The diagnostic is reserved and is not reported.

## Errors from Clang and the linker

If Clang fails while compiling `arc_runtime.c` or linking the object file, the compiler prints `error: clang build failed` and returns Clang's exit code. Inspect the preceding Clang or linker message; see [Troubleshooting](/troubleshooting#building-a-program).
