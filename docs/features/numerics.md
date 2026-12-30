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

## Verification

`samples/m19_numerics.cs` checks integer and floating-point math, rounding
ties, parsing failures, decimal rounding, Base64 round trips and seeded
`Random` sequences. It prints `m19 numerics PASS`. Because the sample reads
`Random.Shared`, the static instance remains live.
