# Array-backed spans

ArcSharp supports array constructors, `Length`, `IsEmpty`, `Slice` and
`ToArray` on `Span<T>` and `ReadOnlySpan<T>`. A mutable span also supports
`Fill` and `Clear`. `Memory<T>.Span` views the same array and range without
copying elements.

The span types are ref structs. Roslyn checks that their uses obey C# ref
safety. Each view holds a strong reference to its array through an inline
struct field. The normal struct copy and drop helpers balance this reference.
For declarations directly in a block, the frontend wraps the remainder of
the block in the existing protected cleanup so each ref-like local releases
its owner when control leaves that scope.

The `array_span_scope` sample checks mutation through a slice, observation
through a read-only span, and releasing the backing array at the end of the
block. The `span_scoped_return` sample checks that Roslyn rejects an escape
with `CS8352`.

The supported array element type matches `T`. Span indexers, ref fields,
`stackalloc` and exact validation of covariant arrays remain pending.
