using System.Collections.Generic;
using System.Text;

namespace System
{
    internal static class StringOps
    {
        public static string[] SplitChar(string value, char separator) => SplitChars(value, OneChar(separator), 0);

        public static string[] SplitCharOptions(string value, char separator, int options) => SplitChars(value, OneChar(separator), options);

        public static string[] SplitChars(string value, char[] separators) => SplitChars(value, separators, 0);

        public static string[] SplitChars(string value, char[] separators, int options)
        {
            if (value == null)
            {
                throw new NullReferenceException();
            }

            bool whitespace = separators == null || separators.Length == 0;
            var parts = new List<string>();
            int start = 0;
            for (int i = 0; i <= value.Length; i++)
            {
                bool split = i == value.Length || (whitespace ? CharOps.IsWhiteSpace(value[i]) : ContainsChar(separators, value[i]));
                if (!split)
                {
                    continue;
                }

                AddPart(parts, value, start, i - start, options);
                start = i + 1;
            }

            return ToArray(parts);
        }

        public static string[] SplitString(string value, string separator) => SplitString(value, separator, 0);

        public static string[] SplitString(string value, string separator, int options)
        {
            if (separator == null)
            {
                return SplitChars(value, null, options);
            }

            var separators = new string[1];
            separators[0] = separator;
            return SplitStrings(value, separators, options);
        }

        public static string[] SplitStrings(string value, string[] separators, int options)
        {
            if (value == null)
            {
                throw new NullReferenceException();
            }

            if (separators == null || separators.Length == 0)
            {
                return SplitChars(value, null, options);
            }

            var parts = new List<string>();
            int start = 0;
            int i = 0;
            while (i <= value.Length)
            {
                int match = MatchSeparator(value, i, separators);
                if (match < 0)
                {
                    if (i == value.Length)
                    {
                        AddPart(parts, value, start, i - start, options);
                        break;
                    }

                    i++;
                    continue;
                }

                AddPart(parts, value, start, i - start, options);
                i += match == 0 ? 1 : match;
                start = i;
            }

            return ToArray(parts);
        }

        public static string JoinArray(string separator, string[] values)
        {
            if (values == null)
            {
                throw new ArgumentNullException("values");
            }

            return JoinArray(separator, values, 0, values.Length);
        }

        public static string JoinArray(string separator, string[] values, int startIndex, int count)
        {
            if (values == null)
            {
                throw new ArgumentNullException("values");
            }

            if (startIndex < 0 || count < 0 || startIndex > values.Length - count)
            {
                throw new ArgumentOutOfRangeException("startIndex");
            }

            if (count == 0)
            {
                return "";
            }

            string gap = separator ?? "";

            var builder = new StringBuilder();
            for (int i = 0; i < count; i++)
            {
                if (i > 0)
                {
                    builder.Append(gap);
                }

                string item = values[startIndex + i];
                if (item != null)
                {
                    builder.Append(item);
                }
            }

            return builder.ToString();
        }

        public static string TrimStart(string value) => TrimSide(value, null, true, false);

        public static string TrimEnd(string value) => TrimSide(value, null, false, true);

        public static string TrimChars(string value, char[] trimChars) => TrimSide(value, trimChars, true, true);

        public static string TrimStartChars(string value, char[] trimChars) => TrimSide(value, trimChars, true, false);

        public static string TrimEndChars(string value, char[] trimChars) => TrimSide(value, trimChars, false, true);

        public static string ToUpperInvariant(string value)
        {
            if (value == null)
            {
                throw new NullReferenceException();
            }

            var builder = new StringBuilder();
            for (int i = 0; i < value.Length; i++)
            {
                builder.Append(CharOps.ToUpperInvariant(value[i]));
            }

            return builder.ToString();
        }

        public static string ToLowerInvariant(string value)
        {
            if (value == null)
            {
                throw new NullReferenceException();
            }

            var builder = new StringBuilder();
            for (int i = 0; i < value.Length; i++)
            {
                builder.Append(CharOps.ToLowerInvariant(value[i]));
            }

            return builder.ToString();
        }

        public static string PadLeft(string value, int totalWidth) => Pad(value, totalWidth, ' ', true);

        public static string PadLeftChar(string value, int totalWidth, char paddingChar) => Pad(value, totalWidth, paddingChar, true);

        public static string PadRight(string value, int totalWidth) => Pad(value, totalWidth, ' ', false);

        public static string PadRightChar(string value, int totalWidth, char paddingChar) => Pad(value, totalWidth, paddingChar, false);

        public static string Insert(string value, int startIndex, string insertion)
        {
            if (value == null)
            {
                throw new NullReferenceException();
            }

            if (insertion == null)
            {
                throw new ArgumentNullException("value");
            }

            if (startIndex < 0 || startIndex > value.Length)
            {
                throw new ArgumentOutOfRangeException("startIndex");
            }

            return value.Substring(0, startIndex) + insertion + value.Substring(startIndex);
        }

