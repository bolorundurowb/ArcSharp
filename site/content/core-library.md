---
title: Core library and LINQ
description: Strings and formatting, decimal arithmetic, generic collections, iterators, LINQ to objects, and anonymous types in ArcSharp.
---

# Core library and LINQ

ArcSharp ships a self-contained core library written in C# under `corelib/` and embedded in the compiler, backed by string and decimal helpers in the C runtime. Every type follows the ARC memory model and releases elements deterministically.

## Process and console

`Main()` or `Main(string[] args)` can return `void`, `int`, `Task` or
`Task<int>`. Run the executable directly to pass arguments. Roslyn selects
the entry point and ArcSharp passes the process arguments after the
executable name. An `int` result determines the exit status.

| API | Supported forms |
|---|---|
| Standard input | `Console.ReadLine()` and `Console.In.ReadLine()`. Read a UTF-8 line, or return null at end of input. |
| Standard output | Existing `Console.Write` and `Console.WriteLine` overloads. `Console.Out` also supports direct calls to `Write(string)`, `WriteLine(string)` and `WriteLine()`. |
| Standard error | Direct calls to `Console.Error.Write(string)`, `Console.Error.WriteLine(string)` and `Console.Error.WriteLine()`. |
| Environment | `Environment.GetEnvironmentVariable(string)` reads from the current process. Missing variables return null. A null name raises `ArgumentNullException`. `Environment.CurrentDirectory` reads and writes the process current directory. |

Redirect the streams when launching the executable to connect pipes or files.
The line reader accepts LF, CR and CRLF. The output streams encode text as
UTF-8.

## Strings and formatting

Strings store immutable length-delimited UTF-16 code units. `Length` counts code units and indexing (`str[i]`) returns a `char`. Supplementary Unicode characters occupy two code units, and console output transcodes UTF-16 to UTF-8.

| API | Supported forms |
|---|---|
| **Search & comparison** | `Equals`, `Contains`, `IndexOf`, `StartsWith`, `EndsWith` (ordinal UTF-16 matching; `Contains` and `IndexOf` accept `string` or `char`) |
| **Manipulation** | `Substring(start)`, `Substring(start, length)`, `Trim()`, `Replace` (`char` or `string`), `string.Concat` (2–4 strings), `string.IsNullOrEmpty`, `string.IsNullOrWhiteSpace` |
| **Text utilities** | `Split`, `Join`, `TrimStart`, `TrimEnd`, invariant case conversion, padding, `Insert`, `Remove`, `LastIndexOf`, `ToCharArray`, `char` classification, `Guid` and a bounded `Regex` surface. See the text utilities guide in the repository documentation. |
| **Text conversion** | Parameterless `ToString()` on strings, `char`, `bool`, integers, `float`, `double`, and `decimal` |
| **Numeric formats** | Integer `D`, `X`, `G`; floating-point `F`, `E`, `G` (upper or lower case, precision up to 99, invariant culture) |
| **Interpolation & `string.Format`** | Ordinary `$"..."` interpolated strings and `string.Format` with escaped braces, alignment, and numeric format specifiers |
| **`System.Text.StringBuilder`** | Empty or string constructor, `Length`, `Append` (strings and primitives), `AppendLine`, `Clear`, `ToString()` |

`StringBuilder` grows a UTF-16 character buffer geometrically and appends characters directly. `ToString()` creates an immutable snapshot after a mutation and reuses it until the next mutation. `Clear()` retains the buffer for reuse.

On Windows x64, five warm release benchmark launches appending 100,000 characters gave median times of 379.72 ms before and 28.62 ms after the change. Verify allocations fell from 200,011 to 26 with `live=0`. Release peak private commit rose from 1.64 to 2.93 MiB because managed character slots occupy eight bytes each.

```csharp Formatting and StringBuilder
using System;
using System.Text;

var sb = new StringBuilder("Items: ");
sb.Append(3);
sb.AppendLine();
Console.WriteLine($"hex={255:X4} fixed={3.14159:F2}");
Console.Write(sb.ToString());
```

## `decimal`

`decimal` provides 128-bit exact base-ten arithmetic with a scale up to 28 digits, including `decimal.Zero`, `One`, `MinusOne`, `MaxValue`, and `MinValue`.

- Supports `+`, `-`, `*`, `/`, `%`, `++`, `--`, comparisons, `decimal?`, arrays, and class/struct fields.
- Implicit conversions from integer types and `char`; explicit casts from `float`/`double` and to numeric types (raising `OverflowException` if out of range).
- `ToString()` and string concatenation format the exact digits with an optional minus sign and decimal point. Format strings and multi-argument `new decimal(...)` constructors are not supported. Parsing and rounding are listed under numerics.

