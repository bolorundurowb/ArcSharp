using System.Collections.Generic;

namespace System.Text.Json
{
    public readonly struct JsonElement
    {
        private readonly JsonDocument _document;
        private readonly int _index;

        internal JsonElement(JsonDocument document, int index)
        {
            _document = document;
            _index = index;
        }

        public JsonValueKind ValueKind
        {
            get
            {
                EnsureAlive();
                return _document.Store.Kinds[_index];
            }
        }

        public int GetArrayLength()
        {
            EnsureKind(JsonValueKind.Array);
            return _document.Store.ChildCount[_index];
        }

        public JsonElement this[int index]
        {
            get
            {
                EnsureKind(JsonValueKind.Array);
                if (index < 0 || index >= _document.Store.ChildCount[_index])
                {
                    throw new IndexOutOfRangeException();
                }

                return new JsonElement(_document, ChildAt(index));
            }
        }

        public JsonElement GetProperty(string propertyName)
        {
            JsonElement value;
            if (!TryGetProperty(propertyName, out value))
            {
                throw new KeyNotFoundException("The JSON property was not found.");
            }

            return value;
        }

        public bool TryGetProperty(string propertyName, out JsonElement value)
        {
            EnsureKind(JsonValueKind.Object);
            if (propertyName == null)
            {
                throw new ArgumentNullException("propertyName");
            }

            JsonStore store = _document.Store;
            int child = store.FirstChild[_index];
            int match = -1;
            while (child >= 0)
            {
                if (string.Equals(store.Names[child], propertyName, StringComparison.Ordinal))
                {
                    match = child;
                }

                child = store.NextSibling[child];
            }

            if (match >= 0)
            {
                value = new JsonElement(_document, match);
                return true;
            }

            value = default(JsonElement);
            return false;
        }

        public string GetString()
        {
            EnsureAlive();
            JsonStore store = _document.Store;
            if (store.Kinds[_index] == JsonValueKind.Null)
            {
                return null;
            }

            EnsureKind(JsonValueKind.String);
            return store.Texts[_index];
        }

        public bool GetBoolean()
        {
            EnsureAlive();
            JsonValueKind kind = _document.Store.Kinds[_index];
            if (kind == JsonValueKind.True)
            {
                return true;
            }

            if (kind == JsonValueKind.False)
            {
                return false;
            }

            throw new InvalidOperationException("The JSON value is not a boolean.");
        }

        public int GetInt32()
        {
            EnsureKind(JsonValueKind.Number);
            int value;
            if (!int.TryParse(_document.Store.Texts[_index], out value))
            {
                throw new FormatException("The JSON number is not a 32-bit integer.");
            }

            return value;
        }

        public long GetInt64()
        {
            EnsureKind(JsonValueKind.Number);
            long value;
            if (!long.TryParse(_document.Store.Texts[_index], out value))
            {
                throw new FormatException("The JSON number is not a 64-bit integer.");
            }

            return value;
        }

        public double GetDouble()
        {
            EnsureKind(JsonValueKind.Number);
            double value;
            if (!double.TryParse(_document.Store.Texts[_index], out value))
            {
                throw new FormatException("The JSON number is not a double.");
            }

            return value;
        }

        public string GetRawText()
        {
            EnsureAlive();
            return _document.RawText(_index);
        }

        public JsonElement Clone()
        {
            EnsureAlive();
            JsonDocument copy = JsonDocument.Parse(GetRawText());
            return copy.RootElement;
        }

        public ArrayEnumerator EnumerateArray()
        {
            EnsureKind(JsonValueKind.Array);
            return new ArrayEnumerator(this);
        }

        public ObjectEnumerator EnumerateObject()
        {
            EnsureKind(JsonValueKind.Object);
            return new ObjectEnumerator(this);
        }

        internal int ChildAt(int offset)
        {
            JsonStore store = _document.Store;
            int child = store.FirstChild[_index];
            for (int i = 0; i < offset; i++)
            {
                child = store.NextSibling[child];
            }

            return child;
        }

        private void EnsureAlive()
        {
            if (_document == null)
            {
                throw new InvalidOperationException("The JSON element is undefined.");
            }

            _document.EnsureAlive();
        }

        private void EnsureKind(JsonValueKind kind)
        {
            EnsureAlive();
            if (_document.Store.Kinds[_index] != kind)
            {
                throw new InvalidOperationException("The JSON value has the wrong kind.");
            }
        }

        public struct ArrayEnumerator
        {
            private readonly JsonElement _element;
            private int _index;

            internal ArrayEnumerator(JsonElement element)
            {
                _element = element;
                _index = -1;
            }

            public JsonElement Current => _element[_index];

            public ArrayEnumerator GetEnumerator() => this;

            public bool MoveNext()
            {
                _index = _index + 1;
                return _index < _element.GetArrayLength();
            }
        }

        public struct ObjectEnumerator
        {
            private readonly JsonElement _element;
            private int _offset;

            internal ObjectEnumerator(JsonElement element)
            {
                _element = element;
                _offset = -1;
            }

            public JsonProperty Current
            {
                get
                {
                    int child = _element.ChildAt(_offset);
                    JsonStore store = _element._document.Store;
                    return new JsonProperty(store.Names[child], new JsonElement(_element._document, child));
                }
            }

            public ObjectEnumerator GetEnumerator() => this;

            public bool MoveNext()
            {
                _offset = _offset + 1;
                return _offset < _element._document.Store.ChildCount[_element._index];
            }
        }
    }

    public readonly struct JsonProperty
    {
        public JsonProperty(string name, JsonElement value)
        {
            Name = name;
            Value = value;
        }

        public string Name { get; }

        public JsonElement Value { get; }
    }
}
