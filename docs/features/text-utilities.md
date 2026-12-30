# Strings, characters, Guid and regular expressions

M19 step 2 adds the common text operations that applications use after the
earlier string search and formatting surface. Matching stays ordinal and
indexes UTF-16 code units. Culture-sensitive comparison is not declared.

## Strings and characters

| API | Supported forms |
|---|---|
| `string.Split` | A character, a character array, a string, or a string array. Optional `StringSplitOptions`. |
| `string.Join` | `Join(separator, params string[])` and `Join(separator, string[], start, count)`. A null separator is treated as empty. |
| Trimming | `Trim()`, `Trim(params char[])`, `TrimStart`, `TrimEnd`, including the character-array overloads. |
| Case | `ToUpperInvariant` and `ToLowerInvariant` on strings. |
| Editing | `PadLeft`, `PadRight`, `Insert`, `Remove(start)` and `Remove(start, count)`. |
| Search and copy | `LastIndexOf(char)`, `LastIndexOf(string)`, `ToCharArray()` and `ToCharArray(start, length)`. |
| `char` | `IsLetter`, `IsDigit`, `IsNumber`, `IsWhiteSpace`, `IsUpper`, `IsLower`, `IsPunctuation`, `IsControl`, `IsLetterOrDigit`, `IsSeparator`, `IsSymbol`, `ToUpperInvariant` and `ToLowerInvariant`. |
| `StringSplitOptions` | `None`, `RemoveEmptyEntries` and `TrimEntries`. The values can be combined with `|`. |

A null string receiver raises `NullReferenceException`. `Split` with a null or
empty separator array splits on Unicode whitespace. `TrimEntries` trims each
part before `RemoveEmptyEntries` drops empty parts.

Invariant case conversion and classification use simple BMP mappings generated
from the current .NET runtime. Each UTF-16 code unit is mapped on its own.
A mapping that .NET expands to more than one code unit, such as the invariant
lower case of `İ`, is not reproduced. Surrogate pairs are not folded into a
single character. The tables are static roots, so a program that classifies or
changes case reports those arrays as live at exit.

## Guid

`Guid` is a value type with `Empty`, a `byte[16]` constructor, the
integer-and-byte constructor, `Parse`, `TryParse`, `ToByteArray`, `ToString`,
`ToString("D"|"N"|"B"|"P")`, equality and `NewGuid`.

`Parse` accepts the `D`, `N`, `B` and `P` forms. `TryParse` returns `false` for
null or malformed text. `NewGuid` builds a version-4 identifier from operating
system entropy. The byte order of `ToByteArray` matches .NET.

## Regular expressions

`System.Text.RegularExpressions` provides `Regex`, `Match`, `Group`,
`GroupCollection`, `Capture`, `RegexOptions` and `RegexMatchTimeoutException`.

| Member | Behaviour |
|---|---|
| Construction | `Regex(pattern)`, `Regex(pattern, options)` and `Regex(pattern, options, timeout)`. |
| Matching | Instance and static `IsMatch`, `Match`, `Matches`, `Replace` and `Split`. |
| Results | `Match.Success`, `Index`, `Length`, `Value`, `Groups` and `Match.Empty`. Groups can be read by number or by name. |
| Options | `None`, `IgnoreCase`, `Multiline` and `Singleline`. |
| Timeout | `InfiniteMatchTimeout` disables the clock. A finite timeout, or the engine step limit, raises `RegexMatchTimeoutException`. |

Supported pattern syntax is literals, `.`, `^`, `$`, greedy `*`, `+`, `?` and
`{n,m}`, `|`, capturing groups, `(?:...)`, named groups `(?<name>...)`,
character classes, and the escapes `\d`, `\D`, `\w`, `\W`, `\s`, `\S`, `\t`,
`\n` and `\r`. `\w` matches an underscore or a letter or digit. Replacement
text expands `$$`, `$&` and `$1` through `$9`.

Lazy quantifiers, lookaround, backreferences and other `(?` constructs raise
`ArgumentException`. The engine is a backtracking matcher with a step limit of
2,000. It is not a PCRE or .NET regular-expression implementation. Zero-length
quantifier iterations stop once the minimum count is met so a pattern cannot loop forever.

## Performance fast paths

- `CharOps` classifies and case-maps ASCII code points (`0..127`) with direct range checks and falls back to `UnicodeData` only for non-ASCII characters. ASCII-only workloads avoid both binary search and static initialisation of the three Unicode tables.
- `arc_str_write` in `runtime/arc_strings.inc` batches UTF-8 output into a 1,024-byte stack buffer (with a direct ASCII path and surrogate-pair fallback) instead of calling `fwrite` per Unicode scalar.
- `arc_str_from_int` and `arc_str_from_uint` format base-10 digits directly into a UTF-16 stack buffer, and `arc_str_from_bool`/`float`/`double` widen pure-ASCII buffers without two-pass UTF-8 decoding.
- `Utf8JsonWriter.WriteNumberValue(int)` and `WriteNumberValue(long)` write ASCII digits directly to the output buffer without allocating a temporary `string`.
- `Regex.Engine` skips allocating and starting a `Stopwatch` when `MatchTimeout == Regex.InfiniteMatchTimeout`.

Windows x64 before-and-after measurements (Release / Verify):

- ASCII `char` predicates and case mapping (5,000 × 128 code points): 731 ms → 19 ms (Release), 1,416 ms → 25 ms (Verify), and `UnicodeData` static table allocations drop from `live=3` to `live=0` for ASCII-only programmes.
- Integer `ToString` (50,000 values): 3 ms → 2 ms (Release), 4 ms → 3 ms (Verify).
- `Utf8JsonWriter.WriteNumberValue` (20,000 ints): 15 ms → 13 ms (Release), 35 ms → 29 ms (Verify), removing 20,000 temporary string allocations.
- Unlimited-timeout `Regex.IsMatch` (5,000 matches): 43 ms → 41 ms (Release), 83 ms → 79 ms (Verify), removing 5,000 `Stopwatch` allocations.
- Batched UTF-8 `Console.WriteLine` (2,000 lines of mixed ASCII, Latin-1 and emoji): 5 ms → 2 ms (Release).

## Verification

`samples/m19_strings.cs` checks splitting, joining, trimming, invariant case,
character classification, padding, insertion, removal, `LastIndexOf`,
`ToCharArray`, Guid parsing and formatting, named regular-expression groups,
replacement, splitting, rejection of a backreference, and a match timeout. It
prints `m19 strings PASS`. `samples/unicode_text_fastpaths.cs` verifies all 128
ASCII code points, non-ASCII fallbacks, integer formatting bounds, JSON number
round trips, batched UTF-8 output boundaries and unlimited-timeout regex matches.
The surviving objects are the Unicode classification and case tables when non-ASCII
code points are queried. The timeout check uses the engine step limit so the
accounting does not depend on the clock.
