# Diagnostics

The compiler reports Roslyn diagnostics with their original `CS` IDs and
ArcSharp diagnostics with stable `ARC` IDs.

```text
C:\src\app.cs(6,19): error CS1002: ; expected
(0,0): error ARC2050: no supported static 'Main' entry point found
```

When a diagnostic has a source location, it includes the file, line and column.
Program-wide diagnostics may use `(0,0)`. Definite-assignment warnings point to
the enclosing method.

Errors fail compilation with exit code 1. Warnings fail compilation with
`-Werror`. Retired IDs stay reserved.

Diagnostics from a file labelled with `--origin` end with `[from <label>]`.
Duplicate-type errors identify both declarations. A cycle warning points to
the declaration of the first type listed in the warning.

Use `--nowarn ARC3100` to suppress that warning across the entire compilation,
including application code. Repeat `--nowarn` for each uppercase code, such as
`CS0169`. The driver filters warnings before counting them or applying
`-Werror`. Errors and informational diagnostics remain visible. Suppression
does nothing to reclaim a real cycle.

| Range | What it covers |
|---|---|
| `CS` | Roslyn diagnostics for C# syntax, types and binding against the ArcSharp reference assembly |
| `ARC2xxx` | ArcSharp lowering, compiler configuration, entry point and definite-assignment checks |
| `ARC3xxx` | Unsupported language constructs and ARC hazards shared with the analyser |

The native runtime reports checking-mode violations with an `[arc-check]`
message and exit code 70. Only a program built with `--verify` checks. See [ARC checking mode](features/arc-checking-mode.md).
An exception that no handler catches ends the program with exit code 70 too.
That is a run-time event, not a diagnostic: it prints
`Unhandled exception. Type: message` and has no code. See
[Exceptions](features/exceptions.md).

## ArcSharp compiler diagnostics

### ARC2001

**Error. ArcSharp could not bind or lower the program.** The message identifies
the failure. Examples include a missing ArcSharp reference assembly, an absent
getter during property lowering, and assignment to a reference-typed parameter.
For the parameter case, copy it into a local and assign the local.

### ARC2002

**Error. Unresolved member or parameter during lowering.** ArcSharp could not
find the lowered symbol for a parameter, field, method or property accessor.
Roslyn reports ordinary unresolved C# names with `CS` diagnostics.

### ARC2011

**Error. Invalid `using` resource.** The resource of a `using` statement does
not meet the cleanup contract: the compiler needs a parameterless instance
`void Dispose()` method to call at scope exit. The messages are:

| Message | Cause |
|---|---|
| `type 'T' used in 'using' has no parameterless 'void Dispose()' method` | The resource type has no instance `Dispose()` method, or its `Dispose` is `static`. `IDisposable` is structural: implementing the interface is not required, but the method must exist. |
| `interface 'I' has no parameterless 'Dispose' method` | The interface-typed resource does not declare `Dispose`. |
| `type 'T' used in 'using' must be a reference type` | A struct cannot be a `using` resource yet. |

### ARC2012

**Error. Abstract class instantiated.** `new Shape()` where `Shape` is
`abstract`. Create an instance of a concrete derived class instead.

### ARC2013

**Error. Generic specialisation failed.** A type argument could not be
materialised, or specialisation exceeds 64 nested or 1024 total instantiations.
Check the type arguments and avoid recursively expanding closed types. Roslyn
reports generic arity and constraint errors with `CS` diagnostics.

### ARC2015

**Error. Managed reference is not safe for this call.** The compiler cannot
prove that the storage addressed by `ref`, `out`, or `in` stays valid, or the
use would break the rules for that slot.

| Message | What to do |
|---|---|
| `'in' parameter 'p' is read-only` | Do not assign `p`, pass it as `ref` or `out`, or call an instance method on it when `p` is an `in` struct. Copy it into a local first. A reference loaded from the struct can still be written. |

### ARC2016

**Error. A finaliser stores `this`.** The message is
`a finaliser must not store 'this' in a field, property, or array element: an
object cannot be resurrected`. Inside `~T()`, an assignment to a field, a
property or an array element is rejected when the value is `this`, a
conversion of `this`, or a local variable that holds one of those.

