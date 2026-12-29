using System.Text;

namespace System
{
    public enum UriKind
    {
        RelativeOrAbsolute = 0,
        Absolute = 1,
        Relative = 2
    }

    public class Uri
    {
        private readonly string _original;
        private readonly string _scheme;
        private readonly string _host;
        private readonly int _port;
        private readonly string _path;
        private readonly string _query;
        private readonly string _fragment;
        private readonly bool _absolute;

        public Uri(string uriString)
            : this(uriString, UriKind.Absolute)
        {
        }

        public Uri(string uriString, UriKind uriKind)
        {
            if (uriString == null)
            {
                throw new ArgumentNullException("uriString");
            }

            _original = uriString;
            if (!TryParse(uriString, uriKind, out _scheme, out _host, out _port, out _path, out _query, out _fragment, out _absolute))
            {
                throw new UriFormatException("Invalid URI: The format of the URI could not be determined.");
            }
        }

        public Uri(Uri baseUri, string relativeUri)
        {
            if (baseUri == null)
            {
                throw new ArgumentNullException("baseUri");
            }

            if (relativeUri == null)
            {
                throw new ArgumentNullException("relativeUri");
            }

            Uri combined = Combine(baseUri, relativeUri);
            _original = combined._original;
            _scheme = combined._scheme;
            _host = combined._host;
            _port = combined._port;
            _path = combined._path;
            _query = combined._query;
            _fragment = combined._fragment;
            _absolute = combined._absolute;
        }

        public string OriginalString => _original;

        public bool IsAbsoluteUri => _absolute;

        public string Scheme => _scheme;

        public string Host => _host;

        public int Port => _port;

        public string AbsolutePath => _path.Length == 0 ? "/" : _path;

        public string Query => _query.Length == 0 ? "" : "?" + _query;

        public string Fragment => _fragment.Length == 0 ? "" : "#" + _fragment;

        public string PathAndQuery => AbsolutePath + Query;

        public bool IsDefaultPort
        {
            get
            {
                if (string.Equals(_scheme, "http", StringComparison.Ordinal))
                {
                    return _port == 80;
                }

                if (string.Equals(_scheme, "https", StringComparison.Ordinal))
                {
                    return _port == 443;
                }

                return false;
            }
        }

        public string AbsoluteUri
        {
            get
            {
                if (!_absolute)
                {
                    throw new InvalidOperationException("This operation is not supported for a relative URI.");
                }

                string authority = _host;
                if (_host.IndexOf(':') >= 0 && !_host.StartsWith("["))
                {
                    authority = "[" + _host + "]";
                }

                string text = _scheme + "://" + authority;
                if (!IsDefaultPort)
                {
                    text = text + ":" + _port;
                }

                text = text + AbsolutePath + Query + Fragment;
                return text;
            }
        }

        public override string ToString() => _absolute ? AbsoluteUri : _original;

        public static bool TryCreate(string uriString, UriKind uriKind, out Uri result)
        {
            result = null;
            if (uriString == null)
            {
                return false;
            }

            try
            {
                result = new Uri(uriString, uriKind);
                return true;
            }
            catch (UriFormatException)
            {
                return false;
            }
        }

        public static string EscapeDataString(string stringToEscape)
        {
            if (stringToEscape == null)
            {
                throw new ArgumentNullException("stringToEscape");
            }

            var builder = new StringBuilder();
            byte[] bytes = Encoding.UTF8.GetBytes(stringToEscape);
            for (int i = 0; i < bytes.Length; i++)
            {
                byte b = bytes[i];
                if (IsUnreserved(b))
                {
                    builder.Append((char)b);
                }
                else
                {
                    builder.Append('%');
                    builder.Append(Hex(b >> 4));
                    builder.Append(Hex(b & 15));
                }
            }

            return builder.ToString();
        }

        public static string UnescapeDataString(string stringToUnescape)
        {
            if (stringToUnescape == null)
            {
                throw new ArgumentNullException("stringToUnescape");
            }

            byte[] bytes = new byte[stringToUnescape.Length];
            int count = 0;
            for (int i = 0; i < stringToUnescape.Length; i++)
            {
                char c = stringToUnescape[i];
                if (c == '%' && i + 2 < stringToUnescape.Length)
                {
                    int hi = HexValue(stringToUnescape[i + 1]);
                    int lo = HexValue(stringToUnescape[i + 2]);
                    if (hi >= 0 && lo >= 0)
                    {
                        bytes[count++] = (byte)((hi << 4) + lo);
                        i = i + 2;
                        continue;
                    }
                }

                bytes[count++] = (byte)c;
            }

            return Encoding.UTF8.GetString(bytes, 0, count);
        }

