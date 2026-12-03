# Scoped pointers and `fixed`

ArcSharp accepts pointer operations whose target and lifetime can be proved
within one synchronous function. Roslyn binds the unsafe source under C# 12.

## Supported operations

- An ordinary block local can hold the address of a definitely assigned
  numeric local or by-value parameter. Read or write the target with `*p`.
- A `fixed` declaration can take the address of a numeric field or one array
  element. Read or write that address with `*p`.
- For a `fixed` declaration initialised from a one-dimensional numeric array,
  use `*p`, `p[i]`, `*(p + i)` or `*(p - i)`. The offset has type `int`.
  The compiler captures the array once when entering the fixed scope.
  Reassigning the original array variable leaves the pointer's target intact.

Supported element types are `sbyte`, `byte`, `short`, `ushort`, `int`,
`uint`, `long`, `ulong`, `float` and `double`. Dereferences can be used in
ordinary assignments, compound assignments and increments supported for the
element type.

## Lifetime and bounds

The compiler lowers a single address to the existing managed-alias storage.
For a heap address, the alias keeps a strong reference to the owner. An
array pointer instead uses a hidden strong array local and lowers its offset to
an element index, respecting ArcSharp's array slot layout. Fixed bodies use
the same protected cleanup as `try/finally`, so the pin is released on scope
exit, including returns, loop exits and exception unwinding. The finaliser runs
when the last strong reference is released.

Array pointer accesses always check bounds, including with `--no-bounds`.
Dereferencing a null array raises `NullReferenceException`. Dereferencing an
empty array or using an out-of-range offset raises `IndexOutOfRangeException`.
These checks keep offsets within numeric elements and away from ARC headers
and reference slots.

Pointer values are limited to the access forms above. Pointer copies and
reassignment, casts and comparisons, pointer parameters and returns, pointer
fields and arrays, capture, and borrowing a dereference as a managed reference
are rejected. String and custom pinnable initialisers, fixed-size buffers,
function pointers, pointer-form `stackalloc`, and unsafe pointer code in async
and iterator bodies are outside this surface.

## Verification

[`unsafe_pointers`](../../samples/unsafe_pointers.cs) checks that clearing a
fixed field's original owner defers finalisation until exception unwinding
releases the pin. It also exercises stack writes, array pointer arithmetic,
bounds failures and a fixed element address.
[`unsafe_pointer_bounds`](../../samples/unsafe_pointer_bounds.cs) checks that a
fixed address of an inline field still checks the enclosing array index with
`--no-bounds`. The `pointer_*` negative samples
exercise the compiler's unsupported-use diagnostics.
