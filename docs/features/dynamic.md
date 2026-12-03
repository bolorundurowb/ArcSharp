# Limited `dynamic`

`dynamic` is accepted when each use can be bound, at compile time, to a member
of a class that the program declares. Every other use is rejected. The CLR
runtime binder is not a target, and the compiler does not search for members
while the program runs.

```csharp
class Cat
{
    public string Speak() { return "Meow"; }
}

class Dog
{
    public string Speak() { return "Woof"; }
}

static class Program
{
    static string Hear(dynamic animal)
    {
        string sound = animal.Speak();
        return sound;
    }

    static void Main()
    {
        Console.WriteLine(Hear(new Cat()));
        Console.WriteLine(Hear(new Dog()));
    }
}
```

The program prints `Meow` and `Woof`. A receiver that is a `Robot` with no
`Speak` method would raise `RuntimeBinderException`.

## What is supported

A value of type `dynamic` is an ordinary reference to an object, so it follows
the usual ARC rules. A member access on a dynamic receiver works when it is one
of these:

| Use | Notes |
|---|---|
| Calling an instance method | The method must be non-generic and have no `ref`, `out` or `in` parameters. |
| Reading a field or a property | Constants, indexers and `ref` returns are not included. |
| Writing a field or a property | Read-only fields and `init` accessors are not included. The assignment must be a statement. |
| Passing a dynamic value to an ordinary method | The method must be the only overload. The value is cast to a class parameter, unboxed for a struct parameter, and passed unchanged for `object`. |
| Converting a dynamic value to `object`, a class or a struct | A class conversion is checked. A struct conversion unboxes. Nullable structs and `decimal` are not included. |
| `is` tests, `is null` and type patterns | These work on the object itself. |
| `?.` on a dynamic receiver | A result that is not used is allowed. |
| Using the result as a receiver, in a `var` declaration or in a lambda | The result of a dynamic call is itself dynamic. |

The arguments of a dynamic call may be dynamic or ordinary values. An ordinary
argument reaches its parameter by identity, by an implicit reference conversion,
by an implicit numeric widening, or by passing `null` to a reference parameter.
A dynamic argument is cast to the parameter type, as the table describes.

## How a call is bound

The lowering looks at each concrete, non-generic class declared in the program's
own source. The code the compiler ships with itself, such as the exception
classes, is not searched. For every class that has a member the access can
reach, the compiler adds one arm to a chain of type tests on the receiver:

1. The arms are tried from the most derived class to the least derived, so a
   subclass wins over its base class.
2. Inside the arm the receiver is cast to the class, and the call is an
   ordinary call. A virtual method stays virtual, so an override runs even when
   the compiler found the member on a base class.
3. When no arm matches, the chain throws `RuntimeBinderException`. A null receiver
   also throws it.

The chain is built from bound nodes that already exist, so the emitter and the
runtime have no new code. Every arm follows the normal ARC rules, and the
accounting of a program that uses `dynamic` ends at `live=0` like any other.

Members are found as C# finds them: up the base chain, and only when they are
accessible from the class that contains the dynamic access. A private member
therefore binds inside its own class, and nowhere else.

### Overloads

Within one class, the compiler keeps the methods whose parameters accept the
arguments. When more than one method is left, the only method whose parameters
all match the argument types exactly is chosen. If there is no such method, the
compiler reports `ARC2017`. The same rule applies when a dynamic argument is
passed to a method that has several overloads, because the compiler cannot pick
one without the type of the value.

### Results

The result of an arm has to convert to the type the program wants. A numeric
result widens, a reference result converts upward, and an explicit cast from
a dynamic result is checked. A result that cannot convert, such as an `int`
used as an `object`, is reported as `ARC2017`, because boxing a primitive is not
supported. A `void` member can be called as a statement, and it is not usable as
a value.

## Differences from .NET

These behaviours differ from the CLR runtime binder. They follow from binding at
compile time against the classes the program declares.

- A receiver whose class is not declared in the program raises
  `RuntimeBinderException`. That includes library types, generic classes and
  boxed structs.
- A failed conversion from a dynamic value to a class raises
  `InvalidCastException`, not `RuntimeBinderException`.
- The method is chosen from the compile-time types of the arguments. The
  runtime binder chooses it from the types of the values.
- Members that belong to `object`, such as `ToString()`, cannot be reached
  through a dynamic receiver.
- A method that returns `void` must be called as a statement. A `for` update
  clause counts as an expression, so it is rejected.

## What is rejected

Each of these has a must-fail sample under `samples/negative/`.

| Use | Diagnostic | Sample |
|---|---|---|
| Boxing a primitive into a dynamic value, such as `dynamic n = 5;` | `ARC3001` | `dynamic_box` |
| An operator on a dynamic value | `ARC3001` | `dynamic_binary` |
| A compound assignment on a dynamic member | `ARC3001` | `dynamic_compound` |
| `await` on a dynamic value | `ARC3001` | `dynamic_await` |
| Indexing a dynamic value | `ARC3001` | `dynamic_index` |
| Creating an object with a dynamic argument | `ARC3001` | `dynamic_construct` |
| Invoking a dynamic value as a delegate | `ARC3001` | `dynamic_invoke` |
| `foreach` over a dynamic value | `ARC3001` | `dynamic_foreach` |
| Using the value of a dynamic assignment | `ARC3001` | `dynamic_assign_value` |
| Named, `ref`, `out` or `in` arguments | `ARC3001` | `dynamic_named` |
| Explicit type arguments on a dynamic call | `ARC3001` | `dynamic_generic` |
| A `switch` with a constant case on a dynamic value | `ARC3001` | `dynamic_switch` |
| Converting a dynamic value to a primitive | `ARC3001` | `dynamic_convert` |
| Converting a dynamic value to `string` | `ARC3001` | `dynamic_convert_string` |
| Converting a dynamic value to an interface | `ARC3001` | `dynamic_interface` |
| A member that no program class declares, or that is not accessible | `ARC2017` | `dynamic_missing`, `dynamic_private` |
| A library method or an `object` member | `ARC2017` | `dynamic_library_call`, `dynamic_object_member` |
| A result that cannot convert to the target type | `ARC2017` | `dynamic_result` |
| Several overloads and a dynamic argument | `ARC2017` | `dynamic_overload` |

Constructs that use a dynamic value as a plain `object`, such as passing it to a
method that takes `object`, are not rejected. The value is just a reference.

## Implementation notes

- `dynamic` maps to `object` in the type system. Roslyn still reports
  dynamic operations with its own operation kinds, and
  `src/Frontend/RoslynDynamic.cs` lowers the supported ones.
- The reference assembly gains `System.Runtime.CompilerServices.DynamicAttribute`,
  which Roslyn needs when it binds a `dynamic` declaration (CS1980 otherwise).
  `RuntimeBinderException` lives in `corelib/Exceptions.cs` in the namespace
  `Microsoft.CSharp.RuntimeBinder`, as it does in .NET.
- Every unsupported operation reports a diagnostic. This matters because the
  emitter ignores a node it does not know, which would drop the statement.
- The `ARC2017` code is new. It marks a dynamic access that no class can
  satisfy, as opposed to a construct the compiler does not support.

## Verification

The [dynamic sample](../../samples/dynamic.cs) covers calls across unrelated
classes, virtual dispatch through a base member, fields and properties,
overloads and numeric widening, chained results, dynamic arguments, class and
struct conversions, type tests, accessibility, `RuntimeBinderException`, closures
and `?.`. It ends with the `[arc]` accounting at `live=0`. The harness also
compiles the must-fail samples above and checks their diagnostic codes.
