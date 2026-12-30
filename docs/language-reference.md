# Language reference

ArcSharp accepts a subset of C# 12. A program that ArcSharp accepts is meant to
be valid C# that the normal .NET toolchain also accepts, so you can build the
same source with `dotnet build` and compare the results.

This page lists what the subset contains, where it behaves differently from
.NET, and the known issues in the current compiler. Each statement on this page
was checked against the compiler; the [Known issues](#known-issues) section
records the behaviour as it is today, not as it is planned. The
[Roadmap](roadmap.md) is the direction: Roslyn, then a lifetime pass, then
deterministic finalisation, inside the
[compatibility target](roadmap.md#compatibility-target). None of that changes
what this page describes.

- [Program structure](#program-structure)
- [Types](#types)
- [Generics](#generics)
- [Classes, interfaces, and members](#classes-interfaces-and-members)
- [Statements](#statements)
- [Expressions and operators](#expressions-and-operators)
- [Literals](#literals)
- [Built-in library](#built-in-library)
- [Not supported](#not-supported)
- [Differences from .NET](#differences-from-net)
- [Known issues](#known-issues)

## Program structure

A program is one or more `.cs` files passed to the compiler together. Their
type declarations are merged into one program, so a class declared in one file
can be used from another.

- `using` directives are honoured. The compiler also adds a global
  `using System`, so `Console` resolves without one.
- Block-scoped and file-scoped `namespace` declarations are part of a type's
  identity. Two types with the same simple name in different namespaces are
  different types.
- Only type declarations may appear at the top level. Top-level statements are
  not supported.
- The entry point is `static Main()` or `static Main(string[] args)`, returning
  `void`, `int`, `Task` or `Task<int>`. An `int` result sets the process exit
  code. The array contains the arguments after the executable name.
  See [Process arguments, console and environment](features/process-and-console.md).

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
| `byte`, `sbyte` | 8 bits | Explicit integer casts and single-dimensional arrays are supported |
| `short`, `ushort` | 16 bits | Explicit integer casts and single-dimensional arrays are supported |
| `int`, `uint` | 32 bits | |
| `long`, `ulong` | 64 bits | |
| `float` | 32 bits | |
| `double` | 64 bits | |
| `decimal` | 128 bits | Exact base-ten arithmetic with a scale of up to 28. See [Decimal](features/decimal.md) |

Integer arithmetic wraps on overflow by default. In a `checked` context,
arithmetic overflow and out-of-range numeric conversions raise `OverflowException`.
An `unchecked` context restores the default arithmetic behaviour.

For `float` and `double`, a comparison involving NaN returns true for `!=`
and false for `==`, `<`, `<=`, `>`, and `>=`.

Value types never live on the heap on their own and never take part in
reference counting until boxed. Struct and nullable values are stored inline
in the local, field, array element, or parameter that holds them. Enums use
their underlying integer representation. See [Nullable values](features/nullable-values.md).

### Reference types

- **Classes** you declare.
- **Record classes**, with the members C# writes for them. Record structs and generic records are not supported. See [Record classes](features/records.md).
- **`string`**, an immutable sequence of UTF-16 code units.
- **Single-dimensional arrays** `T[]` of supported value and reference types.
  Multi-dimensional and jagged array syntax
  (`int[,]`, `int[][]`) is not supported.
- **`System.WeakReference<T>`**, where `T` is a reference type. It can be used
  in fields, locals, and generic arguments. See
  [Memory model](memory-model.md).

Reference storage defaults to `null` before any explicit initialiser runs.

### Structs

A struct is a value type you declare. Struct values are stored inline: in a
local, in a field of a class or another struct, or behind a `ref`, `out`, or
`in` parameter. Assigning a struct copies it, and the copy owns its own
reference fields.

```csharp
struct Point
{
    public int x;
    public int y;

    public Point(int x, int y) { this.x = x; this.y = y; }
    public int Sum() { return x + y; }
}

class Program
{
    static void Main()
    {
        Point a = new Point(2, 3);
        Point b = a;              // b is a copy
        b.x = 10;                 // a.x is still 2
        Console.WriteLine(a.Sum());
    }
}
```

Supported:

- Instance fields of value, reference, struct, and `WeakReference<T>` type.
- Constructors, instance methods, return values, and parameters passed by value
  or by `ref`/`out`/`in`.
- Struct locals, arrays, static fields and properties, struct fields inside
  classes and other structs, and struct assignment.
- Copying a struct retains its reference fields; dropping a struct value
  releases them.
- Struct interface implementations and boxing to supported reference types.
- A `ToString()` override can format the struct for `Console.Write` or
  `Console.WriteLine`.

Not supported yet, each reported as `ARC3001`:

- A struct that contains itself, directly or through another struct.
- `using` a struct resource.

## Generics

Generic classes, structs, interfaces, and methods are specialised
for each closed set of type arguments. For example, `Box<int>` and
`Box<string>` have separate layouts, type descriptors, methods, destructors,
and static fields. Nested arguments such as `Box<Box<string>>` are supported,
as are arrays and `WeakReference<T>` as type arguments.

Methods accept explicit arguments, such as `Identity<int>(42)`. Roslyn infers
the rest with the full C# rules, so `Identity(42)` infers `int`, and
`Pick(1, 2.5)` infers `double`. A non-generic overload wins when its
conversions are equally good.

```csharp
using System;
class Program
{
    static T Identity<T>(T value)
    {
        return value;
    }

    static void Main()
    {
        Console.WriteLine(Identity<int>(42));
    }
}
```

Output: `42`.

Constraints support `class`, `class?`, `struct`, `unmanaged`, `notnull`,
base classes, interfaces, other type parameters, and `new()`. They are checked when a closed type or method is used;
Roslyn reports constraint failures with `CS` diagnostics. A `new()` reference argument must be concrete
and have a public parameterless constructor, or an implicit default constructor.
Parameterless construction of primitive value types produces zero.

Struct type arguments can be stored inline, passed by value, returned, and
placed in arrays. Virtual methods
on generic classes and methods of generic interfaces work. Methods that are
themselves generic can be `virtual`, `abstract`, overrides, or interface
members, except that a struct cannot implement a generic interface method
(`ARC3001`). Interfaces can declare `static abstract` and `static virtual`
members, including operators, that code calls through a constrained type
parameter, but a generic `static abstract` method is `ARC3001`. See
[generic dispatch](features/generic-dispatch.md). Method type parameters must
not shadow enclosing type parameters.
Templates are checked when instantiated. Generic interfaces support covariant
and contravariant dispatch for reference type arguments. Types nested in
generic types remain unsupported. `default(T)` uses the closed type's zero
or null value. The compiler caps specialisation at 64 nested
instantiations and 1024 total type/method instantiations (`ARC2013`).

## Classes, interfaces, and members

### Classes

```csharp
abstract class Shape : IShape
{
    public int width;
    public static int count;

    public Shape(int width) { this.width = width; }
    public virtual int Area() { return 0; }
}

class Square : Shape
{
    public Square(int side) : base(side) { }
    public override int Area() { return width * width; }
}
```

Supported:

- Single inheritance from one base class, and any number of interfaces.
- Instance and static fields.
- Constructors, including `: base(...)` and `: this(...)` initialisers.
- Instance and static field initialisers. A declaring constructor can assign
  its get-only auto-properties. Inherited auto-properties use their declaring
  type's accessors.
- Instance and static methods.
- `virtual` and `override` methods, dispatched through a virtual table.
- The modifiers `public`, `private`, `protected`, `internal`, `static`, and
  `abstract` on a class, and `new` on a member.
- Instance and static properties and indexers with accessor bodies, and auto-properties:
  `public string Name { get; set; }` and `public static int Count { get; set; }`.
- A finaliser, `~T()`, with no parameters and no modifiers. See
  [Finalisers](#finalisers).

Classes and structs can declare `const` and `readonly` fields. Non-generic
types can contain nested types. Methods, constructors and supported operators
can use an expression body (`=> expr`).

An explicit static constructor runs once, after static initialisers, on the
first relevant use of the type. A failure surfaces as
`TypeInitializationException` on the triggering use and on later uses.

Partial classes, including parts in different files, and extension methods
are supported. `++`, `--` and compound assignments work through properties and
indexers that have accessor bodies, except through a struct receiver. See
[Updates through accessors](features/accessor-updates.md) and
[Extension methods and partial types](features/extensions-partial.md).

Not supported yet: `sealed`, types nested in
generic types,
default interface accessor bodies, and ref-returning properties and indexers.
Method and constructor calls accept
named arguments, optional defaults and `params T[]`.

Access modifiers are accepted but **not enforced**. Code in one class can read
another class's `private` field.

### Finalisers

A class can declare `~T()`. It runs when the last strong reference to the
object is released, on the thread that released it, before the object's fields
are released. A derived class's finaliser runs first, then its base class's.

```csharp
using System;

class Base
{
    ~Base() { Console.WriteLine("Base finaliser"); }
}

class Derived : Base
{
    Base child;

    public Derived() { child = new Base(); }

    ~Derived() { Console.WriteLine("Derived finaliser"); }
}

class Program
{
    static void Main()
    {
        Derived d = new Derived();
        d = null;
        Console.WriteLine("after release");
    }
}
```

Built with `--verify`, the program prints:

```text
Derived finaliser
Base finaliser
Base finaliser
after release
[arc] alloc=6 dead=6 freed=6 live=0
```

The first two lines are the `Derived` object: its own finaliser, then the one
it inherits. The third line is the `Base` object that `Derived` held, which is
finalised after its owner. The `Derived` finaliser could still have used
`child`.

- `GC.SuppressFinalize(obj)` skips the finaliser of one object.
- A finaliser must not store `this` where it outlives the finaliser. The
  compiler rejects the stores it can see (`ARC2016`), and the runtime aborts
  the program with exit code 70 for the rest.
- `GC.Collect()` and `GC.WaitForPendingFinalizers()` compile and do nothing.
  They report info `ARC3200`.
- `GC.ReRegisterForFinalize` is rejected (`ARC3001`).
- Objects in a strong cycle, and objects held by a static field, are never
  released, so their finalisers do not run.
- A finaliser that throws is reported on stderr and then ignored. Teardown of
  the object continues, and the code that released the last reference does not
  see the exception.

The contract and the design are in the [memory model](memory-model.md#finalisation)
and [Deterministic finalisers](features/finalisers.md).

### Interfaces

Interfaces declare methods without bodies. A class implements an interface by
listing it after the colon and declaring a public method with the same name and
parameter count. Calls through an interface-typed variable are dispatched at
run time.

The binder reports an error if a class does not implement every interface
method. A derived interface inherits its base interfaces' dispatch slots.

### Methods and overloading

A type may declare several methods with the same name. The call binds to the
method whose parameters accept the arguments. When more than one method is
applicable, the one with more parameters of exactly the argument's type is
chosen. If two methods still match equally, the compiler reports that the call
is ambiguous.

Constructors follow the same rule, so `new Box(1)` and `new Box("a")` can both
exist. Two declarations with the same name and the same parameter types are an
error.

### Parameters

- By-value parameters of any supported type.
- `ref`, `out`, and `in` parameters, for value and reference types. The caller
  passes a variable, field, or array element with the matching keyword.
- `out var name` and `out Type name` declare a local at the call site.
- A reference-typed parameter cannot be reassigned inside the method. Copy it
  into a local first.
- A `ref`, `out`, or `in` argument lasts for that call. When the slot is a
  field or an array element, the compiler keeps the containing object alive
  until the call returns, even if the method clears every variable that named
  it. A local, a static field, and a `ref` parameter passed on to another call
  need no extra retain.
- An `in` parameter is read-only, including the fields of an inline struct.
  Assigning that storage, passing it as `ref` or `out`, or calling an instance
  method on an `in` struct is [`ARC2015`](diagnostics.md#arc2015). A reference
  loaded from the struct is a different object and can still be written.
- Ref locals may alias locals, parameters, fields, array elements and
  ref-returning members. Ref returns and ref fields preserve the heap
  owner of an interior address. See [Managed references](features/array-ref-locals.md).

## Statements

| Statement | Notes |
|---|---|
| Block `{ ... }` | |
| Local declaration | `int x = 1;` or `var x = 1;`. `var` requires an initialiser. |
| Expression statement | Assignment, a method call, or `new`. |
| `if` and `else`, including `else if` | The condition must be `bool`. |
| `while` | |
| `do`/`while` | Evaluates the condition after each iteration. |
| `break`, `continue` | `break` exits the innermost switch or loop. `continue` advances the innermost loop. |
| `switch` | Constant cases, supported pattern cases with optional `when` guards, and `default`. |
| `foreach` | Iterates over single-dimensional arrays and supported reference enumerators, including `IEnumerable<T>`. See [Enumerable foreach](features/enumerable-foreach.md). |
| `yield return`, `yield break` | Iterator methods and property getters that return `IEnumerable<T>`, `IEnumerator<T>`, `IEnumerable` or `IEnumerator`. See [Iterators](features/iterators.md). |
| `for` | Each of the three clauses is optional. |
| `using` | `using (var x = expr) { ... }` or `using (expr) { ... }`. See below. |
| `return` | With or without a value. |
| `checked`, `unchecked` | Set overflow behaviour for the enclosed operations. |
| `try`, `catch`, `finally` | See [Exceptions](#exceptions). |
| `lock` | `lock (gate) { ... }` enters `Monitor` and exits it in a `finally` block. See [Synchronisation](features/synchronisation.md). |
| `throw` | `throw expr;` and the rethrow `throw;`. See [Exceptions](#exceptions). |
| `unsafe`, `fixed` | Scoped access to numeric storage via stack addresses or pinned fields and arrays. See [Scoped pointers and `fixed`](features/unsafe-pointers.md). |

Not supported: tuple, extension-method and indexer patterns, list patterns on types other than arrays, and `goto`.

### Exceptions

`try` accepts any number of `catch` clauses, an optional `finally` block, or
both. A `catch` names an exception type, optionally with a variable, or it has
no type and catches everything. Clauses are tried in order, and a clause
matches when the exception is an instance of its type.

```csharp
try
{
    Process(order);
}
catch (ArgumentException e)
{
    Console.WriteLine("bad argument: " + e.Message);
}
catch
{
    Console.WriteLine("something else");
    throw;
}
finally
{
    Console.WriteLine("done");
}
```

ArcSharp ships a small exception library in the `System` namespace. The
compiler adds it to every program, so no reference is needed:

| Type | Base |
|---|---|
| `Exception` | `object` |
| `SystemException` | `Exception` |
| `ArithmeticException` | `SystemException` |
| `DivideByZeroException`, `OverflowException` | `ArithmeticException` |
| `IndexOutOfRangeException`, `InvalidCastException`, `NullReferenceException`, `ArrayTypeMismatchException`, `InvalidOperationException`, `NotSupportedException`, `NotImplementedException`, `ArgumentException`, `TypeInitializationException` | `SystemException` |
| `ArgumentNullException` | `ArgumentException` |
| `ArgumentOutOfRangeException` | `ArgumentException` |
| `FormatException` | `SystemException` |
| `OperationCanceledException` | `SystemException` |
| `System.Threading.Tasks.TaskCanceledException` | `OperationCanceledException` |

Most of these types have a parameterless constructor that sets a default
message and a constructor that takes a `string` message.
`ArgumentOutOfRangeException` and `FormatException` expose the parameterless
constructor. `Message` is read-only. A derived exception class can add fields.

The runtime raises these exceptions itself: `NullReferenceException` for a
member access, call, `.Length`, element access, or `throw null` on a null
reference, `IndexOutOfRangeException` for an array index outside the array,
`InvalidCastException` for a failed class cast, `DivideByZeroException` for `/`
and `%` by zero, `OverflowException` for the minimum value divided by -1 and
for an array created with a negative length or a `ulong` length above
`long.MaxValue`, and
`ArrayTypeMismatchException` for a store into a covariant array that the
element type does not accept.

Every reference the code owns is released on the way out, whether the exit is a
normal return or an exception. A `finally` block, and the `Dispose()` call of a
`using` statement, run on both paths. A release that reaches zero during
unwinding runs the object's finaliser at that point. An exception thrown while
another is already unwinding replaces it. See
[Exceptions](features/exceptions.md) for how this is built.

An exception that nothing catches ends the program. The runtime prints
`Unhandled exception. Type: message` on stderr, then the `[arc]` line (in a `--verify` build), and the
process exits with code 70. The counts on that line are balanced, because the
unwind released everything.

Not supported: exception filters (`catch ... when`) and throw expressions are
rejected with `ARC3001`. The base exception exposes `Message`.
`TypeInitializationException` additionally exposes `TypeName` and `InnerException`.

### `using` and `IDisposable`

`using` maps a resource to an explicit `Dispose()` call. When the statement's
block is left, the compiler calls `Dispose()` and then releases the resource.
`Dispose()` is not a finaliser. If that release was the last strong reference,
teardown follows at that moment. A finaliser still runs only at the last
strong release, and it does not call `Dispose()`. Both forms are supported, one resource per
statement:

```csharp
using (Logger log = new Logger("a")) { ... }   // declaration form
using (var log = new Logger("a")) { ... }      // with 'var'
using (log) { ... }                            // expression form
```

The resource type must implement `System.IDisposable`. When the resource's
static type is an interface, `Dispose` is dispatched through the itable;
otherwise a `virtual` `Dispose` dispatches through the vtable. The resource
type must be a reference type, and the resource must have an initialiser.
The compiler reports [`ARC2011`](diagnostics.md#arc2011) when the resource is
not disposable.

Differences from .NET:

- The cleanup runs on every path out of the body: block completion, `return`,
  and an exception. If the body throws and `Dispose()` then throws too, the
  exception from `Dispose()` replaces the first one, as in .NET.
- A `null` resource does nothing at scope exit, where .NET throws
  `NullReferenceException` from the `Dispose` call.
- `using var x = ...;` declarations without a block, and multiple resources in
  one statement (`using (a = ..., b = ...)`), are not supported.

### Enums

Enums use their declared integral width and signedness. Enum values can be
stored in fields, locals and arrays, passed to methods, used in constant-label
switches, and converted explicitly to and from numeric values. Enum boxing
and unboxing remain unsupported. See [Enums](features/enums.md).

Classes inherit interfaces through their base class and through base interface
lists. Both implicit and explicit implementations dispatch through native
interface slots. See [Base interfaces](features/base-interfaces.md).

### Delegates

A `delegate` declaration, generic or not, creates a delegate type. A method group converts to it, and `+`, `-`, `+=`, `-=`, `==` and `!=` work on delegates, as does `?.Invoke(...)`. A multicast call returns the value of its last handler. The delegate holds its target strongly. `System.Action`, `System.Func` and `System.Predicate<T>` are available. A method group or a lambda can be the handler. See [Delegates](features/delegates.md) for the limits, including that `ARC3100` cannot see a cycle that runs through a method-group delegate.

A class can declare a non-virtual field-like event, including a static event. Use `+=` to subscribe and `-=` to unsubscribe. The declaring class can read, invoke or assign the backing delegate. Event storage owns its handlers strongly, and `ARC3100` can warn when a subscribed lambda captures its publisher. See [Events](features/events.md).

## Expressions and operators

User-defined unary, binary and conversion operators work with supported
by-value signatures, including struct values. Compound assignment, increment
and decrement can call overloads on supported storage. Overloaded `&&` and `||`
use the declared truth operator to decide whether to evaluate the right operand.

| Category | Operators and forms |
|---|---|
| Arithmetic | `+`, `-`, `*`, `/`, `%`, unary `-` |
| Comparison | `==`, `!=`, `<`, `<=`, `>`, `>=` |
| Logical | `&&`, `\|\|`, `!`, and eager Boolean `&`, `\|`, `^` |
| Integral bitwise and shifts | `&`, `\|`, `^`, `~`, `<<`, `>>`, `>>>` |
| Assignment | `=`, `+=`, `-=`. Assignment can be used as an expression. |
| String | `+` concatenates a string with a string, number, or `bool` |
| Type tests and patterns | `x is T`, `x as T`, casts `(T)x`, and supported constant, relational, declaration, logical, property, positional and array list patterns. Interface patterns on reference inputs test the runtime type. Constant and relational patterns support `decimal` and non-null `decimal?` values. |
| Object creation | `new T(args)`, `new T { Member = value }` on classes, `new T[n]` with an `int`, `uint`, `long` or `ulong` length (the same types index an array), `new WeakReference<T>(x)`, and `with` on records. See [Object initialisers](features/object-initialisers.md) |
| Access | Fields, properties, static members, `this`, `base` constructor calls, array indexing `a[i]` |
| Choice | `condition ? first : second` and `switch` expressions with supported patterns |
| Grouping | Parentheses |

Prefix and postfix `++` and `--` work on numeric locals, parameters, fields
array elements and non-virtual auto-properties. These storage forms also accept compound
assignments `+=`, `-=`, `*=`, `/=`, `%=`, `&=`, `|=`, `^=`, `<<=`, `>>=`
and `>>>=`. String storage accepts `+=` for supported concatenation operands.

The `??` operator can select a fallback for a nullable value or a reference.
A nullable value also accepts compound assignment, `++` and `--`, user-defined lifted operators, and boxing when it is a nullable struct. A nullable primitive still cannot be boxed.
`decimal` supports the arithmetic, comparison, increment and conversion operators, including on `decimal?`.
The null-conditional operator `?.` works on a reference receiver when the result is a reference or the expression is a statement, such as `handler?.Invoke(1);`.
Not supported: `??=`, `?.` with a value result, `typeof`, `sizeof`,
`nameof`, tuples, tuple and indexer patterns, collection
initialisers, and object initialisers on structs.

### Lambdas

Expression and block lambdas can target any delegate type in the program,
generic or not, and `System.Action`, `System.Func` and `System.Predicate<T>`.
Their parameters and results are by value. Lambdas can be nested and can
capture ordinary locals, `foreach` iteration variables, by-value
parameters and class receivers. Captured variables are shared and remain
available after the method returns.

Synchronous local functions can call one another recursively or convert to
delegates. They support generic specialisation and by-reference parameters.
See [Nested closures and local functions](features/nested-closures.md) for
the capture rules and current limits.

### LINQ and anonymous types

LINQ to objects works over `IEnumerable<T>`, in method syntax and in query
syntax (`from`, `where`, `select`, `let`, `join`, `orderby`, `group by`, `into`,
and several `from` clauses). Each operator is lazy, as in .NET, and raises the
same exceptions. An array converts to `IEnumerable<T>`.

```csharp
var evens = from n in numbers where n % 2 == 0 select new { n, Square = n * n };
```

An anonymous type is a generated class with value equality, `GetHashCode` and a
`ToString` that prints `{ n = 2, Square = 4 }`. An anonymous type that uses a
type parameter is `ARC3001`. Sorting needs a primitive, a string, or a type with
its own `CompareTo`, or an `IComparer<TKey>`. `float`, `double` and `decimal`
cannot be collection elements or keys. `Min` and `Max` over an empty sequence
always raise `InvalidOperationException`. `new[] { ... }` array initialisers are
still unsupported. See [LINQ and anonymous types](features/linq.md) for the
operators and every limit.

### Async methods and disposal

Class methods can return `Task`, `Task<T>` or `ValueTask` with `async`. Awaiting
one of these types resumes with its result or raises its exception. Use
`await Task.Yield()` to yield to the cooperative scheduler. `Main()` or `Main(string[] args)` returning `Task` or `Task<int>` can await work before the program exits.

`await using` accepts a reference type implementing `IAsyncDisposable` and
awaits `DisposeAsync()` on every exit from the resource scope. See [Async
methods and tasks](features/async.md) for the supported library and limits.

### Parallel tasks

`Task.Run(Action)`, `Task.Run<T>(Func<T>)`, `Task.WhenAll(Task[])` and `Task.WhenAll(Task, Task)` support parallel jobs. `Environment.CurrentManagedThreadId` identifies the executing thread. `System.Threading.Interlocked` supports `int` and `long` overloads of `Increment`, `Decrement`, `Add`, `Exchange` and `CompareExchange`, and `long` `Read`. `Volatile`, `Monitor`, `lock`, `SemaphoreSlim`, `TaskCompletionSource<T>` and the concurrent collections are described in [Synchronisation](features/synchronisation.md).

ArcSharp supports parallel tasks on a lazy four-worker native pool. Thread-confined objects use non-atomic counts. Before a worker can observe an object, the runtime publishes its reachable graph and switches its counts to synchronised operations for the rest of its lifetime. Shared reference slots coordinate reads, retains and replacement; weak promotion coordinates with finalisation. Applications must still synchronise compound mutations of shared data. See [Parallel tasks](features/parallel-tasks.md).

### Conversions

Implicit conversions:

- From `int` to `long`, and from `char` to `int` or `long`.
- Between numeric types.
- From any integer type or `char` to `decimal`. Conversions from `float` and `double` to `decimal`, and every conversion from `decimal`, are explicit. A conversion to an integer type truncates and raises `OverflowException` when the value does not fit.
- From a class to its base class or to an interface it implements.
- From `S[]` to `T[]` when `S` converts to `T` as a reference (array
  covariance). A store into such an array is checked at run time.
- From `null` to any reference type.

Explicit casts `(T)x` are accepted when `T` is `int`, `long`, `bool`, `string`,
`char`, `float`, `double`, or a class or interface name. A cast to a class is
checked at run time and throws `InvalidCastException` when the object is not an
instance of that class. A `null` passes the cast. Use `as` or `is` when the
object might be of a different type.

## Literals

| Kind | Examples |
|---|---|
| Integer | `42`, `42L`, `42U`, `42UL` |
| Floating point | `3.5` (a `double`), `3.5d`, `3.5f` |
| Character | `'a'`, `'\n'`, `'\u0041'` |
| String | `"hello"`, `"tab\there"`, `"\u0041"` |
| Boolean and null | `true`, `false`, `null` |

The escape sequences `\n`, `\t`, `\r`, `\0`, `\"`, `\'`, `\\`, `\u` followed by
four hex digits, and `\U` followed by eight hex digits work in character and
string literals. `"\u0041"` is `A`. A `\u` or `\U` sequence that is not valid
hex, or a code point above U+10FFFF, is Roslyn error `CS1009`. A character literal
cannot hold a code point above U+FFFF. Hexadecimal and binary literals, digit
separators (`1_000`), exponents (`1e6`), verbatim strings (`@"..."`), and raw
strings are not supported. Ordinary interpolated strings support alignment and
the numeric formats described under [Strings and formatting](features/strings.md).

Comments use `//` and `/* ... */`.

## Built-in library

ArcSharp provides a small library for console output, strings, weak references,
collections, LINQ, tasks, reflection, exceptions, files, UTF-8, time, streaming JSON and networking.

| Member | Notes |
|---|---|
| `Console.Write(x)`, `Console.WriteLine(x)` | `x` is a `string`, `bool`, `char`, integer, `float`, or `double`. A `char` prints as the character. `Console.WriteLine()` with no argument prints an empty line. |
| `Console.ReadLine()`, `Console.In.ReadLine()` | Read UTF-8 from standard input and return a line or null at end of input. |
| `Console.Out`, `Console.Error` | Direct calls to `Write(string)`, `WriteLine(string)` and `WriteLine()` on the corresponding stream. |
| `Environment.GetEnvironmentVariable(string)` | Read a variable in the current process. Missing variables return null. |
| `Environment.CurrentDirectory` | Read or write the process current directory. See [File and stream utilities](features/file-utilities.md). |
| `decimal.Zero`, `One`, `MinusOne`, `MaxValue`, `MinValue` | Constants of `decimal`. `Console.Write`, `Console.WriteLine`, string concatenation and `ToString()` print a decimal |
| `Math`, `MathF`, `Random`, primitive `Parse`, `Convert` | See [Numerics and primitive conversions](features/numerics.md) |
| `array.Length` | Number of elements |
| `str.Length`, `str[index]` | Count and access UTF-16 code units |
| `Substring`, `Equals`, `Contains`, `IndexOf`, `StartsWith`, `EndsWith`, `Replace`, `Trim` | String search and comparison use ordinal code-unit matching |
| `Split`, `Join`, `TrimStart`, `TrimEnd`, invariant case, `PadLeft`, `PadRight`, `Insert`, `Remove`, `LastIndexOf`, `ToCharArray`, `char` classification, `Guid`, `Regex` | See [Strings, characters, Guid and regular expressions](features/text-utilities.md) |
| `string.Concat`, `string.IsNullOrEmpty`, `string.IsNullOrWhiteSpace` | `Concat` accepts two to four string arguments |
| `ToString()`, numeric `ToString(format)`, `string.Format` | See the supported formats and argument types in [Strings and formatting](features/strings.md) |
| `System.Text.StringBuilder` | Constructors with no arguments or a string, `Length`, `Append`, `AppendLine`, `Clear` and `ToString`. Appends use a growing UTF-16 buffer and `ToString` returns an immutable snapshot. |
| `new WeakReference<T>(target)` | |
| `weak.TryGetTarget(out T target)` | Returns `true` and a strong reference if the target is alive |
| `weak.SetTarget(target)` | |
| `List<T>`, `Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>`, `Stack<T>` | Count, indexers, generic enumeration and the other members listed in [Collections](features/collections.md) |
| `Array.Copy`, `Array.Sort`, collection interfaces, `ReadOnlyMemory<T>` | See [Arrays, memory and collection contracts](features/collection-contracts.md) |
| `Task.CompletedTask`, `Task.FromResult(value)`, `Task.Yield()`, `Task.Delay(int)`, `Task.Delay(TimeSpan)` | Completed tasks, cooperative suspension and [monotonic delays](features/async-timers.md) |
| `Task`, `Task<T>`, `ValueTask`, `ValueTask<T>`, `IAsyncDisposable` | See [Async methods and tasks](features/async.md) |
| `CancellationToken`, `CancellationTokenSource`, `Task.IsCanceled`, `Task.WhenAny`, `Task.WhenAll` | [Cancellation and task composition](features/cancellation-and-task-composition.md) |
| `typeof(T)`, `object.GetType()`, `Type.Name`, `Type.BaseType`, `Type.GetFields()`, `Type.GetMethods()` | Inspect metadata for supported types and their emitted public members. See [Limited reflection](features/reflection.md). |
| Files, directories, streams, UTF-8, integer `TryParse`, ordinal comparisons | [Files and text](features/files-and-text.md) |
| `File.Copy`, `File.Move`, path helpers, `SetLength`, `CopyTo`, `Memory<byte>` stream overloads | [File and stream utilities](features/file-utilities.md) |
| `Stream.ReadAsync`, `WriteAsync`, `FlushAsync` with byte arrays and cancellation tokens | [Overlapped file operations](features/async-files.md) |
| `TimeSpan`, `Stopwatch`, `DateTimeOffset`, `MemoryStream`, streaming JSON | [Time and JSON](features/time-and-json.md) |
| `JsonDocument`, `JsonElement`, `JsonSerializer` | [JSON documents and typed serialisation](features/json-documents.md) |
| `Task.Run`, `Task.WhenAll`, `Interlocked`, `Environment.CurrentManagedThreadId` | [Parallel tasks](features/parallel-tasks.md) |
| `Monitor`, `lock`, `Volatile`, `SemaphoreSlim`, `TaskCompletionSource<T>`, concurrent collections | [Synchronisation](features/synchronisation.md) |
| Typed JSON, async files, custom sort and parallel collections together | [Data transformation](features/data-transformation.md) |
| `dynamic` | Calls, field and property reads and writes, and conversions that bind at compile time to a class the program declares. A member that no class can satisfy is `ARC2017`, and a receiver of another class raises `RuntimeBinderException`. See [Limited `dynamic`](features/dynamic.md). |
| `IPAddress`, `IPEndPoint`, `Dns`, sockets, TCP, UDP, `Uri`, `SslStream`, `HttpClient` and `HttpListener` | [Networking](features/networking.md) |

The reference assembly provides these types under their standard `System`
names.

## Not supported

These features are not implemented. The
[compatibility target](roadmap.md#compatibility-target) is the surface this
runtime is aiming at. It is smaller than the whole of C# and the whole of the
.NET libraries. The list below is what the compiler rejects today, including
items that target marks as full and items it marks as limited.

- Generic features outside the subset described under [Generics](#generics).
- Exception filters (`catch ... when`), throw expressions, and the exception
  types that are not listed under [Exceptions](#exceptions).
- Custom, virtual, abstract, override, extern, interface and struct events, and delegates bound to library methods or to struct instance methods. Record structs, generic records, and records with a struct or array member are also rejected.
- Async lambdas, async local functions, async iterators, async methods in structs and `async void`. Lambdas with `ref` parameters or results, anonymous methods and iterators in structs or local functions are also rejected.
- `Cast` or `OfType` with a non-class element type, `IQueryable` and PLINQ. See [LINQ and anonymous types](features/linq.md#limits).
- Direct OS thread creation and joining, and threading APIs outside the documented [parallel task subset](features/parallel-tasks.md).
- Reflection APIs outside [the supported metadata surface](features/reflection.md), attributes, and unsafe operations outside [scoped pointer access](features/unsafe-pointers.md).
- `dynamic` outside [the bound surface](features/dynamic.md#what-is-supported): operators, compound assignment, `await`, indexers, constructors, delegate invocation, named or `ref` arguments, explicit type arguments, `foreach`, and conversions to primitives, strings or interfaces.
- The struct restrictions listed under [Structs](#structs).
- By-reference `foreach`.
- `stackalloc` converted to a pointer. See [Spans and stack allocation](features/array-spans.md) for the span forms.

Unsupported constructs are reported as `ARC3001` by the compiler, with a
message that names the construct. The same rule is available in an ordinary
`dotnet build` through the Roslyn analyser in `analyzers/ArcSharp.Analyzers`.
Roslyn reports a C# binding diagnostic for APIs absent from the reference
assembly. See [Diagnostics](diagnostics.md).

## Differences from .NET

These behaviours differ from the same source built with .NET. Most of them are
deliberate consequences of ARC. A row that the compiler does not implement yet
says so. The finalisation contract is the runtime's compatibility profile.

| Behaviour | .NET | ArcSharp |
|---|---|---|
| When an object is reclaimed | Some time after it becomes unreachable, when the garbage collector runs | Immediately, when its last strong reference is released. Leaving a lexical scope finalises the object only when that is also the last strong release |
| C# finaliser (`~T()`) | Runs later, on the finaliser thread, and may resurrect the object | Runs synchronously on the releasing thread, derived class before base, before children are released. Resurrection is prohibited: a visible store of `this` is `ARC2016`, and a hidden one aborts the program with exit code 70. The contract is in the [memory model](memory-model.md#finalisation) |
| `GC.Collect`, `GC.WaitForPendingFinalizers` | Collect, or wait for the finaliser queue | Accepted no-ops, with info `ARC3200` |
| `GC.SuppressFinalize` | Skips the finaliser. The object is still collected later | Skips the finaliser and still tears the object down at the last strong release |
| `GC.ReRegisterForFinalize`, `GC.KeepAlive` | Turn finalisation back on, or keep an object alive to a point | `ReRegisterForFinalize` is `ARC3001`. `KeepAlive` is not in the library |
| `Dispose` and finalisation | Often paired by convention. The finaliser is a backstop | Separate. A finaliser does not call `Dispose`. `using` is an explicit call |
| Reference cycles | Collected. Finalisers of cyclic objects may still run | Permitted. `ARC3100` warns when the type graph can form one. An ignored warning, including in a library, leaks, and a finaliser in the cycle does not run. `WeakReference<T>` breaks the cycle |
| `WeakReference<T>.TryGetTarget` after the last strong reference is gone | Usually still `true`, until a collection runs | Always `false`. The weak reference does not keep the object alive |
| String searches | Some overloads use the current culture | Search and comparison use ordinal UTF-16 code units |
| Null dictionary keys | `Dictionary<TKey, TValue>` throws `ArgumentNullException` | Accepted. A null key equals only null and hashes to 0. See [Collections](features/collections.md#null-elements-and-keys) |
| Numeric formatting | Standard and custom format strings and culture providers | A subset of invariant standard formats |
| `(decimal)` of a `double` | The exact binary value, rounded to 28 digits, in current .NET | The same. Older .NET versions rounded to 15 digits |
| Formatting a `decimal` | `ToString` takes formats and a culture | `ToString()` and string concatenation only. The result is digits, an optional minus sign and a point |
| `Random` sequences | The runtime generator | A documented xoshiro256** generator. Seeded sequences can differ from .NET |
| Formatting a `double` or `float` | Shortest round-trippable form, such as `0.3333333333333333` | Six significant digits, such as `0.333333` |
| Null dereference, index out of range, invalid class cast, integer division by zero, array type mismatch | `NullReferenceException`, `IndexOutOfRangeException`, `InvalidCastException`, `DivideByZeroException`, `ArrayTypeMismatchException`, all catchable | The same exceptions, all catchable. See [Exceptions](#exceptions) |
| Unhandled exception | Prints the type, message, and stack trace, and exits with a non-zero code | Prints `Unhandled exception. Type: message`, then the `[arc]` line in a `--verify` build, and exits with code 70. There is no stack trace |
| Exception members | `Message`, `InnerException`, `StackTrace`, `ToString()`, and more | The base exposes `Message`. `TypeInitializationException` exposes `TypeName` and `InnerException`. |
| Exception filters and throw expressions | Supported | `ARC3001` |
| Exception while another is in flight | A `finally` block that throws replaces the exception in flight | The same. The replaced exception is released |
| `catch` of a type that is not an exception | Compile error | Compile error from Roslyn |
| Exception thrown by a finaliser | Terminates the process on current .NET | Reported on stderr as `[arc] exception in finaliser of T ignored: ...`, then ignored. Teardown continues, and the code that released the last reference does not see it |

## Known issues

No defects are recorded at the moment.

If you find a difference that is not listed above, check it against
`dotnet run` first, then record it here with a reproduction.
