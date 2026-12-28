using System.Collections.Generic;

namespace System.Net.Http.Headers
{
    public class HttpHeaders
    {
        private readonly List<string> _names = new List<string>();
        private readonly List<string> _values = new List<string>();

        public void Add(string name, string value)
        {
            if (name == null)
            {
                throw new ArgumentNullException("name");
            }

            int index = IndexOf(name);
            if (index >= 0)
            {
                _values[index] = _values[index] + ", " + value;
            }
            else
            {
                _names.Add(name);
                _values.Add(value);
            }
        }

        public bool TryGetValues(string name, out IEnumerable<string> values)
        {
            int index = IndexOf(name);
            if (index >= 0)
            {
                string[] one = new string[1];
                one[0] = _values[index];
                values = one;
                return true;
            }

            values = null;
            return false;
        }

        public bool Contains(string name) => IndexOf(name) >= 0;

        public void Remove(string name)
        {
            int index = IndexOf(name);
            if (index >= 0)
            {
                _names.RemoveAt(index);
                _values.RemoveAt(index);
            }
        }

        internal string Get(string name)
        {
            int index = IndexOf(name);
            return index >= 0 ? _values[index] : null;
        }

        internal int Count => _names.Count;

        internal string NameAt(int index) => _names[index];

        internal string ValueAt(int index) => _values[index];

        private int IndexOf(string name)
        {
            for (int i = 0; i < _names.Count; i++)
            {
                if (string.Equals(_names[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
        }
    }

    public class HttpContentHeaders : HttpHeaders
    {
        public long? ContentLength { get; set; }

        public string ContentType
        {
            get => Get("Content-Type");
            set
            {
                Remove("Content-Type");
                if (value != null)
                {
                    Add("Content-Type", value);
                }
            }
        }
    }

    public class HttpRequestHeaders : HttpHeaders
    {
        public string Host
        {
            get => Get("Host");
            set
            {
                Remove("Host");
                if (value != null)
                {
                    Add("Host", value);
                }
            }
        }
    }

    public class HttpResponseHeaders : HttpHeaders
    {
    }
}
