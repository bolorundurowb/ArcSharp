namespace System
{
    internal static class CharOps
    {
        internal static bool IsLetter(char c)
        {
            if (c < 128)
            {
                return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
            }

            return (Flags(c) & 1) != 0;
        }

        internal static bool IsDigit(char c)
        {
            if (c < 128)
            {
                return c >= '0' && c <= '9';
            }

            return (Flags(c) & 2) != 0;
        }

        internal static bool IsNumber(char c)
        {
            if (c < 128)
            {
                return c >= '0' && c <= '9';
            }

            return (Flags(c) & 4) != 0;
        }

        internal static bool IsWhiteSpace(char c)
        {
            if (c < 128)
            {
                return c == ' ' || (c >= '\t' && c <= '\r');
            }

            return (Flags(c) & 8) != 0;
        }

        internal static bool IsUpper(char c)
        {
            if (c < 128)
            {
                return c >= 'A' && c <= 'Z';
            }

            return (Flags(c) & 16) != 0;
        }

        internal static bool IsLower(char c)
        {
            if (c < 128)
            {
                return c >= 'a' && c <= 'z';
            }

            return (Flags(c) & 32) != 0;
        }

        internal static bool IsPunctuation(char c)
        {
            if (c < 128)
            {
                return (c >= '!' && c <= '#')
                    || (c >= '%' && c <= '*')
                    || (c >= ',' && c <= '/')
                    || c == ':'
                    || c == ';'
                    || c == '?'
                    || c == '@'
                    || (c >= '[' && c <= ']')
                    || c == '_'
                    || c == '{'
                    || c == '}';
            }

            return (Flags(c) & 64) != 0;
        }

        internal static bool IsControl(char c)
        {
            if (c < 128)
            {
                return c <= 0x1F || c == 0x7F;
            }

            return (Flags(c) & 128) != 0;
        }

        internal static bool IsLetterOrDigit(char c)
        {
            if (c < 128)
            {
                return (c >= 'A' && c <= 'Z')
                    || (c >= 'a' && c <= 'z')
                    || (c >= '0' && c <= '9');
            }

            return (Flags(c) & 256) != 0;
        }

        internal static bool IsSeparator(char c)
        {
            if (c < 128)
            {
                return c == ' ';
            }

            return (Flags(c) & 512) != 0;
        }

        internal static bool IsSymbol(char c)
        {
            if (c < 128)
            {
                return c == '$'
                    || c == '+'
                    || (c >= '<' && c <= '>')
                    || c == '^'
                    || c == '`'
                    || c == '|'
                    || c == '~';
            }

            return (Flags(c) & 1024) != 0;
        }

        internal static char ToUpperInvariant(char c)
        {
            if (c < 128)
            {
                return c >= 'a' && c <= 'z' ? (char)(c - 32) : c;
            }

            return (char)(c + Delta(UnicodeData.UpperDelta, c));
        }

        internal static char ToLowerInvariant(char c)
        {
            if (c < 128)
            {
                return c >= 'A' && c <= 'Z' ? (char)(c + 32) : c;
            }

            return (char)(c + Delta(UnicodeData.LowerDelta, c));
        }

        private static int Flags(char c) => Lookup(UnicodeData.Flags, c);

        private static int Delta(int[] table, char c) => Lookup(table, c);

        private static int Lookup(int[] table, char c)
        {
            int lo = 0;
            int hi = table.Length / 3 - 1;
            int value = c;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                int start = table[mid * 3];
                int end = table[mid * 3 + 1];
                if (value < start)
                {
                    hi = mid - 1;
                }
                else if (value > end)
                {
                    lo = mid + 1;
                }
                else
                {
                    return table[mid * 3 + 2];
                }
            }

            return 0;
        }
    }
}
