# LINQ and anonymous types

ArcSharp supports LINQ to objects, in both method syntax and query syntax, and
anonymous types. This was the last step of milestone M8.

```csharp
using System;
using System.Collections.Generic;
using System.Linq;

class Program
{
    static void Main()
    {
        List<int> numbers = new List<int>();
        for (int i = 1; i <= 6; i++)
        {
            numbers.Add(i);
        }

        var evens = from n in numbers where n % 2 == 0 select new { n, Square = n * n };
        foreach (var item in evens)
        {
            Console.WriteLine(item);
        }

        Console.WriteLine(numbers.Where(n => n > 3).Sum());
    }
}
```

Compiled and run with the current compiler, this prints:

```text
{ n = 2, Square = 4 }
{ n = 4, Square = 16 }
{ n = 6, Square = 36 }
15
```

The accounting line is `[arc] alloc=57 dead=57 freed=57 live=0`.

## What is supported

The operators are ordinary C# source in `corelib/Linq/`. The compiler embeds
them and compiles them with every program, in the same way as the collections
(see [Core library sources](core-library.md)). They are extension methods over
`IEnumerable<T>`, and each one is an iterator, so the work waits until the
result is enumerated, as it does in .NET. Arguments are checked when the
operator is called, not when the result is enumerated.

| Group | Operators |
|---|---|
| Sources | `Range`, `Repeat`, `Empty`, `AsEnumerable` |
| Filtering | `Where` (with or without the index), `Take`, `TakeWhile`, `TakeLast`, `Skip`, `SkipWhile`, `SkipLast`, `Distinct` |
| Projection | `Select` (with or without the index), `SelectMany` (all four overloads), `Zip` |
| Combining | `Concat`, `Append`, `Prepend`, `Union`, `Intersect`, `Except`, `Reverse`, `DefaultIfEmpty` |
| Ordering | `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending`, each with an optional `IComparer<TKey>` |
| Grouping and joins | `GroupBy` (four overloads), `ToLookup`, `Join`, `GroupJoin` |
| Quantifiers and equality | `Any`, `All`, `Contains`, `SequenceEqual` |
| Counting and element access | `Count`, `LongCount`, `First`, `FirstOrDefault`, `Last`, `LastOrDefault`, `Single`, `SingleOrDefault`, `ElementAt`, `ElementAtOrDefault` |
| Aggregates | `Aggregate` (three overloads), `Min`, `Max`, `MinBy`, `MaxBy`, `Sum`, `Average` |
| Conversions | `ToList`, `ToArray`, `ToHashSet`, `ToDictionary`, `Cast`, `OfType` |

An array converts to `IEnumerable<T>`, so `new int[3].Where(...)` works. Query
syntax works with `from`, `where`, `select`, `let`, `join` (with and without
`into`), `orderby`, `group ... by`, `into` continuations, and several `from`
clauses.

Exceptions use the same text as .NET. An empty sequence raises
`InvalidOperationException` ("Sequence contains no elements"), a null argument
raises `ArgumentNullException`, and a bad range raises
`ArgumentOutOfRangeException`.

## How the decisions were made

### Query syntax is lowered from Roslyn's own translation

Roslyn already rewrites a query into a chain of method calls with lambdas, and
exposes the result as an `ITranslatedQueryOperation`. The lowering takes the
`Operation` of that node and lowers it like any other call chain. There is no
second implementation of query semantics, so a query and its method-syntax
form behave in the same way.

Two details needed work. The lambdas Roslyn builds for a clause belong to
the clause expression, not to a lambda expression, so `LowerLambda` accepts any
anonymous function except an anonymous method, and capture analysis looks inside
query expressions for them. This is in `src/Frontend/RoslynLambdas.cs`.

### Anonymous types are generated classes

`let`, `join` and several `from` clauses use anonymous types to carry values
from one clause to the next, so queries need them. Each shape becomes a sealed
class named `$anonymous$N`, with one field for each member and a constructor. Roslyn
gives these types an empty name and lists no `Equals`, `GetHashCode` or
`ToString`, so `src/Frontend/RoslynAnonymous.cs` writes those three methods as
bound trees, in the same way as record classes. The printed form matches .NET,
for example `{ n = 2, Square = 4 }`.

Two `new { ... }` expressions with the same member names and types produce the
same class, so values from different expressions compare equal and work as
`Distinct` or `GroupBy` keys. An anonymous type that mentions a type parameter
is rejected with `ARC3001`, because the generated class would need to be
generic.

### Element equality and ordering

