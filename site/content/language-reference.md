---
title: Language reference
description: The supported C# 12 subset in ArcSharp, what is rejected, and where behaviour differs from the .NET runtime.
---

# Language reference

ArcSharp compiles a defined subset of C# 12. Valid ArcSharp source is also valid C# that the standard .NET toolchain accepts, so you can build the same program with `dotnet build` and compare behaviour directly.

This reference covers the core language surface. Dedicated guides cover the [Memory model](/memory-model), [Core library and LINQ](/core-library), [Delegates, events and async](/delegates-and-async), and [Spans, pointers and dynamic](/low-level-and-interop).

## Program structure

A program is one or more `.cs` files compiled together. Their type declarations are merged into a single compilation.

- `using` directives are honoured. The compiler adds a global `using System`, so `Console` resolves without an explicit directive.
- Block-scoped and file-scoped `namespace` declarations are part of a type's identity.
- Only type declarations may appear at the top level; top-level statements are not supported (`ARC3001`).
- Use `static Main()` or `static Main(string[] args)` returning `void`, `int`, `Task` or `Task<int>`. An `int` result sets the exit code. See [Process and console](/core-library#process-and-console).

## Source library boundaries

Keep library types in a namespace you control. Leave `Main` to the
application and use file-local `using` directives. A `global using` in a
library affects name resolution in every consumer file. All inputs share
one compilation, so application code and other libraries can access
`internal` types and members.

The compiler treats files labelled with `--origin` as library inputs.
Declaring a type in `System` or any of its child namespaces in those
files produces `ARC2018`. Importing `System` and declaring types in
`Systems` or `Example.System` are allowed. This check applies in both
`--check` mode and executable builds. The other rules are authoring
guidance.

## Types

### Value types

| C# type | Size | Notes |
|---|---|---|
| `bool` | 1 bit in registers, 8 bytes in fields | Prints as `True` or `False` |
| `char` | 32 bits | Prints as the character |
| `byte`, `sbyte` | 8 bits | Explicit integer casts and single-dimensional arrays supported |
| `short`, `ushort` | 16 bits | Explicit integer casts and single-dimensional arrays supported |
| `int`, `uint` | 32 bits | |
| `long`, `ulong` | 64 bits | |
| `float` | 32 bits | |
| `double` | 64 bits | |
| `decimal` | 128 bits | Exact base-ten arithmetic up to scale 28; see [Core library and LINQ](/core-library#decimal) |

Integer arithmetic wraps on overflow by default. Inside a `checked` block or expression, integer overflow and out-of-range numeric conversions raise `OverflowException`. `unchecked` restores wrapping behaviour. For `float` and `double`, comparisons involving `NaN` return `true` for `!=` and `false` for `==`, `<`, `<=`, `>`, and `>=`.

Value types live inline in locals, fields, parameters, and arrays, and do not participate in reference counting until boxed. Nullable value types (`T?`) support lifted operators, conversions, `??`, compound updates, and boxing for nullable structs (boxing a nullable primitive is `ARC3001`).

### Reference types

- **Classes** and **record classes** (record structs, generic records, and records with a struct or array member report `ARC3001`).
- **`string`**: immutable length-delimited UTF-16 code units.
- **Single-dimensional arrays** `T[]` of value or reference types. Multi-dimensional (`int[,]`) and jagged (`int[][]`) arrays are not supported.
- **`System.WeakReference<T>`** where `T` is a reference type, usable in fields, locals, and generic type arguments.
- **Delegates** and **exception classes**.

Reference storage defaults to `null` before any explicit initialiser runs. A trailing `?` on reference types (nullable reference annotations) is accepted and ignored.

### Structs and enums

Struct values are stored inline in locals, class or struct fields, arrays, and parameters. Copying a struct retains any reference fields it contains; overwriting or dropping a struct releases them.

```csharp Struct value semantics
struct Point
{
    public int X;
    public int Y;

    public Point(int x, int y) { X = x; Y = y; }
    public int Sum() => X + Y;
}
```

Supported for structs:
- Instance fields of value, reference, struct, and `WeakReference<T>` type.
- Constructors, instance methods, return values, and by-value or `ref`/`out`/`in` parameters.
- Struct arrays, static fields, properties, interface implementations, boxing to `object` or interfaces, and `ToString()` overrides.

Rejected with `ARC3001`: self-containing structs, `using` on a struct resource, object initialisers on structs, enum boxing/unboxing, and generic interface methods on structs.

Enums use their declared integral width and signedness and work in fields, locals, arrays, switches, compound updates, and explicit numeric casts.

## Generics

Generic classes, structs, interfaces, and methods are **monomorphised** (specialised ahead of time) for each closed set of type arguments. `Box<int>` and `Box<string>` have distinct layouts, type descriptors, destructors, and static fields.

- Full C# type inference via Roslyn (including widening, arrays, nested generics, and `out` parameters).
- Constraints: `class`, `class?`, `struct`, `unmanaged`, `notnull`, base classes, interfaces, other type parameters, and `new()`.
- Virtual, abstract, override, and interface generic methods (on classes).
- `static abstract` and `static virtual` interface members (including operators and properties), invoked through constrained type parameters.
- Covariant (`out`) and contravariant (`in`) generic interfaces for reference type arguments.
- `default(T)` produces zero or `null` for the closed type.

Limits: generic `static abstract` methods, generic interface methods on structs, and types nested inside generic types report `ARC3001`. Specialisation is capped at 64 nested or 1,024 total instantiations (`ARC2013`).

## Classes, interfaces, and members

- Single inheritance, transitive base interface lists, implicit and explicit interface implementations, `virtual`/`override`/`abstract` dispatch, and `new` member hiding.
- Instance and static fields, `const` and `readonly` fields, field initialisers, and static constructors (running once on first relevant use, caching failures as `TypeInitializationException`).
- Constructors with `: base(...)` and `: this(...)`, object initialisers (`new T { Member = value }`) on classes, and record `with` expressions.
- Properties (auto-properties, get-only auto-properties assigned in constructors, custom get/set bodies) and indexers, including `++`, `--`, and compound updates through accessors.
- Partial classes across files, extension methods, nested types (in non-generic types), and expression-bodied members (`=> expr`).
- Method and constructor overloading, named arguments, optional parameter defaults, and `params T[]`.
- Deterministic finalisers `~T()` on classes; see [Finalisation](/memory-model#finalisation).

Not supported: `sealed`, default interface accessor bodies, and ref-returning properties or indexers. Note that a reference-typed parameter cannot be reassigned inside a method (`ARC2001`); copy it to a local first.

## Statements

| Statement | Support |
|---|---|
| `{ ... }`, local declarations (`var` / explicit) | Supported |
| `if` / `else if` / `else` | Supported |
| `for`, `while`, `do` / `while`, `break`, `continue` | Supported |
| `switch` | Constant labels, supported pattern cases with `when` guards, and `default` |
| `foreach` | Single-dimensional arrays and `IEnumerable<T>` / reference enumerators |
| `yield return`, `yield break` | Iterator methods and property getters; see [Core library and LINQ](/core-library#iterators) |
| `using` / `await using` | Declaration and expression forms on reference types implementing `IDisposable` or `IAsyncDisposable` |
| `try` / `catch` / `finally` / `throw` | Typed catch, catch-all, rethrow (`throw;`), and runtime exceptions |
| `lock` | Enters `Monitor` and exits it in a `finally` block |
| `checked` / `unchecked` | Overflow checking for integer arithmetic and conversions |
| `unsafe` / `fixed` | Scoped pointers and pinned arrays/fields; see [Spans, pointers and dynamic](/low-level-and-interop#scoped-unsafe-pointers-and-fixed) |

`lock (gate) { ... }` enters `Monitor` and exits it in a `finally` block.

Not supported (`ARC3001`): `goto`, exception filters (`catch ... when`), throw expressions, `using var` without a block, multiple resources in one `using`, and by-reference `foreach`.

### Exceptions

ArcSharp embeds a `System` exception hierarchy (`corelib/Exceptions.cs`) in every compilation:

- `Exception` (exposes `Message`)
- `SystemException`
- `ArithmeticException`, `DivideByZeroException`, `OverflowException`
- `IndexOutOfRangeException`, `InvalidCastException`, `NullReferenceException`, `ArrayTypeMismatchException`, `InvalidOperationException`, `NotSupportedException`, `NotImplementedException`, `ArgumentException`, `ArgumentNullException`, `ArgumentOutOfRangeException`, `FormatException`, `KeyNotFoundException`, `TypeInitializationException` (also exposes `TypeName` and `InnerException`), `RuntimeBinderException`

- `OperationCanceledException` and `System.Threading.Tasks.TaskCanceledException` expose the cancellation token. See [Cancellation and task composition](/delegates-and-async#cancellation-and-task-composition).

The runtime raises catchable `NullReferenceException`, `IndexOutOfRangeException`, `InvalidCastException`, `DivideByZeroException`, `OverflowException`, and `ArrayTypeMismatchException`. Every live reference is released during unwinding, and `finally` blocks and `using` cleanups run on both normal and unwind paths. An unhandled exception prints `Unhandled exception. Type: message` (followed by `[arc]` in `--verify` builds) and exits with code **70**.

## Expressions, operators, and patterns

- **Arithmetic & bitwise:** `+`, `-`, `*`, `/`, `%`, unary `-`, `&`, `|`, `^`, `~`, `<<`, `>>`, `>>>`, `++`, `--`, and compound assignments (`+=`, `-=`, etc.), including user-defined unary, binary, and conversion operators.
- **Logical & conditional:** `&&`, `||`, `!`, eager `&`/`|`/`^`, `?:`, `??`, `?.` (on a reference receiver when the result is a reference or the expression is a statement), and `switch` expressions.
- **Type tests & patterns:** `is`, `as`, checked casts `(T)x`, constant, relational, declaration, logical, property, positional, and array list patterns (with slices).
- **Literals:** integer (`42`, `42L`, `42U`, `42UL`), float/double (`3.5`, `3.5f`, `3.5d`), `char`, `string` (with `\n`, `\t`, `\r`, `\0`, `\"`, `\'`, `\\`, `\uXXXX`, `\UXXXXXXXX`), `true`, `false`, `null`, and interpolated strings (`$"..."`). Hex/binary literals, digit separators (`1_000`), scientific notation (`1e6`), verbatim strings (`@"..."`), and raw strings are not supported.

Not supported (`ARC3001`): `??=`, `?.` with a value result, `sizeof`, `nameof`, tuples, tuple/indexer patterns, collection initialisers, and `new[] { ... }` array initialisers.

## Differences from .NET

Most differences are deliberate consequences of deterministic ARC:

| Behaviour | .NET (CLR) | ArcSharp |
|---|---|---|
| **Object reclamation** | Deferred until GC runs | Immediate at the last strong release |
| **Finalisers (`~T()`)** | Asynchronous on finaliser thread; may resurrect | Synchronous on releasing thread, derived before base; resurrection rejected (`ARC2016` / exit 70) |
| **`GC.Collect` / `WaitForPendingFinalizers`** | Runs GC or waits for finaliser queue | Accepted no-ops reporting info `ARC3200` |
| **`GC.SuppressFinalize`** | Skips finaliser; object still collected later | Skips finaliser; object still torn down at last strong release |
| **`GC.ReRegisterForFinalize` / `GC.KeepAlive`** | Supported | `ReRegisterForFinalize` is `ARC3001`; `KeepAlive` is not in the library |
| **Strong cycles** | Collected by tracing GC | Warned (`ARC3100`), permitted, and leak if ignored; break with `WeakReference<T>` |
| **`WeakReference<T>.TryGetTarget`** | Often `true` until GC runs | Immediately `false` once the last strong reference is released |
| **Throwing finaliser** | Terminates process | Reported on stderr and ignored; teardown continues |
| **Unhandled exception** | Prints stack trace, non-zero exit | Prints `Unhandled exception. Type: message`, no stack trace, exits with code `70` |
| **`using` on `null`** | Throws `NullReferenceException` | Skips `Dispose()` |
| **String searches** | Culture-sensitive overloads available | Ordinal UTF-16 code-unit matching |
| **Null `Dictionary` keys** | Throws `ArgumentNullException` | Accepted (`null` equals only `null`, hashes to `0`) |
| **Formatting `float`/`double`** | Shortest round-trip representation | Six significant digits by default (or standard `F`/`E`/`G` format specifiers) |

## Library and parallel task surface

See [Core library](/core-library) for the supported process, console, file, text, time, JSON and networking APIs, and [Parallel tasks](/delegates-and-async#parallel-tasks) for worker-pool jobs and integer synchronisation.

## Known issues

No compiler defects are currently recorded in the repository's known-issues list. If you encounter unexpected behaviour, compare it against `dotnet run` and see [Troubleshooting](/troubleshooting#reporting-a-problem).

## Asynchronous stream methods

The byte-array asynchronous read and write methods and asynchronous flush
are available on streams, including cancellation-token overloads. See
[asynchronous streams](/core-library#asynchronous-streams).
