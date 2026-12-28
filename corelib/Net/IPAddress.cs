using System.Net.Sockets;
using System.Text;

namespace System.Net
{
#pragma warning disable ARC3100
    public class IPAddress
    {
        private readonly byte[] _bytes;
        private long _scopeId;

        public static readonly IPAddress Any = new IPAddress(0);
        public static readonly IPAddress Loopback = new IPAddress(0x0100007F);
        public static readonly IPAddress Broadcast = new IPAddress(0xFFFFFFFFL);
        public static readonly IPAddress None = Broadcast;
        public static readonly IPAddress IPv6Any = new IPAddress(new byte[16]);
        public static readonly IPAddress IPv6Loopback = new IPAddress(LoopbackV6());
        public static readonly IPAddress IPv6None = IPv6Any;

        public IPAddress(long newAddress)
        {
            if (newAddress < 0 || newAddress > 0x00000000FFFFFFFFL)
            {
                throw new ArgumentOutOfRangeException("newAddress");
            }

            _bytes = new byte[4];
            _bytes[0] = (byte)newAddress;
            _bytes[1] = (byte)(newAddress >> 8);
            _bytes[2] = (byte)(newAddress >> 16);
            _bytes[3] = (byte)(newAddress >> 24);
        }

        public IPAddress(byte[] address)
            : this(address, 0)
        {
        }

        public IPAddress(byte[] address, long scopeid)
        {
            if (address == null)
            {
                throw new ArgumentNullException("address");
            }

            if (address.Length != 4 && address.Length != 16)
            {
                throw new ArgumentException("An invalid IP address was specified.");
            }

            _bytes = new byte[address.Length];
            for (int i = 0; i < address.Length; i++)
            {
                _bytes[i] = address[i];
            }

            if (scopeid < 0)
            {
                throw new ArgumentOutOfRangeException("scopeid");
            }

            _scopeId = address.Length == 16 ? scopeid : 0;
        }

        public AddressFamily AddressFamily => _bytes.Length == 16 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork;

        public long ScopeId
        {
            get
            {
                if (_bytes.Length != 16)
                {
                    throw new SocketException((int)SocketError.OperationNotSupported);
                }

                return _scopeId;
            }
            set
            {
                if (_bytes.Length != 16)
                {
                    throw new SocketException((int)SocketError.OperationNotSupported);
                }

                if (value < 0)
                {
                    throw new ArgumentOutOfRangeException("value");
                }

                _scopeId = value;
            }
        }

        public bool IsIPv4MappedToIPv6
        {
            get
            {
                if (_bytes.Length != 16)
                {
                    return false;
                }

                for (int i = 0; i < 10; i++)
                {
                    if (_bytes[i] != 0)
                    {
                        return false;
                    }
                }

                return _bytes[10] == 0xFF && _bytes[11] == 0xFF;
            }
        }

        public byte[] GetAddressBytes()
        {
            byte[] copy = new byte[_bytes.Length];
            for (int i = 0; i < _bytes.Length; i++)
            {
                copy[i] = _bytes[i];
            }

            return copy;
        }

        public IPAddress MapToIPv4()
        {
            if (_bytes.Length == 4)
            {
                return this;
            }

            byte[] mapped = new byte[4];
            mapped[0] = _bytes[12];
            mapped[1] = _bytes[13];
            mapped[2] = _bytes[14];
            mapped[3] = _bytes[15];
            return new IPAddress(mapped);
        }

        public IPAddress MapToIPv6()
        {
            if (_bytes.Length == 16)
            {
                return this;
            }

            byte[] mapped = new byte[16];
            mapped[10] = 0xFF;
            mapped[11] = 0xFF;
            mapped[12] = _bytes[0];
            mapped[13] = _bytes[1];
            mapped[14] = _bytes[2];
            mapped[15] = _bytes[3];
            return new IPAddress(mapped);
        }

