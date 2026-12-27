# Spans and stack allocation

`Span<T>` and `ReadOnlySpan<T>` support array constructors, ref indexers,
`Length`, `IsEmpty`, `Slice`, `ToArray`, `CopyTo`, `TryCopyTo`, `SequenceEqual`
and `IndexOf`. A mutable span supports `Fill` and `Clear` and converts to a
readonly span without copying elements. `Memory<T>.Span` views the same array
and range.

`stackalloc` supports explicit and inferred element types for span
expressions with unmanaged elements. ArcSharp allocates a native stack
buffer and initialises the elements to zero before applying any initializer.
The stack descriptor uses the same indexing layout as an array and does
not participate in heap reference counting. Roslyn rejects uses that
would let an address outlive the stack buffer.

Array-backed spans keep a strong reference to their array. The struct copy
and drop helpers balance the owner, including when a declaration is cleaned
up at block exit. An indexer returns the element address and propagates its
owner to the caller.

Writable span and memory constructors require the exact array element type.
`ReadOnlySpan<T>` can read an array whose element type is covariant with
`T`. Slicing a readonly view preserves its ability to read that array.

The samples `array_span_scope`, `managed_references`, and `span_covariance`
check scope cleanup, indexing, stack allocation and covariance. The negative
samples check that stack-backed spans and scoped span parameters cannot escape.
