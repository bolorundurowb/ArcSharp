# Time and JSON

ArcSharp supports monotonic elapsed time, UTC wall-clock timestamps, and
streaming UTF-8 JSON reading and writing as part of M16 step 3.

## Supported APIs

### Elapsed time and timestamps (`System`, `System.Diagnostics`)

- `System.TimeSpan`: `TicksPerMillisecond` through `TicksPerDay`, `Zero`,
  `FromTicks`, `FromMilliseconds`, `FromSeconds`, `FromMinutes`, `FromHours`,
  `FromDays`, component and total properties, arithmetic and comparison
  operators, `Add`, `Subtract`, `Negate`, `Duration`, `CompareTo`, `Equals`,
  and `ToString()`.
- `System.Diagnostics.Stopwatch`: `Frequency`, `IsHighResolution`,
  `GetTimestamp()`, `StartNew()`, `GetElapsedTime(long)` and
  `GetElapsedTime(long, long)`, `IsRunning`, `Start()`, `Stop()`, `Reset()`,
  `Restart()`, `ElapsedTicks`, `ElapsedMilliseconds`, and `Elapsed`.
- `System.DateTimeOffset`: `UtcNow`, `FromUnixTimeSeconds`,
  `FromUnixTimeMilliseconds`, calendar constructors and properties (`Year`,
  `Month`, `Day`, `Hour`, `Minute`, `Second`, `Millisecond`, `Ticks`,
  `UtcTicks`, `Offset`), `ToUnixTimeSeconds`, `ToUnixTimeMilliseconds`,
  `Add`, `AddSeconds`, `AddMilliseconds`, `Subtract`, `ToUniversalTime`,
  `ToOffset`, comparison operators, and ISO-8601 `ToString()` / `ToString("O")`.
- `System.IO.MemoryStream`: in-memory `Stream` supporting `Read`, `Write`,
  `Seek`, `Flush`, `Length`, `Position`, and `ToArray()`.

### Streaming JSON (`System.Text.Json`)

- `JsonTokenType`, `JsonException`, `JsonReaderOptions` (`MaxDepth`,
  `AllowTrailingCommas`), `JsonReaderState`, and `JsonWriterOptions`
  (`Indented`).
- `Utf8JsonReader` (`ref struct` over `ReadOnlySpan<byte>`): `Read()`,
  `TokenType`, `CurrentDepth`, `BytesConsumed`, `TokenStartIndex`,
  `IsFinalBlock`, `CurrentState`, `ValueSpan`, `GetString()`,
  `ValueTextEquals(string)`, `GetBoolean()`, `GetInt32()`, `TryGetInt32`,
  `GetInt64()`, `TryGetInt64`, `GetDouble()`, `TryGetDouble`, and `Skip()`.
- `Utf8JsonWriter` (`IDisposable` over `Stream`): `WriteStartObject`,
  `WriteEndObject`, `WriteStartArray`, `WriteEndArray`, `WritePropertyName`,
  `WriteStringValue`/`WriteString`, `WriteNumberValue`/`WriteNumber`
  (`int`, `long`, `double`), `WriteBooleanValue`/`WriteBoolean`,
  `WriteNullValue`/`WriteNull`, `Flush()`, and `Dispose()`.
- M19 adds `JsonDocument`, `JsonElement` and typed `JsonSerializer`. See
  [JSON documents and typed serialisation](json-documents.md).

## Design decisions

- **Portable time primitives.** `runtime/arc_time.inc` wraps
  `QueryPerformanceCounter` / `QueryPerformanceFrequency` /
  `GetSystemTimeAsFileTime` on Windows and `clock_gettime` (`CLOCK_MONOTONIC`
  and `CLOCK_REALTIME`) on Linux and macOS. Raw stopwatch ticks are converted
  to 100-nanosecond `TimeSpan` ticks without 64-bit multiplication overflow.
- **Zero-allocation streaming reader state.** `JsonReaderState` tracks up to
  64 levels of object/array nesting in a 64-bit container bitmask, so saving
  and restoring state across buffer refills allocates no heap objects.
- **Split-buffer safety.** When `isFinalBlock` is `false`, `Utf8JsonReader.Read()`
  returns `false` without advancing `BytesConsumed` past an incomplete string,
  escape sequence, number, or literal so the caller can carry the tail bytes
  into the next read window.

## Verification

`samples/time_and_json.cs` verifies `Stopwatch`, `TimeSpan`,
`DateTimeOffset.UtcNow` and ISO-8601 formatting, `Utf8JsonWriter` escaping,
`Utf8JsonReader` streaming across 7-byte buffer chunks, Unicode surrogate-pair
escapes, and `JsonException` on malformed inputs with `live=0`.