        public static bool IsLoopback(IPAddress address)
        {
            if (address == null)
            {
                throw new ArgumentNullException("address");
            }

            if (address._bytes.Length == 4)
            {
                return address._bytes[0] == 127;
            }

            for (int i = 0; i < 15; i++)
            {
                if (address._bytes[i] != 0)
                {
                    return false;
                }
            }

            return address._bytes[15] == 1;
        }

        public static IPAddress Parse(string ipString)
        {
            if (!TryParse(ipString, out IPAddress address))
            {
                throw new FormatException("An invalid IP address was specified.");
            }

            return address;
        }

        public static bool TryParse(string ipString, out IPAddress address)
        {
            address = null;
            if (ipString == null)
            {
                return false;
            }

            if (TryParseIPv4(ipString, out address))
            {
                return true;
            }

            return TryParseIPv6(ipString, out address);
        }

        public override string ToString()
        {
            if (_bytes.Length == 4)
            {
                return _bytes[0] + "." + _bytes[1] + "." + _bytes[2] + "." + _bytes[3];
            }

            return FormatIPv6();
        }

        public override bool Equals(object comparand)
        {
            IPAddress other = comparand as IPAddress;
            if (other == null || other._bytes.Length != _bytes.Length || other._scopeId != _scopeId)
            {
                return false;
            }

            for (int i = 0; i < _bytes.Length; i++)
            {
                if (other._bytes[i] != _bytes[i])
                {
                    return false;
                }
            }

            return true;
        }

        public override int GetHashCode()
        {
            int hash = (int)_scopeId;
            for (int i = 0; i < _bytes.Length; i++)
            {
                hash = (hash * 33) + _bytes[i];
            }

            return hash;
        }

        private static byte[] LoopbackV6()
        {
            byte[] bytes = new byte[16];
            bytes[15] = 1;
            return bytes;
        }

        private static bool TryParseIPv4(string text, out IPAddress address)
        {
            address = null;
            int[] parts = new int[4];
            int part = 0;
            int value = 0;
            int digits = 0;
            for (int i = 0; i <= text.Length; i++)
            {
                if (i == text.Length || text[i] == '.')
                {
                    if (digits == 0 || part >= 4)
                    {
                        return false;
                    }

                    parts[part++] = value;
                    value = 0;
                    digits = 0;
                    continue;
                }

                char c = text[i];
                if (c < '0' || c > '9')
                {
                    return false;
                }

                if (digits > 0 && value == 0)
                {
                    return false;
                }

                value = (value * 10) + (c - '0');
                digits++;
                if (value > 255 || digits > 3)
                {
                    return false;
                }
            }

            if (part != 4)
            {
                return false;
            }

            byte[] parsed = new byte[4];
            parsed[0] = (byte)parts[0];
            parsed[1] = (byte)parts[1];
            parsed[2] = (byte)parts[2];
            parsed[3] = (byte)parts[3];
            address = new IPAddress(parsed);
            return true;
        }

