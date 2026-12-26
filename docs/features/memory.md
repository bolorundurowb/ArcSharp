# Array-backed Memory<T>

The `Memory<T>` surface provides array constructors, `Length`,
`IsEmpty`, `Slice`, `ToArray`, conversion to `ReadOnlyMemory<T>`, and
`CopyTo`/`TryCopyTo`. A slice shares its backing array.
`ToArray` copies the selected elements into a separate array.

`Memory<T>` is an ordinary readonly struct with a strong array field, an
offset and a length. The compiler's existing struct copy and drop helpers
retain and release the array. A copy or slice can therefore keep the array
alive after the method that created it returns.

The `memory_owner` sample uses a weak reference to check that copies and
slices keep the array alive and that clearing the last copy releases it.
It also checks the contents of a slice and that an invalid range throws
`ArgumentOutOfRangeException`.

`Memory<T>.Span` creates a [span over the same array and range](array-spans.md).
Writable memory requires an exact array element-type match. Constructing
`Memory<T>` from a covariant array throws `ArrayTypeMismatchException`.
