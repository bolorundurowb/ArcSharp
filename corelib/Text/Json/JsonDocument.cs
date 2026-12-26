using System.Collections.Generic;
using System.Text;

namespace System.Text.Json
{
    internal sealed class JsonStore
    {
        public JsonValueKind[] Kinds;
        public string[] Names;
        public string[] Texts;
        public int[] Starts;
        public int[] Lengths;
        public int[] FirstChild;
        public int[] NextSibling;
        public int[] ChildCount;
        public int Count;
    }

    public sealed class JsonDocument : IDisposable
    {
        private readonly byte[] _utf8;
        private readonly JsonStore _store;
        private bool _disposed;

        private JsonDocument(byte[] utf8, JsonStore store)
        {
            _utf8 = utf8;
            _store = store;
        }

        public JsonElement RootElement
        {
            get
            {
                EnsureAlive();
                return new JsonElement(this, 0);
            }
        }

        public static JsonDocument Parse(string json)
        {
            if (json == null)
            {
                throw new ArgumentNullException("json");
            }

            return Parse(Encoding.UTF8.GetBytes(json));
        }

        public static JsonDocument Parse(ReadOnlyMemory<byte> utf8Json)
        {
            return Parse(utf8Json.ToArray());
        }

        public static JsonDocument Parse(ReadOnlySpan<byte> utf8Json)
        {
            return Parse(utf8Json.ToArray());
        }

        internal static JsonDocument Parse(byte[] utf8)
        {
            if (utf8 == null)
            {
                throw new ArgumentNullException("utf8");
            }

            var copy = new byte[utf8.Length];
            for (int i = 0; i < utf8.Length; i++)
            {
                copy[i] = utf8[i];
            }

            var reader = new Utf8JsonReader(new ReadOnlySpan<byte>(copy));
            if (!reader.Read())
            {
                throw new JsonException("JSON input is empty.");
            }

            var builder = new JsonBuilder();
            ParseNode(ref reader, copy, builder, 0, null);
            if (reader.Read())
            {
                throw new JsonException("Additional text after the JSON value.");
            }

            return new JsonDocument(copy, builder.ToStore());
        }

        public void Dispose()
        {
            _disposed = true;
        }

        internal JsonStore Store
        {
            get
            {
                EnsureAlive();
                return _store;
            }
        }

        internal void EnsureAlive()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("JsonDocument");
            }
        }

        internal string RawText(int index)
        {
            EnsureAlive();
            return Encoding.UTF8.GetString(_utf8, _store.Starts[index], _store.Lengths[index]);
        }

        private static int ParseNode(ref Utf8JsonReader reader, byte[] utf8, JsonBuilder builder, int depth, string name)
        {
            if (depth > 64)
            {
                throw new JsonException("JSON maximum depth exceeded.");
            }

            int start = (int)reader.TokenStartIndex;
            int index = builder.Add(name, start);
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    builder.SetKind(index, JsonValueKind.Object);
                    ParseObject(ref reader, utf8, builder, depth + 1, index);
                    break;
                case JsonTokenType.StartArray:
                    builder.SetKind(index, JsonValueKind.Array);
                    ParseArray(ref reader, utf8, builder, depth + 1, index);
                    break;
                case JsonTokenType.String:
                    builder.SetKind(index, JsonValueKind.String);
                    builder.SetText(index, reader.GetString());
                    break;
                case JsonTokenType.Number:
                    builder.SetKind(index, JsonValueKind.Number);
                    builder.SetText(index, Encoding.UTF8.GetString(utf8, start, (int)reader.BytesConsumed - start));
                    break;
                case JsonTokenType.True:
                    builder.SetKind(index, JsonValueKind.True);
                    break;
                case JsonTokenType.False:
                    builder.SetKind(index, JsonValueKind.False);
                    break;
                case JsonTokenType.Null:
                    builder.SetKind(index, JsonValueKind.Null);
                    break;
                default:
                    throw new JsonException("Unexpected JSON token.");
            }

            int length = (int)reader.BytesConsumed - start;
            builder.SetLength(index, length < 0 ? 0 : length);
            return index;
        }

        private static void ParseObject(ref Utf8JsonReader reader, byte[] utf8, JsonBuilder builder, int depth, int parent)
        {
            int previous = -1;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return;
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    throw new JsonException("Expected a JSON property name.");
                }

                string name = reader.GetString();
                if (!reader.Read())
                {
                    throw new JsonException("Unexpected end of JSON object.");
                }

                int child = ParseNode(ref reader, utf8, builder, depth, name);
                builder.Attach(parent, previous, child);
                previous = child;
            }

            throw new JsonException("Unexpected end of JSON object.");
        }

        private static void ParseArray(ref Utf8JsonReader reader, byte[] utf8, JsonBuilder builder, int depth, int parent)
        {
            int previous = -1;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray)
                {
                    return;
                }

                int child = ParseNode(ref reader, utf8, builder, depth, null);
                builder.Attach(parent, previous, child);
                previous = child;
            }

            throw new JsonException("Unexpected end of JSON array.");
        }
    }

    internal sealed class JsonBuilder
    {
        private readonly List<JsonValueKind> _kinds = new List<JsonValueKind>();
        private readonly List<string> _names = new List<string>();
        private readonly List<string> _texts = new List<string>();
        private readonly List<int> _starts = new List<int>();
        private readonly List<int> _lengths = new List<int>();
        private readonly List<int> _firstChild = new List<int>();
        private readonly List<int> _nextSibling = new List<int>();
        private readonly List<int> _childCount = new List<int>();

        public void SetKind(int index, JsonValueKind kind)
        {
            _kinds[index] = kind;
        }

        public void SetText(int index, string text)
        {
            _texts[index] = text;
        }

        public void SetLength(int index, int length)
        {
            _lengths[index] = length;
        }

        public int Add(string name, int start)
        {
            _kinds.Add(JsonValueKind.Undefined);
            _names.Add(name);
            _texts.Add(null);
            _starts.Add(start);
            _lengths.Add(0);
            _firstChild.Add(-1);
            _nextSibling.Add(-1);
            _childCount.Add(0);
            return _kinds.Count - 1;
        }

        public void Attach(int parent, int previous, int child)
        {
            if (previous < 0)
            {
                _firstChild[parent] = child;
            }
            else
            {
                _nextSibling[previous] = child;
            }

            _childCount[parent] = _childCount[parent] + 1;
        }

        public JsonStore ToStore()
        {
            var store = new JsonStore();
            store.Count = _kinds.Count;
            store.Kinds = CopyKinds(_kinds);
            store.Names = CopyStrings(_names);
            store.Texts = CopyStrings(_texts);
            store.Starts = CopyInts(_starts);
            store.Lengths = CopyInts(_lengths);
            store.FirstChild = CopyInts(_firstChild);
            store.NextSibling = CopyInts(_nextSibling);
            store.ChildCount = CopyInts(_childCount);
            return store;
        }

        private static JsonValueKind[] CopyKinds(List<JsonValueKind> values)
        {
            var array = new JsonValueKind[values.Count];
            for (int i = 0; i < values.Count; i++)
            {
                array[i] = values[i];
            }

            return array;
        }

        private static string[] CopyStrings(List<string> values)
        {
            var array = new string[values.Count];
            for (int i = 0; i < values.Count; i++)
            {
                array[i] = values[i];
            }

            return array;
        }

        private static int[] CopyInts(List<int> values)
        {
            var array = new int[values.Count];
            for (int i = 0; i < values.Count; i++)
            {
                array[i] = values[i];
            }

            return array;
        }
    }
}