Operators that compare elements (`Distinct`, `Contains`, `GroupBy`, `Join`,
`Union`, `Intersect`, `Except`, `ToHashSet`, `ToDictionary`, `SequenceEqual`)
use the same rules as the collections: see
[Collections](collections.md). Ordering goes through `ElementComparison.Compare`,
which the compiler replaces for each closed key type. A key type must be a
primitive, a string, or a type that declares `CompareTo` for itself. Anything
else is rejected at compile time with a message such as
`declare CompareTo(Plain)`, because there is no run-time reflection to fall back
on. Pass an `IComparer<TKey>` to order by another rule.

Interface-typed elements, such as the `IGrouping<TKey, T>` values that
`GroupBy` returns, are compared by reference identity, and hashed by identity.
An interface value uses the same object pointer as the object behind it, so
this needs no extra support.

`OrderBy` buffers the source, computes each key once for each element, and
sorts an index map with a merge sort. The sort is stable, so elements with equal
keys keep their original order, as LINQ requires. The keys are dropped as soon
as the sort finishes, so they are released at the same point every time.

`OrderedEnumerable<T>` keeps its ordering levels in an array and not in a chain
of parent objects. A chain would put a field of its own type in the class, and
`ARC3100` would then report a possible cycle.

### Lifetime

Every iterator is an ordinary ARC object. A `foreach` over a LINQ result
disposes the enumerator chain when the loop ends, including when it ends with
`break`, `return` or an exception, and that releases the source. So a source
that holds a resource, or has a finaliser, is finalised at the point the last
strong reference goes away. `linq_lifetime` checks this.

## Limits

These are deliberate, and they are listed in the
[language reference](../language-reference.md).

- `Cast` and `OfType` enumerate class elements. Comparer overloads of
  `Contains`, `Distinct` and `SequenceEqual` are listed in
  [Arrays, memory and collection contracts](collection-contracts.md).
- `ThenBy` is available only on `IOrderedEnumerable<T>`, as in .NET.
- `float`, `double` and `decimal` elements are rejected as collection elements,
  and as keys for `Distinct`, `Contains`, `GroupBy`, `Join` and sorting by
  equality. A `Select` to `double` that ends in `Sum`, `Average`, `Min` or `Max`
  does work, because nothing stores the doubles. Use an array if you need to
  hold them.
- `Min` and `Max` over an empty sequence always raise
  `InvalidOperationException`. .NET returns null for a nullable element type.
- There are no `Sum` or `Average` overloads for nullable numbers.
- `string` does not implement `IEnumerable<char>`, so `"abc".Select(...)` does
  not compile.
- A null join key matches another null key. .NET skips null keys.
- Only `T[]` converts to `IEnumerable<T>`. Other array conversions, such as a
  covariant array, are not provided.
- `Equals` and `GetHashCode` cannot be called directly on an object, so you
  cannot call them on an anonymous type. They still work through the collections
  and the LINQ operators.
- `new[] { ... }` array initialisers remain unsupported, so build an array with
  `new T[n]` or collect into a `List<T>` and call `ToArray`.
- The strong-cycle analyser does not look at lambdas written as query clauses.
  A cycle that is created only inside a query clause is not reported with
  `ARC3100`.
- LINQ over `IQueryable`, PLINQ and `async` streams are outside the
  compatibility target.

## How it is verified

Each sample prints a distinct `PASS` line and ends with `live=0`.

| Sample | What it checks |
|---|---|
| `linq_basic` | Filters, projections, set operators, quantifiers, element access, aggregates and conversions |
| `linq_ordering` | `OrderBy` and `ThenBy` over primitives, strings, `IComparable` classes and `IComparer` keys, and that the sort is stable |
| `linq_grouping_joins` | `GroupBy`, `ToLookup`, `Join`, `GroupJoin` and `ToDictionary` |
| `linq_query` | Query syntax, transparent identifiers, captured variables and anonymous types |
| `linq_lifetime` | Early exit disposes the source, finalisers run at the last release, and execution is deferred |
| `linq_errors` | Empty and null sequences, bad ranges and overflow raise the .NET exceptions |

Five negative samples check the rejections: `linq_cast` (`ARC3001`, because
`Cast<long>` is not a class element type), `linq_thenby_unordered` (`CS1061`),
`linq_order_key` (a key type without `CompareTo`), `linq_float_distinct` (a
`double` element) and `anonymous_generic` (`ARC3001`). The analyser tests in
`analyzers/ArcSharp.Analyzers.Tests` also check that query expressions and
anonymous types are no longer reported as unsupported.