## Numerics and primitive conversions

`Math`, `MathF`, `Random`, invariant `Parse`/`TryParse`, `Convert` and Base64 are documented in the numerics guide. `Random` sequences can differ from .NET.

## Generic collections

`System.Collections.Generic` provides five core collections:

| Type | Supported members |
|---|---|
| `List<T>` | `Count`, `Capacity`, indexer, `Add`, `AddRange`, `Insert`, `Remove`, `RemoveAt`, `RemoveAll`, `Clear`, `Contains`, `IndexOf`, `Sort`, `CopyTo`, `ToArray`, capacity constructor |
| `Dictionary<TKey, TValue>` | `Count`, indexer, `Add`, `TryAdd`, `ContainsKey`, `TryGetValue`, `Remove`, `Clear`, `Keys`, `Values`, `CopyTo`, capacity constructor |
| `HashSet<T>` | `Count`, `Add`, `Contains`, `Remove`, `Clear`, `CopyTo`, `UnionWith`, `IntersectWith`, `ExceptWith`, `SetEquals` |
| `Queue<T>` | `Count`, `Enqueue`, `Dequeue`, `TryDequeue`, `Peek`, `TryPeek`, `Clear` |
| `Stack<T>` | `Count`, `Push`, `Pop`, `TryPop`, `Peek`, `TryPeek`, `Clear` |

All five collections support generic `foreach` (`GetEnumerator()`), detect mutation during enumeration, and release removed or overwritten elements immediately at that statement.

```csharp Collections with deterministic release
using System;
using System.Collections.Generic;

var scores = new Dictionary<string, int>();
scores["ada"] = 3;
scores["ada"] = 4;

var items = new List<string>();
items.Add("alpha");
items.Add("beta");
foreach (var item in items)
{
    Console.WriteLine(item);
}
```

### Element equality and hashing

`Array.Sort` and `List<T>.Sort` use a common in-place heapsort with an already-sorted check. List sorting touches only the live prefix and invalidates existing enumerators when sorting begins. A throwing comparer leaves the elements present in a possibly partially sorted order. A Windows x64 `-O2 --verify` benchmark at 4,096 reverse-ordered elements reduced comparisons from 8,386,560 to 82,305, with array and list times falling from about 554 ms to about 20 ms.

The compiler specialises equality and hashing for each closed element or key type:

| Element type | Equality & hashing |
|---|---|
| Integers, `char`, `bool`, enums | Value equality and hash |
| `string` | Ordinal UTF-16 equality, FNV-1a hash (`null` hashes to `0`) |
| Class without overrides / arrays / interfaces | Reference identity |
| Class overriding `Equals(object)` | Calls `Equals(object)` and `GetHashCode()` overrides |
| Record class | Synthesised record `Equals` and `GetHashCode` |
| Struct | Must declare its own `Equals(T)` and `GetHashCode()` (otherwise `ARC3001`) |

`float`, `double`, `decimal`, delegates, and `object` cannot be used as collection elements or dictionary keys (`ARC3001`). Unlike .NET, `null` is accepted as a `Dictionary` key (equal only to `null`, hash `0`).

## Iterators

Methods and property getters returning `IEnumerable<T>`, `IEnumerator<T>`, `IEnumerable`, or `IEnumerator` can use `yield return` and `yield break`.

```csharp Iterator method
using System;
using System.Collections.Generic;

class Program
{
    static IEnumerable<int> EvensUpTo(int max)
    {
        for (int i = 0; i <= max; i += 2)
        {
            yield return i;
        }
    }

    static void Main()
    {
        foreach (var n in EvensUpTo(6))
        {
            Console.WriteLine(n);
        }
    }
}
```

The compiler lowers each iterator to an ARC-managed state machine. `finally` blocks and `using` statements inside an iterator execute when enumeration finishes, breaks early, or throws an exception. Iterators in structs and `yield` inside local functions report `ARC3001`.

## LINQ to objects and anonymous types

`System.Linq` provides lazy LINQ to objects over `IEnumerable<T>` (arrays convert implicitly to `IEnumerable<T>`) in both method syntax and query syntax (`from`, `where`, `select`, `let`, `join`, `orderby`, `group ... by`, `into`, and multiple `from` clauses).

