# Arrays, memory and collection contracts

M19 step 3 adds array utilities, span and memory copying, and the common
collection interfaces.

## Arrays

| Member | Behaviour |
|---|---|
| `Array.Empty<T>()` | Returns a new empty array. The result is not cached. |
| `Array.Copy<T>` | Copies a range. Overlapping copies on the same array keep the original values. |
| `Array.Clear<T>` | Writes the default value into a range and releases replaced references. |
| `Array.Reverse<T>` | Reverses an array or a range. |
| `Array.IndexOf<T>` | Returns the first equal element, or `-1`. |
| `Array.Sort<T>` | Insertion sort with the default comparer or an `IComparer<T>`. A null comparer uses the default. |
| `Array.Resize<T>` | Replaces the array with a new array of the requested length. |

`Array.Sort<T>` and the parameterless `List<T>.Sort` need a type that the
compiler can order: a built-in ordered type, or a type with `CompareTo(T)`.
`List<T>.Sort` is an extension method so that a list of a non-orderable type
still compiles.

## Spans and memory

`Span<T>` and `ReadOnlySpan<T>` add `CopyTo` and `TryCopyTo`. `SequenceEqual`
and `IndexOf` are extension methods, so a `Span<object>` used for covariance
does not require object equality. `Memory<T>` converts to `ReadOnlyMemory<T>` and can copy to another
`Memory<T>`. `ReadOnlyMemory<T>` exposes `Length`, `Span`, `Slice`, `ToArray`
and the same copy methods. A copy that does not fit throws
`ArgumentException`, and `TryCopyTo` returns `false`.

## Collection contracts

The library declares `ICollection<T>`, `IList<T>`, `IReadOnlyCollection<T>`,
`IReadOnlyList<T>`, `IDictionary<TKey,TValue>`, `IReadOnlyDictionary<TKey,TValue>`,
`IEqualityComparer<T>`, `EqualityComparer<T>` and `Comparer<T>`.

`List<T>` implements `IList<T>`. `Dictionary<TKey,TValue>` implements
`IDictionary<TKey,TValue>`. `Keys` and `Values` are read-only views.
`HashSet<T>` implements `ICollection<T>`.

Also added: `List<T>.Capacity`, `AddRange` (including adding a list to itself), `RemoveAll` and `Sort`;
`Dictionary<TKey,TValue>.TryAdd`; `HashSet<T>` set operations;
`Queue<T>.TryDequeue` and `TryPeek`; `Stack<T>.TryPop` and `TryPeek`.

LINQ adds comparer overloads of `Contains`, `Distinct` and `SequenceEqual`.
`Cast<T>` and `OfType<T>` enumerate a non-generic sequence. They work for
class elements. Boxing a primitive is still unsupported, and a cast to
`string` is not supported because strings have no class type descriptor.

## Verification

`samples/m19_collections.cs` checks array sorting, overlapping copies,
self-assignment, a custom comparer, a struct that holds a reference, resizing,
span and memory copies, list and dictionary contracts, set operations, queue
and stack try-methods, comparer defaults, and `Cast`/`OfType` over a list of
class instances. It prints `m19 collections PASS`. `samples/negative/linq_cast.cs`
checks that `Cast<long>` reports `ARC3001`.