        public static string Remove(string value, int startIndex)
        {
            if (value == null)
            {
                throw new NullReferenceException();
            }

            if (startIndex < 0 || startIndex > value.Length)
            {
                throw new ArgumentOutOfRangeException("startIndex");
            }

            return value.Substring(0, startIndex);
        }

        public static string RemoveCount(string value, int startIndex, int count)
        {
            if (value == null)
            {
                throw new NullReferenceException();
            }

            if (startIndex < 0 || count < 0 || startIndex > value.Length - count)
            {
                throw new ArgumentOutOfRangeException("startIndex");
            }

            return value.Substring(0, startIndex) + value.Substring(startIndex + count);
        }

        public static int LastIndexOfChar(string value, char c)
        {
            if (value == null)
            {
                throw new NullReferenceException();
            }

            for (int i = value.Length - 1; i >= 0; i--)
            {
                if (value[i] == c)
                {
                    return i;
                }
            }

            return -1;
        }

        public static int LastIndexOfString(string value, string other)
        {
            if (value == null)
            {
                throw new NullReferenceException();
            }

            if (other == null)
            {
                throw new ArgumentNullException("value");
            }

            if (other.Length == 0)
            {
                return value.Length;
            }

            for (int i = value.Length - other.Length; i >= 0; i--)
            {
                if (string.Equals(value.Substring(i, other.Length), other))
                {
                    return i;
                }
            }

            return -1;
        }

        public static char[] ToCharArray(string value)
        {
            if (value == null)
            {
                throw new NullReferenceException();
            }

            return ToCharArray(value, 0, value.Length);
        }

        public static char[] ToCharArray(string value, int startIndex, int length)
        {
            if (value == null)
            {
                throw new NullReferenceException();
            }

            if (startIndex < 0 || length < 0 || startIndex > value.Length - length)
            {
                throw new ArgumentOutOfRangeException("startIndex");
            }

            var chars = new char[length];
            for (int i = 0; i < length; i++)
            {
                chars[i] = value[startIndex + i];
            }

            return chars;
        }

        private static char[] OneChar(char separator)
        {
            var separators = new char[1];
            separators[0] = separator;
            return separators;
        }

        private static void AddPart(List<string> parts, string value, int start, int length, int options)
        {
            string part = length == 0 ? "" : value.Substring(start, length);
            if ((options & 2) != 0)
            {
                part = part.Trim();
            }

            if ((options & 1) != 0 && part.Length == 0)
            {
                return;
            }

            parts.Add(part);
        }

        private static string[] ToArray(List<string> parts)
        {
            var result = new string[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                result[i] = parts[i];
            }

            return result;
        }

        private static bool ContainsChar(char[] separators, char c)
        {
            if (separators == null)
            {
                return false;
            }

            for (int i = 0; i < separators.Length; i++)
            {
                if (separators[i] == c)
                {
                    return true;
                }
            }

            return false;
        }

        private static int MatchSeparator(string value, int index, string[] separators)
        {
            if (index >= value.Length)
            {
                return -1;
            }

            for (int i = 0; i < separators.Length; i++)
            {
                string separator = separators[i];
                if (separator == null || separator.Length == 0)
                {
                    continue;
                }

                if (index + separator.Length <= value.Length && string.Equals(value.Substring(index, separator.Length), separator))
                {
                    return separator.Length;
                }
            }

            return -1;
        }

        private static string TrimSide(string value, char[] trimChars, bool start, bool end)
        {
            if (value == null)
            {
                throw new NullReferenceException();
            }

            int first = 0;
            int last = value.Length - 1;
            if (start)
            {
                while (first <= last && ShouldTrim(value[first], trimChars))
                {
                    first++;
                }
            }

            if (end)
            {
                while (last >= first && ShouldTrim(value[last], trimChars))
                {
                    last--;
                }
            }

            return first == 0 && last == value.Length - 1 ? value : value.Substring(first, last - first + 1);
        }

        private static bool ShouldTrim(char c, char[] trimChars)
        {
            if (trimChars == null || trimChars.Length == 0)
            {
                return CharOps.IsWhiteSpace(c);
            }

            return ContainsChar(trimChars, c);
        }

        private static string Pad(string value, int totalWidth, char paddingChar, bool left)
        {
            if (value == null)
            {
                throw new NullReferenceException();
            }

            if (totalWidth < 0)
            {
                throw new ArgumentOutOfRangeException("totalWidth");
            }

            if (value.Length >= totalWidth)
            {
                return value;
            }

            var builder = new StringBuilder();
            int pad = totalWidth - value.Length;
            if (!left)
            {
                builder.Append(value);
            }

            for (int i = 0; i < pad; i++)
            {
                builder.Append(paddingChar);
            }

            if (left)
            {
                builder.Append(value);
            }

            return builder.ToString();
        }
    }
}