        private static Uri Combine(Uri baseUri, string relative)
        {
            if (!baseUri.IsAbsoluteUri)
            {
                throw new UriFormatException("The base URI must be absolute.");
            }
            if (TryCreate(relative, UriKind.Absolute, out Uri absolute))
            {
                return absolute;
            }

            string authority = baseUri._scheme + "://" + HostPort(baseUri);
            if (relative.StartsWith("//"))
            {
                return new Uri(baseUri._scheme + ":" + relative);
            }
            if (relative.Length == 0 || relative.StartsWith("#"))
            {
                return new Uri(authority + baseUri.PathAndQuery + relative);
            }
            if (relative.StartsWith("?"))
            {
                return new Uri(authority + baseUri.AbsolutePath + relative);
            }

            if (relative.StartsWith("/"))
            {
                return new Uri(authority + relative);
            }

            string path = baseUri.AbsolutePath;
            int slash = path.LastIndexOf('/');
            string prefix = slash >= 0 ? path.Substring(0, slash + 1) : "/";
            return new Uri(authority + prefix + relative);
        }

        private static string HostPort(Uri uri)
        {
            string host = uri._host;
            if (host.IndexOf(':') >= 0 && !host.StartsWith("["))
            {
                host = "[" + host + "]";
            }

            if (uri.IsDefaultPort)
            {
                return host;
            }

            return host + ":" + uri._port;
        }

