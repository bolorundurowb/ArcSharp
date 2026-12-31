# Numerics and primitive conversions

M19 step 1 adds invariant numeric helpers, seeded pseudo-random numbers,
primitive parsing and the basic `Convert` surface. Parsing and formatting use
invariant text. Culture-sensitive overloads are not declared.

## Supported APIs

| Type | Supported members |
|---|---|
| `Math` | `E`, `PI`, `Tau`, `Abs`, `Sign`, `Min`, `Max`, `Clamp`, `Pow`, `Sqrt`, `Cbrt`, `Exp`, `Log`, `Log10`, `Log2`, `Sin`, `Cos`, `Tan`, `Asin`, `Acos`, `Atan`, `Atan2`, `Sinh`, `Cosh`, `Tanh`, `Floor`, `Ceiling`, `Truncate`, `Round`, `IEEERemainder`, `CopySign`, `DivRem` |
| `MathF` | The same floating-point members for `float` |
| `MidpointRounding` | `ToEven`, `AwayFromZero`, `ToZero`, `ToNegativeInfinity`, `ToPositiveInfinity` |
| `Random` | `Random()`, `Random(int)`, `Next`, `NextInt64`, `NextDouble`, `NextSingle`, `NextBytes`, `Shared` |
| Integer parsing | `Parse` and `TryParse` on `sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long` and `ulong` |
| Other parsing | `bool`, `float`, `double` and `decimal` `Parse`/`TryParse`, plus `float.IsNaN` and `double.IsNaN` |
| `Convert` | `ToBoolean`, `ToByte`, `ToInt32`, `ToInt64`, `ToSingle`, `ToDouble`, `ToDecimal`, `ToString`, `ToBase64String`, `FromBase64String` |
| `decimal` | `Parse`, `TryParse`, `Round`, `Truncate`, `Floor`, `Ceiling` |

`Math.Abs` of the minimum integer value raises `OverflowException`. `Math.Sign`
of NaN raises `ArithmeticException`. `Min` and `Max` of floating-point values
return NaN when either argument is NaN. When the arguments compare equal,
`Min` prefers a negative zero and `Max` prefers a positive zero.
`IEEERemainder` uses the IEEE 754 remainder, which can differ from the
truncated remainder of `%`. `Clamp` raises `ArgumentException` when
`min` is greater than `max`.

Integer `Parse` skips surrounding whitespace, accepts an optional sign, and
raises `FormatException` or `OverflowException`. `TryParse` returns `false` for
both failures. Floating-point parsing accepts `NaN` and `Infinity`. Decimal
parsing accepts an optional sign, digits and a single decimal point.
Native parsing calls write scalar outputs to fixed scratch slots in the
method prologue, so repeated calls in a loop keep a bounded stack frame.
See [Scratch storage in loops](conditional-values.md#scratch-storage-in-loops).

`Convert.ToBase64String` uses the standard alphabet and padding.
`FromBase64String` accepts spaces, tabs and line breaks, and rejects malformed input with `FormatException`.

## Random sequences

`Random` uses a documented xoshiro256** generator seeded with SplitMix64.
A fixed seed produces a deterministic sequence inside ArcSharp. That sequence
can differ from the ordinary .NET runtime. `Random.Shared` is thread-safe and
uses operating-system entropy for its initial state. The unseeded constructor
also reads OS entropy.

`Random.Shared` is a static root, so a program that touches it reports that
instance as live at exit.

## Decimal arithmetic fast paths

`runtime/arc_decimal.inc` avoids redundant 256-bit alignment and binary long
division on common paths while keeping the 256-bit general path as fallback:

- Equal-scale addition, subtraction and comparison operate directly on 96-bit
  mantissas without widening to `DecBig` or calling `dec_pack` (falling back
  only on a 96-bit carry).
- `dec_align` and `big_pow10` multiply in chunks of up to `10^9` via
  `big_mul_u32` instead of building a 256-bit power of ten and calling 8×8
  `big_mul`.
- `dec_pack` stores values that already fit 96 bits and scale ≤ 28 directly,
  and uses `big_div_u32` for half-to-even rounding shifts of 1–9 digits before
  falling back to `big_divmod`.
- `big_mul` skips zero limbs, and `arc_dec_from_i64`/`arc_dec_from_u64` write
  the 64-bit magnitude directly into the decimal slots.

Windows x64 before-and-after measurements (Release / Verify):

- Equal-scale add/sub (400,000 ops): 71 ms → 6 ms (Release), 71 ms → 7 ms (Verify).
- Mixed-scale add (400,000 ops): 72 ms → 10 ms (Release), 73 ms → 10 ms (Verify).
- Multiplication with packing (50,000 ops): 16 ms → 3 ms (Release), 16 ms → 3 ms (Verify).
- Equal-scale comparison (500,000 ops): 78 ms → 4 ms (Release), 78 ms → 5 ms (Verify).

## Verification

`samples/m19_numerics.cs` checks integer and floating-point math, rounding
ties, parsing failures, decimal rounding, Base64 round trips and seeded
`Random` sequences. It prints `m19 numerics PASS`. Because the sample reads
`Random.Shared`, the static instance remains live. `samples/decimal_fastpaths.cs`
verifies equal-scale and mixed-scale arithmetic, trailing zeros, signed zeros,
96-bit carry fallback, half-to-even rounding ties on both fast and fallback
paths, 64-bit conversions and overflow exceptions (`live=0`).
