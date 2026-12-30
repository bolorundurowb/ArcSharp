# Strings and formatting

Strings hold UTF-16 code units. `Length` counts units and indexing returns a
`char`. A supplementary character occupies two units, and a string can hold
an isolated surrogate or an embedded NUL. Console output converts surrogate
pairs to UTF-8.

| API | Supported forms |
|---|---|
| String search and comparison | `Equals`, `Contains`, `IndexOf`, `StartsWith` and `EndsWith`. Matching is ordinal. `Contains` and `IndexOf` accept a string or a character. |
| String operations | `Substring(start)`, `Substring(start, length)`, `Trim()`, character and string `Replace`, `Concat` with two to four string arguments, `IsNullOrEmpty` and `IsNullOrWhiteSpace`. Splitting, joining, invariant case, padding and the other M19 text members are listed in [Strings, characters, Guid and regular expressions](text-utilities.md). |
| Primitive text conversion | Parameterless `ToString()` for strings, characters, booleans, integers, floating-point values and decimals. |
| Numeric formats | Integer `D`, `X` and unqualified `G`. Floating-point `F`, `E` and `G`. The specifiers support either case and accept precision up to 99 where applicable. Formats use invariant text. |
| Interpolation and composite formatting | Ordinary interpolated strings and `string.Format` support escaped braces, field alignment and the formats above. Composite arguments can be strings, integers, floating-point values, characters, booleans or null. Pass arguments individually or in an inline array initializer. |
| `StringBuilder` | Construct empty or from a string. Append strings or primitive values, append the target platform's newline with `AppendLine`, inspect `Length`, call `Clear`, or take an immutable snapshot with `ToString()`. |

The runtime keeps the ordinary ARC header and stores the code-unit count at
byte 24, followed by the units at byte 32. UTF-16 literals are emitted as
16-bit values so an isolated surrogate survives compilation. The emitter
tracks string arguments as owned temporaries before runtime calls that can
raise an exception.

`StringBuilder` keeps a logical UTF-16 length, a geometrically growing `char[]`
buffer and a cached immutable string snapshot. The string constructor can keep
its initial immutable value until the first non-empty append. Character
appends write directly into the buffer; string appends copy their code units
into the available capacity. Capacity starts at 16 units and doubles when
needed, or grows directly to the required length for a large append. Copying
existing contents is therefore amortised over the appends.

`ToString()` materialises a packed UTF-16 string once after a mutation and
returns the cached value on subsequent reads. Each published snapshot owns
its own immutable string storage, including embedded NULs and isolated
surrogates. Null and empty appends leave the contents unchanged. `Clear()`
resets the length and retains the buffer for reuse. The builder has the
ordinary ARC header and its buffer and snapshot are ordinary strong fields.

The internal text bridges check the length and array bounds before copying.
Managed `char[]` elements occupy eight-byte slots, while an immutable string
stores two bytes per code unit. The bridge copies unit values across those
representations and allocates exactly one string when materialising a snapshot.

The verification sample checks surrogate indexing and concatenation,
substring bounds, ordinal search and replacement, primitive and composite
formatting, builder snapshots, and exception cleanup. The harness also checks
that prebuilt composite argument arrays report `ARC3001`.

## StringBuilder growth measurements

The Windows x64 Release compiler (.NET SDK 11.0.101, Clang 22.1.8) built
`bench/string_builder.cs` at `-O2` in release and `--verify` modes. The
workload appends a repeated alphabet one character at a time, materialises
one snapshot and verifies the length and checksum. Each median uses five
measured process launches after one warm-up. ARC checking, leak reporting
and operation statistics were off; verify accounting remained enabled.
Peak private commit uses the Windows process memory counter used by the
GC comparison harness.

| Characters | Release time before → after | Release peak commit before → after | Verify time before → after | Verify peak commit before → after |
|---:|---:|---:|---:|---:|
| 1,000 | 27.63 → 25.32 ms | 0.98 → 0.98 MiB | 24.16 → 24.80 ms | 1.01 → 1.01 MiB |
| 10,000 | 28.25 → 26.43 ms | 1.02 → 1.13 MiB | 28.06 → 26.86 ms | 1.06 → 1.21 MiB |
| 50,000 | 86.87 → 26.37 ms | 1.27 → 1.89 MiB | 93.27 → 34.20 ms | 1.31 → 1.91 MiB |
| 100,000 | 379.72 → 28.62 ms | 1.64 → 2.93 MiB | 302.24 → 44.47 ms | 1.57 → 2.94 MiB |

| Characters | Verification allocations before | Verification allocations after |
|---:|---:|---:|
| 1,000 | 2,011 | 19 |
| 10,000 | 20,011 | 23 |
| 50,000 | 100,011 | 25 |
| 100,000 | 200,011 | 26 |

Every variant produced matching checksums and verification reported `live=0`.
The full Windows x64 verification harness passed all 385 checks, including
the growth regression and text reading, encoding, regular expression and
formatting consumers.
At 100,000 characters, the builder has capacity for 131,072 eight-byte slots,
requiring 1 MiB plus the array header. Growth also briefly holds the previous
buffer, and the immutable snapshot requires 200,000 bytes plus its header.
The previous implementation freed each intermediate packed string. Its peak
commit was lower at larger inputs despite its quadratic copying cost.

Build and run the standalone workload with:

```powershell
. tools/env.ps1
dotnet build -c Release
dotnet bin/Release/net11.0/arcsharp.dll bench/string_builder.cs -O2 -o "$env:TEMP/string_builder"
& "$env:TEMP/string_builder.exe" 100000
```

Add `--verify` to the compile command for ARC accounting.
