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
| `Array.Sort<T>` | In-place heapsort with the default comparer or an `IComparer<T>`. A null comparer uses the default. |
| `Array.Resize<T>` | Replaces the array with a new array of the requested length. |

`Array.Sort<T>` and the parameterless `List<T>.Sort` need a type that the
compiler can order: a built-in ordered type, or a type with `CompareTo(T)`.
`List<T>.Sort` is an extension method so that a list of a non-orderable type
still compiles.

The array and list helpers share an internal range sort. An ordered-range
check uses linear comparisons for already sorted input. Other ranges use
heapsort, bounded by O(n log n) comparisons in the worst case and constant
auxiliary element storage. Equal keys have no stability guarantee; LINQ
ordering retains its separate stable sort.

`List<T>.Sort` operates on its live prefix, leaving spare capacity untouched.
A sort invalidates existing enumerators when it starts, including an empty
list or a sort interrupted by a throwing comparer. The comparer exception
propagates and a partially sorted range remains a permutation of its input.
Swapping two slots retains ownership of each element before replacing either
slot. No live element is lost on comparer failure.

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

## Range-sort measurements

The Windows x64 Release compiler (.NET SDK 11.0.101, Clang 22.1.8) built
`bench/array_sort.cs` at `-O2 --verify`. Each median uses five measured warm
process launches after one warm-up, with ARC accounting enabled and checking,
leak reporting and operation statistics disabled. The supplied comparer
counts comparisons and the workload checks ordering and sum.

| Input | Size | Comparisons before | Comparisons after | Array time before → after | List time before → after |
|---|---:|---:|---:|---:|---:|
| Reverse | 256 | 32,640 | 3,107 | 13.60 → 11.21 ms | 13.11 → 11.04 ms |
| Reverse | 1,024 | 523,776 | 16,408 | 46.16 → 13.21 ms | 45.71 → 13.11 ms |
| Reverse | 4,096 | 8,386,560 | 82,305 | 553.76 → 19.81 ms | 553.77 → 20.12 ms |
| Sorted | 4,096 | 4,095 | 4,095 | 13.95 → 12.81 ms | 14.32 → 13.00 ms |
| Duplicates | 4,096 | 3,677,695 | 77,544 | 249.43 → 19.40 ms | 250.50 → 19.01 ms |

Array benchmark allocations stayed equal in each pair. The list benchmark
removed exactly one temporary array in every case. At 4,096 reverse elements,
list allocations fell from 8,218 to 8,217; the removed array formerly occupied
32,816 bytes including its header and eight-byte slots. Every run reported
`live=0` and a matching checksum.

`tools/verify.ps1` passed 401 checks on Windows x64, including
`range_sort` (46 allocations, all reclaimed) and `m19_collections`
(95 allocations, all reclaimed). The new sample covers empty, sorted,
reverse and duplicate inputs, reference ownership, spare capacity, enumerator
invalidation and throwing comparers.
