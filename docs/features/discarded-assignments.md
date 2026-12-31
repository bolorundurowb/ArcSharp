# Discarded assignments and stable reads

An ordinary reference local takes the owned right-hand side directly when
the entire statement discards the assignment. Evaluating the input first
keeps self-assignment safe. A consumed result still needs a separate owner.
Aliases, weak fields, shared slots and array targets keep their existing
paths, including unwind tracking while a target can throw.

The confinement proof visits declarations in nested blocks and loops.
A separate proof borrows a stable local or value parameter while loading
a scalar field used directly by a binary operator. The receiver stays
owned throughout the load. Address exposure, capture and managed reference
fields prevent this shortcut. The read still checks for null.

On Windows x64, five churn runs at `-O2` gave release medians of 116.9 ms
before and 117.7 ms after. Verification medians were 228.1 and 228.2 ms.
Unoptimised IR contained 66 direct retain calls, down from 68. With
`ARC_STATS=1`, retains fell from 9,200,856 to 9,200,851 and releases from
10,601,216 to 10,601,211. All 1,400,360 allocations balanced. The small
traffic reduction produced no measurable speed-up.

The full Windows suite passed 404 checks, including weak references, shared
replacement, finaliser order and deliberate cycle leaks. A separate checked
probe combined discarded and consumed self-assignment, a null field target
and nested array reads. It freed all six allocations and finalised the
assigned object at the last slot replacement.
