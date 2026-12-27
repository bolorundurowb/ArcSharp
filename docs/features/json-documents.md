# JSON documents and typed serialisation

M19 step 5 adds a document object model and typed serialisation on the M16
streaming reader and writer.

## Documents

`JsonDocument.Parse` accepts a string, `ReadOnlySpan<byte>` or
`ReadOnlyMemory<byte>`. The document copies the UTF-8 input and owns the
parsed tree. `RootElement` is a borrowed `JsonElement`. After `Dispose`,
access to the document or a borrowed element throws
`ObjectDisposedException`.

`JsonElement.Clone` parses the element's raw text into a new document, so the
clone stays valid after the original document is disposed.

| Member | Behaviour |
|---|---|
| `ValueKind` | `Object`, `Array`, `String`, `Number`, `True`, `False` or `Null`. |
| `GetProperty` / `TryGetProperty` | Looks up an object property by ordinal name, returning the last occurrence when a name is repeated. |
| `GetArrayLength` and the indexer | Read an array element. |
| `EnumerateObject` / `EnumerateArray` | Walk children with `MoveNext` and `Current`. |
| `GetString`, `GetBoolean`, `GetInt32`, `GetInt64`, `GetDouble` | Convert a matching value. |
| `GetRawText` | Returns the original JSON text of the element. |

Malformed input, trailing text and depth above 64 throw `JsonException`.

## Serialisation

`JsonSerializer.Serialize<T>` and `Deserialize<T>` accept an optional
`JsonSerializerOptions` value.

Supported shapes are the integer types, `float`, `double`, `bool`, `char`,
`string`, nullable primitives, arrays, `List<T>`, `Dictionary<string,TValue>`,
and ordinary classes or structs. A class needs a public parameterless
constructor. Public instance fields and public readable properties are
included. A property without a setter is written and ignored on read.

`CamelCase` writes and reads camel-case names. `PropertyNameCaseInsensitive`
matches names without regard to case. `DefaultIgnoreCondition.WhenWritingNull`
omits null reference members. `WriteIndented` uses the writer's indented
form. Unknown properties are ignored. A missing `required` member throws
`JsonException`. A cyclic class graph throws `JsonException`.

Unsupported shapes, including dictionaries whose key is not `string`, report
`ARC3001`. Polymorphic serialisation and runtime code generation are outside
this surface.

The compiler builds a write plan and a read plan for each closed `T` that a
program uses. Those plans call the streaming writer and the document reader.

## Verification

`samples/m19_json.cs` parses a document, clones an array, enumerates
properties, rejects malformed input, checks disposal, round-trips a class,
a list and a dictionary, applies camel-case and null-omission options, and
rejects a cyclic graph. It prints `m19 json PASS`.