| Category | Supported operators |
|---|---|
| **Sources** | `Range`, `Repeat`, `Empty`, `AsEnumerable` |
| **Filtering** | `Where` (with or without index), `Take`, `TakeWhile`, `TakeLast`, `Skip`, `SkipWhile`, `SkipLast`, `Distinct` |
| **Projection** | `Select` (with or without index), `SelectMany`, `Zip` |
| **Combining** | `Concat`, `Append`, `Prepend`, `Union`, `Intersect`, `Except`, `Reverse`, `DefaultIfEmpty` |
| **Ordering** | `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending` (optional `IComparer<TKey>`) |
| **Grouping & joins** | `GroupBy`, `ToLookup`, `Join`, `GroupJoin` |
| **Quantifiers & access** | `Any`, `All`, `Contains`, `SequenceEqual`, `Count`, `LongCount`, `First`/`FirstOrDefault`, `Last`/`LastOrDefault`, `Single`/`SingleOrDefault`, `ElementAt`/`ElementAtOrDefault` |
| **Aggregates & conversions** | `Aggregate`, `Min`, `Max`, `MinBy`, `MaxBy`, `Sum`, `Average`, `ToList`, `ToArray`, `ToHashSet`, `ToDictionary` |

```csharp LINQ query syntax with anonymous types
using System;
using System.Collections.Generic;
using System.Linq;

class Program
{
    static void Main()
    {
        var numbers = new List<int>();
        for (int i = 1; i <= 6; i++)
        {
            numbers.Add(i);
        }

        var evens = from n in numbers
                    where n % 2 == 0
                    select new { n, Square = n * n };

        foreach (var item in evens)
        {
            Console.WriteLine(item);
        }

        Console.WriteLine(numbers.Where(n => n > 3).Sum());
    }
}
```

```arc-output Output with --verify
{ n = 2, Square = 4 }
{ n = 4, Square = 16 }
{ n = 6, Square = 36 }
15
[arc] alloc=57 dead=57 freed=57 live=0
```

Known collection counts and indexed sources provide fast paths for `Count`,
`LongCount`, `Any`, `First`, `Last`, `ElementAt` and the corresponding
`OrDefault` overloads without enumerating. `Contains` uses the collection's
own membership check when available; explicit comparers use enumeration.
`ToArray` and `ToList` copy known sources into exact-sized independent storage.
Other sequences are enumerated once, with the usual disposal and exception
behaviour. `HashSet<T>.Add` performs one dictionary probe for insertion and
duplicate detection.

### LINQ limits

- `Cast` and `OfType` require a class element type. Comparer overloads of `Contains`, `Distinct` and `SequenceEqual` are provided. `IQueryable` and PLINQ are not provided.
- Ordering keys must be a primitive, `string`, a type declaring `CompareTo`, or paired with an `IComparer<TKey>`.
- Anonymous types cannot capture or mention a generic type parameter (`ARC3001`).
- Every operator disposes its source enumerator and releases internal buffers when enumeration ends (including on early exit such as `First()` or `Take(n)`).

## Files and text

ArcSharp supports portable file I/O, path composition, directory enumeration, UTF-8 encoding, integer `TryParse`, and ordinal string comparisons:

- `System.IO.Path`: `DirectorySeparatorChar`, `AltDirectorySeparatorChar`, `Combine`, `GetFileName`, `GetFileNameWithoutExtension`, `GetExtension`, `GetDirectoryName`, `IsPathRooted`, `GetFullPath`, `GetTempPath`, `GetRandomFileName`, `GetTempFileName`, `ChangeExtension`, `GetRelativePath`.
- `System.IO.Directory`: `Exists`, `CreateDirectory`, `Delete`, `Move`, `GetCurrentDirectory`, `SetCurrentDirectory`, `GetFiles`, `GetDirectories`, `GetFileSystemEntries`, `EnumerateFiles`, `EnumerateDirectories`, `EnumerateFileSystemEntries`.
- `System.IO.Stream`, `FileStream`, `StreamReader`, `StreamWriter`, and `File` (`Exists`, `Open`, `OpenRead`, `OpenWrite`, `Create`, `OpenText`, `CreateText`, `AppendText`, `Copy`, `Move`, `AppendAllText`, `AppendAllBytes`, `ReadAllBytes`, `WriteAllBytes`, `ReadAllText`, `WriteAllText`, `ReadAllLines`, `Delete`). Streams also support `SetLength`, `CopyTo`, and `Memory<byte>` asynchronous read and write overloads.
- `Environment.CurrentDirectory` reads and writes the process current directory.
- `System.Text.Encoding` and `UTF8Encoding` (replacement `\uFFFD` mode by default, or `DecoderFallbackException` / `EncoderFallbackException` when `throwOnInvalidBytes` is `true`).
- Integer `TryParse(string, out T)` for all eight signed and unsigned fixed-width integer types.
- `StringComparison.Ordinal` and `StringComparison.OrdinalIgnoreCase` with `CompareOrdinal`, `Compare`, `Equals`, `StartsWith`, `EndsWith`, `IndexOf`, and `Contains`.
- Native file and directory operations reject paths containing NUL code units. File errors raise `FileNotFoundException`, `DirectoryNotFoundException`, `UnauthorizedAccessException`, or `IOException`. An idle `FileStream.Dispose()` closes the native handle immediately, and a finaliser closes it if released without disposal.

