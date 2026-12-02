# Managed references

A ref local can alias a local, parameter, field, array element, ref-returning
member or ref conditional. Ref reassignment changes the address and replaces
the old owner pin. A readonly reference can be read or forwarded to a readonly
parameter.

A managed address into heap storage carries a strong owner pin. Calls borrow
the address and owner from the caller. A ref return transfers an owned pin to
the caller. A ref field of a ref struct stores the address and optional owner
in two slots. Its owner is retained on struct copy and released on drop.

Roslyn's ref-safety rules determine how long the address can be used. A ref
local's cleanup releases its pin on fall-through, return, loop exit or
exception. A ref field follows the lifetime of the ref struct that holds it.
Addresses into stack storage are valid only for the region that Roslyn
allows.

The `managed_references` and `ref_array_scope` samples check heap and stack
aliases, scope cleanup, ref field copies, ref returns, and ref reassignment.
The negative samples check escapes through a return or a ref field.

Ref-returning local functions and by-reference `foreach` remain unsupported.
