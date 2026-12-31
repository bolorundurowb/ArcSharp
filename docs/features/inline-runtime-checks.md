# Inline runtime checks

Generated code tests for null references, array bounds, division errors and
checked overflow directly. It calls the C runtime only when a check fails.
Array and string lengths are also read directly from the object.

## Why

Each check used to make two runtime calls even when it succeeded: one for the
check and one to read the pending exception. A loop over an array repeated
those calls for every element.

## How a check works

The success path is a comparison and a branch. The failure path calls the
existing runtime helper, which repeats the test and raises the exception. It
then releases the pins and temporaries that the statement owns and branches to
the nearest handler. Exception types, messages and cleanup order are unchanged.

- **Bounds:** the null test comes first because the length is stored in the
  array. One unsigned comparison then rejects both negative and large indices.
  `--no-bounds` omits the check as before.
- **Division:** the test covers a zero divisor and, for signed operands, the
  minimum value divided by -1. Constant divisors other than 0 and -1 still need
  no check.
- **Length:** arrays and strings store their length at offset 24. The load
  follows the null check. `arc_array_new` returns null for a negative length,
  so the pending-exception test after that call remains.
- **Calls that can fail inside the runtime or in C# code** still test the
  pending exception afterwards. Casts and array store checks also still call
  the runtime.

## Attributes

The four failure helpers are marked `cold`, so LLVM moves those calls away from
the hot path. The attribute makes no claim about side effects. Raising an
exception allocates and can release an earlier one, so attributes such as
`willreturn` or `memory(none)` would be wrong. No attribute was added to
`arc_get_exception` or to the retain and release functions.

## Measurements

Windows x64, Clang 22.1.8, release builds without `--verify`. Each
`bench/runtime_checks.cs` mode performs 50 million checks. The table shows
medians of seven runs, or 15 for churn, alternating the two builds and
including process startup.

| Workload | `-O0` before | `-O0` after | `-O2` before | `-O2` after |
|---|---:|---:|---:|---:|
| Array elements | 382.5 ms | 179.9 ms | 110.8 ms | 57.9 ms |
| Field reads | 185.6 ms | 164.3 ms | 73.7 ms | 52.7 ms |
| Divisions | 83.0 ms | 77.5 ms | 73.5 ms | 71.1 ms |
| Checked additions | 103.4 ms | 49.3 ms | 71.0 ms | 27.7 ms |
| `bench/churn.cs` | 173.3 ms | 164.9 ms | 117.9 ms | 115.0 ms |

The hardware division dominates its workload. Churn spends most of its time
allocating and releasing objects, so its change is small. In the unoptimised IR
for the churn `Sum` method, six `arc_get_exception` calls and two
`arc_array_length` calls were removed. The remaining null and bounds helper
calls are all on failure paths. The `-O2` churn object shrank from 28,397 to
28,224 bytes.

To repeat a measurement:

```powershell
dotnet bin/Release/net11.0/arcsharp.dll bench/runtime_checks.cs -O2 -o "$env:TEMP/runtime_checks"
& "$env:TEMP/runtime_checks.exe" array 50000
```

The other modes are `field`, `divide` and `checked`.

## Verification

`samples/runtime_checks.cs` covers boundary values for each check, caught
failures while a statement owns new objects, and evaluation order. The previous
compiler and .NET print the same result, and the previous compiler reports the
same ARC counts. `samples/negative/runtime_check_unhandled.cs` covers an
uncaught failure. The harness also inspects the unoptimised IR and fails if a
success path calls one of the four helpers.

The Windows x64 suite passed 408 checks.
