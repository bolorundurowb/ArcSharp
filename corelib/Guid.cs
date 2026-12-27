namespace System
{
    public struct Guid
    {
        private readonly ulong _a;
        private readonly ulong _b;

        public static Guid Empty => default;

        public Guid(byte[] b)
        {
            if (b == null)
            {
                throw new ArgumentNullException("b");
            }

            if (b.Length != 16)
            {
                throw new ArgumentException("Byte array for Guid must be exactly 16 bytes long.");
            }

            _a = ReadUInt64(b, 0);
            _b = ReadUInt64(b, 8);
        }

        public Guid(int a, short b, short c, byte d, byte e, byte f, byte g, byte h, byte i, byte j, byte k)
        {
            _a = (uint)a | ((ulong)(ushort)b << 32) | ((ulong)(ushort)c << 48);
            _b = d | ((ulong)e << 8) | ((ulong)f << 16) | ((ulong)g << 24)
                | ((ulong)h << 32) | ((ulong)i << 40) | ((ulong)j << 48) | ((ulong)k << 56);
        }

        public static Guid NewGuid()
        {
            ulong first = (ulong)NativeMath.Entropy64();
            ulong second = (ulong)NativeMath.Entropy64();
            first = (first & 0xFFFFFFFFFFFF0FFFUL) | 0x0000000000004000UL;
            second = (second & 0x3FFFFFFFFFFFFFFFUL) | 0x8000000000000000UL;
            return new Guid(first, second);
        }

        public static Guid Parse(string input)
        {
            if (!TryParse(input, out Guid value))
            {
                throw new FormatException("Guid should contain 32 digits with 4 dashes (xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx).");
            }

            return value;
        }

        public static bool TryParse(string input, out Guid result)
        {
            result = default;
            if (input == null)
            {
                return false;
            }

            string text = input.Trim();
            if (text.Length == 38 && (text[0] == '{' || text[0] == '(') && (text[37] == '}' || text[37] == ')'))
            {
                text = text.Substring(1, 36);
            }

            byte[] bytes = new byte[16];
            if (text.Length == 36)
            {
                if (text[8] != '-' || text[13] != '-' || text[18] != '-' || text[23] != '-')
                {
                    return false;
                }

                if (!ReadHex(text, 0, 4, bytes, 0) || !ReadHex(text, 9, 2, bytes, 4)
                    || !ReadHex(text, 14, 2, bytes, 6) || !ReadHex(text, 19, 2, bytes, 8)
                    || !ReadHex(text, 24, 6, bytes, 10))
                {
                    return false;
                }
            }
            else if (text.Length == 32)
            {
                if (!ReadHex(text, 0, 16, bytes, 0))
                {
                    return false;
                }
            }
            else
            {
                return false;
            }

            result = new Guid(bytes);
            return true;
        }

        public byte[] ToByteArray()
        {
            var bytes = new byte[16];
            WriteUInt64(bytes, 0, _a);
            WriteUInt64(bytes, 8, _b);
            return bytes;
        }

        public override string ToString() => ToString("D");

        public string ToString(string format)
        {
            string text = format;
            if (text == null || text.Length == 0)
            {
                text = "D";
            }

            char kind = text[0];
            if (kind >= 'a' && kind <= 'z')
            {
                kind = (char)(kind - 'a' + 'A');
            }

            if (text.Length != 1 || (kind != 'D' && kind != 'N' && kind != 'B' && kind != 'P'))
            {
                throw new FormatException("Format string can be only \"D\", \"N\", \"B\" or \"P\".");
            }

            byte[] bytes = ToByteArray();
            string hex = ToHex(bytes);
            string dashed = hex.Substring(0, 8) + "-" + hex.Substring(8, 4) + "-" + hex.Substring(12, 4)
                + "-" + hex.Substring(16, 4) + "-" + hex.Substring(20, 12);
            if (kind == 'N')
            {
                return hex;
            }

            if (kind == 'B')
            {
                return "{" + dashed + "}";
            }

            if (kind == 'P')
            {
                return "(" + dashed + ")";
            }

            return dashed;
        }

        public bool Equals(Guid other) => _a == other._a && _b == other._b;

        public override bool Equals(object obj) => obj is Guid other && Equals(other);

        public override int GetHashCode() => (int)_a ^ (int)(_a >> 32) ^ (int)_b ^ (int)(_b >> 32);

        public static bool operator ==(Guid left, Guid right) => left.Equals(right);

        public static bool operator !=(Guid left, Guid right) => !left.Equals(right);

        private Guid(ulong a, ulong b)
        {
            _a = a;
            _b = b;
        }

        private static ulong ReadUInt64(byte[] bytes, int offset)
        {
            ulong value = 0;
            for (int i = 0; i < 8; i++)
            {
                value |= (ulong)bytes[offset + i] << (8 * i);
            }

            return value;
        }

        private static void WriteUInt64(byte[] bytes, int offset, ulong value)
        {
            for (int i = 0; i < 8; i++)
            {
                bytes[offset + i] = (byte)(value >> (8 * i));
            }
        }

        private static bool ReadHex(string text, int start, int count, byte[] bytes, int byteOffset)
        {
            for (int i = 0; i < count; i++)
            {
                int hi = Hex(text[start + i * 2]);
                int lo = Hex(text[start + i * 2 + 1]);
                if (hi < 0 || lo < 0)
                {
                    return false;
                }

                bytes[byteOffset + i] = (byte)((hi << 4) | lo);
            }

            return true;
        }

        private static int Hex(char c)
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

        private static string ToHex(byte[] bytes)
        {
            const string digits = "0123456789abcdef";
            var builder = new System.Text.StringBuilder();
            for (int i = 0; i < bytes.Length; i++)
            {
                builder.Append(digits[bytes[i] >> 4]);
                builder.Append(digits[bytes[i] & 15]);
            }

            return builder.ToString();
        }
    }
}