```csharp
class Registry
{
    public static Item last;
}

class Item
{
    ~Item()
    {
        Registry.last = this;   // ARC2016
    }
}
```

Remove the store. The object is being destroyed and cannot be kept. The check
only sees stores that are written in the finaliser itself. If the store is
hidden inside another method, the program compiles and the runtime aborts it
when the finaliser returns: the output is
`ResurrectionException: a finaliser of <Type> kept a reference to the object it
was finalising`, followed by the `[arc]` line, and the exit code is 70. See
[Deterministic finalisers](features/finalisers.md#resurrection).

### ARC2017

**Error. A dynamic access cannot be bound.** The compiler binds a dynamic member
access, at compile time, to the members of the classes the program declares.
This code means that no class can satisfy the access. See
[Limited `dynamic`](features/dynamic.md).

| Message | What to do |
|---|---|
| `no class declared in this program has an accessible member 'm' that takes these arguments` | Check the member name and the argument types. The member must be an instance method, field or property that is accessible from the calling class. A library method and a member of `object`, such as `ToString()`, cannot be reached. |
| `the call to 'm' has several candidate methods, and a dynamic argument cannot choose between them at compile time` | Convert the argument to a typed local first, so that the call is an ordinary call. |
| `the call to 'm' is ambiguous in class 'C'` | Two overloads of one class fit the arguments equally well. Cast an argument so that one overload matches exactly. |
| `the result of 'm' cannot convert to 'T'` | The result has no conversion to the type the program asks for. An `int` cannot become an `object` because boxing a primitive is not supported. |
| `'m' returns no value, so its result cannot be used` | Call a `void` member as a statement. |

### ARC2018

**Error. A library declares a type in a reserved namespace.** Move the type
out of `System` or its child namespaces and update its callers. The origin
label identifies the project or package to change. The embedded core
library can add types in these namespaces as it grows. A `using System`
directive is allowed.

### ARC2050

**Error. No entry point.** Declare `static Main()` or `static Main(string[] args)`
with return type `void`, `int`, `Task` or `Task<int>`. See
[Program structure](language-reference.md#program-structure) for how Roslyn
and ArcSharp select the entry point.

### ARC2019

**Error. An explicit native export has an unsupported signature or name.**
Use the supported scalar types and a C entry point name outside the reserved
`arc_` and `ARCSHARP_` prefixes. See [Explicit C ABI exports](features/native-shared-libraries.md#explicit-c-abi-exports).

### ARC2100

**Warning. Local may be used before assignment.** The message is
`local 'x' may be used before assignment`. The analysis is conservative: it
warns whenever it cannot prove that every path assigns the local before
reading it. Give the local an initial value where you declare it.

The line number is the line of the method that contains the read.

## Shared ARC3xxx catalogue

These codes are shared by the compiler and the Roslyn analyser in
`analyzers/ArcSharp.Analyzers`. The ids, titles, and cycle messages live in
`analyzers/ArcSharp.Diagnostics`, which both reference, so the two tools cannot
drift apart. The analyser is optional: the compiler reports every rule itself.

### ARC3001

**Error. Construct is not supported by ArcSharp.** ArcSharp recognised a
C# construct it cannot lower. The message names the construct.

The compiler and analyser report
`typeof on an open generic type is not supported` for expressions such as
`typeof(List<>)`. A closed type such as `typeof(List<int>)` has emitted
metadata. See [Limited reflection](features/reflection.md).

A `dynamic` value is supported only where the compiler can bind the access to a
program class. The rule rejects an operator, a compound assignment or `await` on
a dynamic operand, indexing, object creation with a dynamic argument, invoking a
dynamic value, `foreach` over it, using the value of a dynamic assignment,
named, `ref`, `out` and `in` arguments, explicit type arguments, boxing a
primitive into `dynamic`, and a conversion to anything except `object`, a class
or a struct. See [Limited `dynamic`](features/dynamic.md#what-is-rejected).

The rule covers generic interface methods on structs, generic `static abstract` methods, exception filters
(`catch ... when`), throw expressions, `lock`, `foreach`, `switch`, `break`, `continue`, `do`/`while`, `goto`,
async lambdas, anonymous methods, unsupported event declarations, `async`/`await`, an iterator in a struct, `yield` in a local function, pattern matching,
interpolated strings, top-level statements,
attributes, expression-bodied members, `sealed`/`readonly`/`const`,
`base.` access and the struct
restrictions listed in the [Language reference](language-reference.md#structs).
Records and `decimal` add a few more: a record struct, a generic record, a record with a struct or array member, a collection initialiser, an object initialiser on a struct, boxing a nullable primitive, `??=`, and `new decimal` with several arguments.
LINQ adds one: an anonymous type that uses a type parameter. `Cast` or `OfType` with a non-class element type is `ARC3001`. A LINQ operator that does not exist is the Roslyn error `CS1061`, and a sort key type without its own `CompareTo` is reported as `ARC3001` with a message that names the missing method. See [LINQ and anonymous types](features/linq.md).
Delegates, lambdas and `?.` add more: a delegate bound to a library method, a delegate bound to an instance method of a struct, a lambda with a `ref` or `out` parameter, and `?.` with a value result or a value receiver.
and a value-type argument to `GC.SuppressFinalize`, which would need boxing. A bad Unicode escape is Roslyn's
`CS1009`. A missing type such as `LinkedList<T>`, a wrong generic arity, and a
failed constraint are Roslyn `CS` codes. A collection element type with no
equality or hash is `ARC3001` too: `double`, `decimal`, `object`, a delegate,
or a struct without its own `Equals(T)` or `GetHashCode()`. See
[Collections](features/collections.md#how-elements-are-compared-and-hashed).

The negative samples under `samples/negative/` exercise this rule.
`tools/verify.ps1` checks that each one fails with the expected code.

### ARC3100

**Warning. Possible strong reference cycle.** A set of classes can reach each
other through strong fields, or one class has a strong field of its own type.
The warning is the architectural response to cycles: the program stays legal.
ARC cannot reclaim such a cycle, so the instances leak if the developer, or a
library they compile, leaves the back-edge in place. Change it to
`WeakReference<T>` when the cycle is real.

The analysis looks at declared field types, not at an object graph. It includes
arrays of a class, static fields, and class references reached through a struct
field. It also warns on a binary tree or a singly linked list, which does not
leak unless an instance is later wired into a loop: that is the documented
false positive. In the analyser, suppress it with `#pragma warning disable ARC3100` or
`[SuppressMessage]` when the cycle is intentional or impossible.

`cycle_strong` and `cycle_struct` warn; `cycle_weak` and `cycle_weakref` do not.

### ARC3200

**Info. This call behaves differently from the .NET garbage collector.**
`GC.Collect()` and `GC.WaitForPendingFinalizers()` compile and do nothing,
because an object is finalised and destroyed when its last strong reference is
released, so there is never anything to collect or wait for. The compiler and
the analyser both report it. An info message does not fail the build, not even
with `-Werror`.

`GC.KeepAlive` is not in the supported library, so it is an ordinary Roslyn
error. `GC.ReRegisterForFinalize` and resurrection are rejected rather than
reported here: the first is `ARC3001`, and the second is `ARC2016`. The
finalisation contract is in the [memory model](memory-model.md#finalisation).

### ARC3300 (reserved)

**Warning, reserved.** The id remains in the shared catalogue and is not reported. M17 supports parallel tasks with synchronised shared ARC; direct OS thread management remains outside the target. See [Parallel tasks](features/parallel-tasks.md).

## Errors from clang

ArcSharp emits a native object with LLVMSharp. Clang compiles the C runtime
and links it with that object. If Clang exits with an error, the compiler
prints `error: clang build failed` and returns Clang's exit code. Read the
preceding Clang or linker message to identify the failing step.
[Troubleshooting](troubleshooting.md#building-a-program)
