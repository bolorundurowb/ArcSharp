namespace System
{
    public static class Convert
    {
        public static bool ToBoolean(bool value) => value;
        public static bool ToBoolean(int value) => value != 0;
        public static bool ToBoolean(string value) => PrimitiveParse.ParseBoolean(value);

        public static int ToInt32(int value) => value;
        public static int ToInt32(long value)
        {
            if (value < -2147483648L || value > 2147483647L)
            {
                throw new OverflowException();
            }

            return (int)value;
        }

        public static int ToInt32(double value)
        {
            if (double.IsNaN(value) || value < -2147483648.0 || value > 2147483647.0)
            {
                throw new OverflowException();
            }

            return (int)Math.Round(value);
        }

        public static int ToInt32(string value) => PrimitiveParse.ParseInt32(value);
        public static int ToInt32(bool value) => value ? 1 : 0;

        public static long ToInt64(long value) => value;
        public static long ToInt64(int value) => value;
        public static long ToInt64(string value) => PrimitiveParse.ParseInt64(value);

        public static double ToDouble(double value) => value;
        public static double ToDouble(int value) => value;
        public static double ToDouble(float value) => value;
        public static double ToDouble(string value) => PrimitiveParse.ParseDouble(value);

        public static float ToSingle(float value) => value;
        public static float ToSingle(double value) => (float)value;
        public static float ToSingle(string value) => PrimitiveParse.ParseSingle(value);

        public static decimal ToDecimal(decimal value) => value;
        public static decimal ToDecimal(int value) => value;
        public static decimal ToDecimal(string value) => PrimitiveParse.ParseDecimal(value);

        public static string ToString(bool value) => value.ToString();
        public static string ToString(int value) => value.ToString();
        public static string ToString(long value) => value.ToString();
        public static string ToString(double value) => value.ToString();
        public static string ToString(float value) => value.ToString();
        public static string ToString(decimal value) => value.ToString();
        public static string ToString(char value) => value.ToString();
        public static string ToString(string value) => value;

        public static byte ToByte(int value)
        {
            if (value < 0 || value > 255)
            {
                throw new OverflowException();
            }

            return (byte)value;
        }

        public static string ToBase64String(byte[] inArray)
        {
            if (inArray == null)
            {
                throw new ArgumentNullException("inArray");
            }

            return ToBase64String(inArray, 0, inArray.Length);
        }

        public static string ToBase64String(byte[] inArray, int offset, int length)
        {
            if (inArray == null)
            {
                throw new ArgumentNullException("inArray");
            }

            if (offset < 0 || length < 0 || offset > inArray.Length - length)
            {
                throw new ArgumentOutOfRangeException("offset");
            }

            const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
            var builder = new System.Text.StringBuilder();
            int i = offset;
            int end = offset + length;
            while (i < end)
            {
                int remaining = end - i;
                int b0 = inArray[i++];
                int b1 = remaining > 1 ? inArray[i++] : 0;
                int b2 = remaining > 2 ? inArray[i++] : 0;
                int triple = (b0 << 16) | (b1 << 8) | b2;
                builder.Append(alphabet[(triple >> 18) & 63]);
                builder.Append(alphabet[(triple >> 12) & 63]);
                builder.Append(remaining > 1 ? alphabet[(triple >> 6) & 63] : '=');
                builder.Append(remaining > 2 ? alphabet[triple & 63] : '=');
            }

            return builder.ToString();
        }

        public static byte[] FromBase64String(string s)
        {
            if (s == null)
            {
                throw new ArgumentNullException("s");
            }

            // Base64 permits ASCII whitespace between encoded characters.
            string encoded = s;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n')
                {
                    var compact = new System.Text.StringBuilder();
                    for (int j = 0; j < s.Length; j++)
                    {
                        char current = s[j];
                        if (current != ' ' && current != '\t' && current != '\r' && current != '\n')
                        {
                            compact.Append(current);
                        }
                    }

                    encoded = compact.ToString();
                    break;
                }
            }
            int length = encoded.Length;
            if (length == 0)
            {
                return new byte[0];
            }

            if ((length & 3) != 0)
            {
                throw new FormatException("Invalid length for a Base-64 char array or string.");
            }

            int padding = 0;
            if (encoded[length - 1] == '=')
            {
                padding++;
            }

            if (encoded[length - 2] == '=')
            {
                padding++;
            }

            byte[] output = new byte[(length / 4) * 3 - padding];
            int o = 0;
            for (int i = 0; i < length; i += 4)
            {
                int n0 = DecodeBase64(encoded[i]);
                int n1 = DecodeBase64(encoded[i + 1]);
                int n2 = encoded[i + 2] == '=' ? 0 : DecodeBase64(encoded[i + 2]);
                int n3 = encoded[i + 3] == '=' ? 0 : DecodeBase64(encoded[i + 3]);
                bool last = i == length - 4;
                if ((encoded[i + 2] == '=' && (!last || encoded[i + 3] != '='))
                    || (encoded[i + 3] == '=' && !last)
                    || n0 < 0 || n1 < 0 || n2 < 0 || n3 < 0)
                {
                    throw new FormatException("The input is not a valid Base-64 string.");
                }

                int triple = (n0 << 18) | (n1 << 12) | (n2 << 6) | n3;
                if (o < output.Length)
                {
                    output[o++] = (byte)(triple >> 16);
                }

                if (o < output.Length)
                {
                    output[o++] = (byte)(triple >> 8);
                }

                if (o < output.Length)
                {
                    output[o++] = (byte)triple;
                }
            }

            return output;
        }

        private static int DecodeBase64(char ch)
        {
            if (ch >= 'A' && ch <= 'Z')
            {
                return ch - 'A';
            }

            if (ch >= 'a' && ch <= 'z')
            {
                return ch - 'a' + 26;
            }

            if (ch >= '0' && ch <= '9')
            {
                return ch - '0' + 52;
            }

            if (ch == '+')
            {
                return 62;
            }

            if (ch == '/')
            {
                return 63;
            }

            return -1;
        }
    }
}
