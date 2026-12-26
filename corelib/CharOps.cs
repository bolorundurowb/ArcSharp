namespace System
{
    internal static class CharOps
    {
        internal static bool IsLetter(char c) => (Flags(c) & 1) != 0;

        internal static bool IsDigit(char c) => (Flags(c) & 2) != 0;

        internal static bool IsNumber(char c) => (Flags(c) & 4) != 0;

        internal static bool IsWhiteSpace(char c) => (Flags(c) & 8) != 0;

        internal static bool IsUpper(char c) => (Flags(c) & 16) != 0;

        internal static bool IsLower(char c) => (Flags(c) & 32) != 0;

        internal static bool IsPunctuation(char c) => (Flags(c) & 64) != 0;

        internal static bool IsControl(char c) => (Flags(c) & 128) != 0;

        internal static bool IsLetterOrDigit(char c) => (Flags(c) & 256) != 0;

        internal static bool IsSeparator(char c) => (Flags(c) & 512) != 0;

        internal static bool IsSymbol(char c) => (Flags(c) & 1024) != 0;

        internal static char ToUpperInvariant(char c) => (char)(c + Delta(UnicodeData.UpperDelta, c));

        internal static char ToLowerInvariant(char c) => (char)(c + Delta(UnicodeData.LowerDelta, c));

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