        private static bool TryParseIPv6(string text, out IPAddress address)
        {
            address = null;
            long scope = 0;
            int percent = text.IndexOf('%');
            string body = text;
            if (percent >= 0)
            {
                body = text.Substring(0, percent);
                string scopeText = text.Substring(percent + 1);
                if (scopeText.Length == 0 || !TryParseScope(scopeText, out scope))
                {
                    return false;
                }
            }

            int[] groups = new int[8];
            int filled = 0;
            int compress = -1;
            int i = 0;
            if (body.Length >= 2 && body[0] == ':' && body[1] == ':')
            {
                compress = 0;
                i = 2;
                if (i == body.Length)
                {
                    address = new IPAddress(new byte[16], scope);
                    return true;
                }
            }
            else if (body.Length > 0 && body[0] == ':')
            {
                return false;
            }

            while (i < body.Length)
            {
                if (filled >= 8)
                {
                    return false;
                }

                if (body[i] == ':')
                {
                    return false;
                }

                int value = 0;
                int digits = 0;
                while (i < body.Length && body[i] != ':')
                {
                    int hex = HexValue(body[i]);
                    if (hex < 0 || digits >= 4)
                    {
                        return false;
                    }

                    value = (value << 4) + hex;
                    digits++;
                    i++;
                }

                if (digits == 0)
                {
                    return false;
                }

                groups[filled++] = value;
                if (i == body.Length)
                {
                    break;
                }

                i++;
                if (i < body.Length && body[i] == ':')
                {
                    if (compress >= 0)
                    {
                        return false;
                    }

                    compress = filled;
                    i++;
                    if (i == body.Length)
                    {
                        break;
                    }
                }
                else if (i == body.Length)
                {
                    return false;
                }
            }

            if (compress < 0 && filled != 8)
            {
                return false;
            }

            if (compress >= 0 && filled >= 8)
            {
                return false;
            }

            int[] expanded = new int[8];
            if (compress < 0)
            {
                for (int g = 0; g < 8; g++)
                {
                    expanded[g] = groups[g];
                }
            }
            else
            {
                int tail = filled - compress;
                for (int g = 0; g < compress; g++)
                {
                    expanded[g] = groups[g];
                }

                for (int g = 0; g < tail; g++)
                {
                    expanded[8 - tail + g] = groups[compress + g];
                }
            }

            byte[] bytes = new byte[16];
            for (int g = 0; g < 8; g++)
            {
                bytes[g * 2] = (byte)(expanded[g] >> 8);
                bytes[(g * 2) + 1] = (byte)expanded[g];
            }

            address = new IPAddress(bytes, scope);
            return true;
        }

        private static bool TryParseScope(string text, out long scope)
        {
            scope = 0;
            if (text.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c < '0' || c > '9')
                {
                    return false;
                }

                scope = (scope * 10) + (c - '0');
            }

            return true;
        }

        private static int HexValue(char c)
        {
            if (c >= '0' && c <= '9')
            {
                return c - '0';
            }

            if (c >= 'a' && c <= 'f')
            {
                return c - 'a' + 10;
            }

            if (c >= 'A' && c <= 'F')
            {
                return c - 'A' + 10;
            }

            return -1;
        }

        private string FormatIPv6()
        {
            int[] groups = new int[8];
            for (int i = 0; i < 8; i++)
            {
                groups[i] = (_bytes[i * 2] << 8) | _bytes[(i * 2) + 1];
            }

            int bestStart = -1;
            int bestLength = 0;
            int runStart = -1;
            int runLength = 0;
            for (int i = 0; i < 8; i++)
            {
                if (groups[i] == 0)
                {
                    if (runStart < 0)
                    {
                        runStart = i;
                        runLength = 1;
                    }
                    else
                    {
                        runLength++;
                    }

                    if (runLength > bestLength)
                    {
                        bestStart = runStart;
                        bestLength = runLength;
                    }
                }
                else
                {
                    runStart = -1;
                    runLength = 0;
                }
            }

            if (bestLength < 2)
            {
                bestStart = -1;
            }

            var builder = new StringBuilder();
            for (int i = 0; i < 8; i++)
            {
                if (bestStart >= 0 && i == bestStart)
                {
                    builder.Append("::");
                    i += bestLength - 1;
                    continue;
                }

                if (builder.Length > 0)
                {
                    string current = builder.ToString();
                    if (current[current.Length - 1] != ':')
                    {
                        builder.Append(':');
                    }
                }

                builder.Append(ToHex(groups[i]));
            }

            if (_scopeId != 0)
            {
                builder.Append('%');
                builder.Append(_scopeId.ToString());
            }

            return builder.ToString();
        }

        private static string ToHex(int value)
        {
            if (value == 0)
            {
                return "0";
            }

            char[] digits = new char[4];
            int n = 0;
            int remaining = value;
            while (remaining > 0)
            {
                int nibble = remaining & 15;
                digits[n++] = (char)(nibble < 10 ? '0' + nibble : 'a' + (nibble - 10));
                remaining >>= 4;
            }

            string text = "";
            for (int i = n - 1; i >= 0; i--)
            {
                text = text + digits[i];
            }

            return text;
        }
    }
#pragma warning restore ARC3100
}
