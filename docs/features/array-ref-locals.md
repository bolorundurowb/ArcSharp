# Array element ref locals

A block-scoped `ref int` or `ref readonly int` local can alias an element of an
`int[]`. The array and index are evaluated once, and the bounds check runs
when the local is declared. The alias continues to address that element
after the original array variable is reassigned or cleared.

ArcSharp takes the same pin used for a by-reference argument and transfers
it to a hidden strong local after the bounds check succeeds. The lexical
cleanup releases that owner on fall-through, return, loop exit or exception.
Roslyn enforces C# ref safety. Ref reassignment and ref returns still report
`ARC3001`.

The `ref_array_scope` sample checks that the array is reachable through a
weak reference while the alias is live and disappears when the scope ends.
It also checks writes through the alias, passing it to a `ref` parameter,
return, exception cleanup and a failed bounds check.
