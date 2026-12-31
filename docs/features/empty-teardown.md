# Empty teardown and interface tables

The emitter checks the complete instance layout, including inherited fields.
A strong or weak reference, a managed reference owner or a nested struct
that needs cleanup requires a helper. Other descriptors use a null teardown
pointer. Struct copies still copy values. Array destruction checks the
element callback once before walking inline elements.

The runtime tests for a finaliser chain before loading suppression flags.
The nearest inherited chain still runs even with a null teardown pointer.
A class with neither a concrete interface implementation nor a membership
selector uses a null table of length zero. Membership-only entries retain
their type identity and the original selector numbering.

On Windows x64, churn IR contained 15 teardown definitions, down from 17.
At `-O2` the release executable stayed at 830,464 bytes and the verification
executable shrank from 842,240 to 841,728 bytes. Five process runs gave
release medians of 116.9 ms before and 118.5 ms after. Verification medians
were 228.1 and 225.2 ms. Both builds with accounting freed all 1,400,360
allocations. The timings show no consistent speed-up.

The full Windows suite passed 404 checks, including derived finalisers,
weak references, struct storage and arrays, interface tests, dispatch
and shared destruction.
