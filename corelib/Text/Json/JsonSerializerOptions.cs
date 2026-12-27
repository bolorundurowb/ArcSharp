namespace System.Text.Json
{
    public enum JsonIgnoreCondition
    {
        Never = 0,
        WhenWritingNull = 1
    }

    public sealed class JsonSerializerOptions
    {
        public bool WriteIndented { get; set; }

        public bool PropertyNameCaseInsensitive { get; set; }

        public JsonIgnoreCondition DefaultIgnoreCondition { get; set; }

        public bool CamelCase { get; set; }
    }

    internal static class JsonNaming
    {
        public static string Convert(string name, JsonSerializerOptions options)
        {
            if (options == null || !options.CamelCase || name == null || name.Length == 0)
            {
                return name;
            }

            char first = name[0];
            if (first >= 'A' && first <= 'Z')
            {
                return ((char)(first + 32)).ToString() + name.Substring(1);
            }

            return name;
        }

        public static bool NamesEqual(string left, string right, JsonSerializerOptions options)
        {
            if (options != null && options.PropertyNameCaseInsensitive)
            {
                return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
            }

            return string.Equals(left, right, StringComparison.Ordinal);
        }

        public static string FromChar(char value)
        {
            return value.ToString();
        }
    }

    internal sealed class JsonSeen
    {
        private object[] _items = new object[4];
        private int _count;

        public void Enter(object value)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_items[i] == value)
                {
                    throw new JsonException("A JSON cycle was detected.");
                }
            }

            if (_count == _items.Length)
            {
                var grown = new object[_items.Length * 2];
                for (int i = 0; i < _items.Length; i++)
                {
                    grown[i] = _items[i];
                }

                _items = grown;
            }

            _items[_count] = value;
            _count = _count + 1;
        }

        public void Leave()
        {
            if (_count > 0)
            {
                _count = _count - 1;
                _items[_count] = null;
            }
        }
    }
}