        private static bool TryParse(string text, UriKind kind, out string scheme, out string host, out int port, out string path, out string query, out string fragment, out bool absolute)
        {
            scheme = "";
            host = "";
            port = 0;
            path = "";
            query = "";
            fragment = "";
            absolute = false;

            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] <= 32 || text[i] == 127 || text[i] == '\\')
                {
                    return false;
                }
            }

            int schemeEnd = text.IndexOf(':');
            if (schemeEnd <= 0)
            {
                if (kind == UriKind.Absolute)
                {
                    return false;
                }

                path = text;
                absolute = false;
                return true;
            }

            scheme = text.Substring(0, schemeEnd).ToLowerInvariant();
            if (kind == UriKind.Relative)
            {
                return false;
            }
            if (!string.Equals(scheme, "http", StringComparison.Ordinal) && !string.Equals(scheme, "https", StringComparison.Ordinal))
            {
                return false;
            }

            if (schemeEnd + 2 >= text.Length || text[schemeEnd + 1] != '/' || text[schemeEnd + 2] != '/')
            {
                return false;
            }

            int index = schemeEnd + 3;
            int hostStart = index;
            if (index < text.Length && text[index] == '[')
            {
                int close = text.IndexOf(']');
                if (close < 0)
                {
                    return false;
                }

                host = text.Substring(index + 1, close - index - 1);
                System.Net.IPAddress literal;
                if (!System.Net.IPAddress.TryParse(host, out literal) || literal.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
                {
                    return false;
                }
                index = close + 1;
            }
            else
            {
                while (index < text.Length && text[index] != ':' && text[index] != '/' && text[index] != '?' && text[index] != '#')
                {
                    index++;
                }

                host = text.Substring(hostStart, index - hostStart);
            }

            if (host.Length == 0 || host.IndexOf('@') >= 0)
            {
                return false;
            }

            port = string.Equals(scheme, "https", StringComparison.Ordinal) ? 443 : 80;
            if (index < text.Length && text[index] == ':')
            {
                index++;
                int portStart = index;
                int value = 0;
                while (index < text.Length && text[index] >= '0' && text[index] <= '9')
                {
                    if (value > (65535 - (text[index] - '0')) / 10)
                    {
                        return false;
                    }
                    value = (value * 10) + (text[index] - '0');
                    index++;
                }

                if (index == portStart || value < 0 || value > 65535)
                {
                    return false;
                }

                port = value;
            }

            if (index < text.Length && text[index] != '/' && text[index] != '?' && text[index] != '#')
            {
                return false;
            }

            int pathStart = index;
            while (index < text.Length && text[index] != '?' && text[index] != '#')
            {
                index++;
            }

            path = index == pathStart ? "/" : text.Substring(pathStart, index - pathStart);
            path = NormalizePath(path);
            if (index < text.Length && text[index] == '?')
            {
                index++;
                int queryStart = index;
                while (index < text.Length && text[index] != '#')
                {
                    index++;
                }

                query = text.Substring(queryStart, index - queryStart);
            }

            if (index < text.Length && text[index] == '#')
            {
                fragment = text.Substring(index + 1);
            }

            absolute = true;
            return true;
        }

        private static string NormalizePath(string path)
        {
            if (path.IndexOf("/.") < 0)
            {
                return path;
            }

            string[] parts = path.Split('/');
            string[] remaining = new string[parts.Length];
            int count = 0;
            for (int i = 1; i < parts.Length; i++)
            {
                string part = parts[i];
                if (string.Equals(part, "..", StringComparison.Ordinal))
                {
                    if (count > 0)
                    {
                        count--;
                    }
                    if (i == parts.Length - 1)
                    {
                        remaining[count++] = "";
                    }
                }
                else if (string.Equals(part, ".", StringComparison.Ordinal))
                {
                    if (i == parts.Length - 1)
                    {
                        remaining[count++] = "";
                    }
                }
                else
                {
                    remaining[count++] = part;
                }
            }
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < count; i++)
            {
                builder.Append('/');
                builder.Append(remaining[i]);
            }
            return count == 0 ? "/" : builder.ToString();
        }

        private static bool IsUnreserved(byte b)
        {
            return (b >= (byte)'A' && b <= (byte)'Z')
                || (b >= (byte)'a' && b <= (byte)'z')
                || (b >= (byte)'0' && b <= (byte)'9')
                || b == (byte)'-' || b == (byte)'_' || b == (byte)'.' || b == (byte)'~';
        }

        private static char Hex(int value) => (char)(value < 10 ? '0' + value : 'A' + (value - 10));

        private static int HexValue(char c)
        {
            if (c >= '0' && c <= '9')
            {
                return c - '0';
            }

            if (c >= 'A' && c <= 'F')
            {
                return c - 'A' + 10;
            }

            if (c >= 'a' && c <= 'f')
            {
                return c - 'a' + 10;
            }

            return -1;
        }
    }

    public class UriFormatException : FormatException
    {
        public UriFormatException() : base("Invalid URI format.")
        {
        }

        public UriFormatException(string message) : base(message)
        {
        }
    }

    public class UriBuilder
    {
        private string _scheme;
        private string _host;
        private int _port;
        private string _path;
        private string _query;

        public UriBuilder()
        {
            _scheme = "http";
            _host = "localhost";
            _port = 80;
            _path = "/";
            _query = "";
        }

        public UriBuilder(Uri uri)
        {
            if (uri == null)
            {
                throw new ArgumentNullException("uri");
            }

            _scheme = uri.Scheme;
            _host = uri.Host;
            _port = uri.Port;
            _path = uri.AbsolutePath;
            _query = uri.Query.Length > 0 ? uri.Query.Substring(1) : "";
        }

        public string Scheme
        {
            get => _scheme;
            set => _scheme = value;
        }

        public string Host
        {
            get => _host;
            set => _host = value;
        }

        public int Port
        {
            get => _port;
            set => _port = value;
        }

        public string Path
        {
            get => _path;
            set => _path = value;
        }

        public string Query
        {
            get => _query.Length == 0 ? "" : "?" + _query;
            set
            {
                if (value == null || value.Length == 0)
                {
                    _query = "";
                }
                else
                {
                    _query = value[0] == '?' ? value.Substring(1) : value;
                }
            }
        }

        public Uri Uri => new Uri(ToString());

        public override string ToString()
        {
            string host = _host;
            if (host.IndexOf(':') >= 0 && !host.StartsWith("["))
            {
                host = "[" + host + "]";
            }

            string text = _scheme + "://" + host + ":" + _port + (_path.Length == 0 ? "/" : _path);
            if (_query.Length > 0)
            {
                text = text + "?" + _query;
            }

            return text;
        }
    }
}