## Time and JSON

ArcSharp provides monotonic timing, UTC timestamps, in-memory streams, and streaming UTF-8 JSON:

- `System.TimeSpan`: tick constants, constructors, `From*` factories, component and `Total*` properties, arithmetic and comparison operators, and `ToString()`.
- `System.Diagnostics.Stopwatch`: `Frequency`, `GetTimestamp()`, `StartNew()`, `GetElapsedTime`, `Start()`, `Stop()`, `Reset()`, `Restart()`, `ElapsedTicks`, `ElapsedMilliseconds`, and `Elapsed`.
- `System.DateTimeOffset`: `UtcNow`, `FromUnixTimeSeconds`, `FromUnixTimeMilliseconds`, calendar constructors and properties, `ToUnixTimeSeconds`/`ToUnixTimeMilliseconds`, `Add`/`Subtract`, `ToUniversalTime`, `ToOffset`, and ISO-8601 `ToString("O")`.
- `System.IO.MemoryStream`: resizable in-memory `Stream` with `ToArray()`.
- `System.Text.Json`: `JsonTokenType`, `JsonException`, `JsonReaderOptions`, `JsonReaderState`, `JsonWriterOptions`, streaming `Utf8JsonReader` (including tokens split across buffers, Unicode escapes and strict validation), and `Utf8JsonWriter`.
- `JsonDocument`, `JsonElement`, `JsonValueKind` and `JsonSerializer.Serialize<T>` / `Deserialize<T>` for primitives, strings, arrays, lists, string-keyed dictionaries, and ordinary classes or structs with a public parameterless constructor. Options cover camel-case names, indentation and omitting null values. Unsupported shapes report `ARC3001`.

## Synchronisation

`Interlocked` covers the `int` and `long` overloads of `Increment`, `Decrement`, `Add`, `Exchange` and `CompareExchange`, plus `long` `Read`. `Volatile.Read` and `Volatile.Write` cover `int`, `long` and references. Volatile reference access uses the shared slot acquisition protocol and preserves ARC ownership. `Monitor` and `lock` are re-entrant. Monitor waits distinguish pulses from lock release notifications, and entries are removed when their objects die. `SemaphoreSlim`, `TaskCompletionSource<T>`, `CancellationToken.Register` and the lock-based `ConcurrentQueue<T>`, `ConcurrentStack<T>` and `ConcurrentDictionary<TKey,TValue>` in `System.Collections.Concurrent` run on the worker pool. `ConcurrentDictionary.GetOrAdd` may run its factory more than once.

A closeout program parses records, sorts them with `IComparer<T>`, sums them on the worker pool and writes typed JSON. `Array.Sort` still requires the element type to implement `IComparable<T>`.

## Networking

M20 adds `IPAddress`, `IPEndPoint`, `Dns`, sockets, `TcpClient`, `TcpListener`, `UdpClient`, `Uri`, `SslStream`, `HttpClient` and `HttpListener`. TLS validates the peer certificate chain and hostname, fails if an explicitly configured trust file cannot be loaded, and bounds Schannel encrypted input to 1 MiB. HTTP clients use bounded buffered content and close each connection after its response. The HTTP listener supports a root prefix, up to 64 accepted clients, a 30-second request-read deadline and graceful shutdown. Asynchronous UDP receive preserves the sender endpoint. See the [networking guide](https://github.com/bolorundurowb/ArcSharp/blob/master/docs/features/networking.md) for the supported members, limits and fixture environment variables.

## Asynchronous streams

`Stream.ReadAsync(byte[], int, int)`, `WriteAsync(byte[], int, int)` and
`FlushAsync()` support optional cancellation-token overloads. Memory streams
complete synchronously. Two dedicated native threads execute file requests,
with a limit of 64 outstanding requests. Independent streams overlap; a
conflicting operation on a busy file stream raises `InvalidOperationException`.
Read destinations must remain untouched until completion. Writes copy the
requested bytes before submission. Cancellation prevents queued requests from
starting; active calls finish and report their outcomes. Copying and asynchronous
disposal (`DisposeAsync`, `CopyToAsync` and `File.*Async`) are supported in M18.4.
