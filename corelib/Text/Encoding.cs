namespace System.Text
{
    public abstract class Encoding
    {
        public static Encoding UTF8 => new UTF8Encoding(false, false);

        public abstract int GetByteCount(string s);

        public abstract byte[] GetBytes(string s);

        public abstract int GetBytes(string s, int charIndex, int charCount, byte[] bytes, int byteIndex);

        public abstract int GetCharCount(byte[] bytes, int index, int count);

        public virtual string GetString(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException("bytes");
            }

            return GetString(bytes, 0, bytes.Length);
        }

        public abstract string GetString(byte[] bytes, int index, int count);
    }

    public class UTF8Encoding : Encoding
    {
        private readonly bool _emitBom;
        private readonly bool _throwOnInvalidBytes;

        public UTF8Encoding() : this(false, false)
        {
        }

        public UTF8Encoding(bool encoderShouldEmitUTF8Identifier) : this(encoderShouldEmitUTF8Identifier, false)
        {
        }

        public UTF8Encoding(bool encoderShouldEmitUTF8Identifier, bool throwOnInvalidBytes)
        {
            _emitBom = encoderShouldEmitUTF8Identifier;
            _throwOnInvalidBytes = throwOnInvalidBytes;
        }

        internal bool EmitBom => _emitBom;

        internal bool ThrowOnInvalidBytes => _throwOnInvalidBytes;

        public override int GetByteCount(string s)
        {
            if (s == null)
            {
                throw new ArgumentNullException("s");
            }

            return CountBytes(s, 0, s.Length);
        }

        public override byte[] GetBytes(string s)
        {
            if (s == null)
            {
                throw new ArgumentNullException("s");
            }

            int count = CountBytes(s, 0, s.Length);
            byte[] result = new byte[count];
            GetBytes(s, 0, s.Length, result, 0);
            return result;
        }

        public override int GetBytes(string s, int charIndex, int charCount, byte[] bytes, int byteIndex)
        {
            if (s == null)
            {
                throw new ArgumentNullException("s");
            }

            if (bytes == null)
            {
                throw new ArgumentNullException("bytes");
            }

            if (charIndex < 0 || charCount < 0 || charIndex > s.Length - charCount)
            {
                throw new ArgumentOutOfRangeException("charIndex");
            }

            if (byteIndex < 0 || byteIndex > bytes.Length)
            {
                throw new ArgumentOutOfRangeException("byteIndex");
            }

            int needed = CountBytes(s, charIndex, charCount);
            if (needed > bytes.Length - byteIndex)
            {
                throw new ArgumentException("The output byte buffer is too small to contain the encoded data.");
            }

            int pos = byteIndex;
            int end = charIndex + charCount;
            for (int i = charIndex; i < end; i++)
            {
                int c = s[i];
                if (c < 0x80)
                {
                    bytes[pos++] = (byte)c;
                }
                else if (c < 0x800)
                {
                    bytes[pos++] = (byte)(0xC0 | (c >> 6));
                    bytes[pos++] = (byte)(0x80 | (c & 0x3F));
                }
                else if (c >= 0xD800 && c <= 0xDBFF)
                {
                    if (i + 1 < end)
                    {
                        int low = s[i + 1];
                        if (low >= 0xDC00 && low <= 0xDFFF)
                        {
                            i++;
                            int cp = 0x10000 + ((c - 0xD800) << 10) + (low - 0xDC00);
                            bytes[pos++] = (byte)(0xF0 | (cp >> 18));
                            bytes[pos++] = (byte)(0x80 | ((cp >> 12) & 0x3F));
                            bytes[pos++] = (byte)(0x80 | ((cp >> 6) & 0x3F));
                            bytes[pos++] = (byte)(0x80 | (cp & 0x3F));
                            continue;
                        }
                    }

                    if (_throwOnInvalidBytes)
                    {
                        throw new EncoderFallbackException("Unpaired high surrogate in UTF-16 string.");
                    }

                    bytes[pos++] = 0xEF;
                    bytes[pos++] = 0xBF;
                    bytes[pos++] = 0xBD;
                }
                else if (c >= 0xDC00 && c <= 0xDFFF)
                {
                    if (_throwOnInvalidBytes)
                    {
                        throw new EncoderFallbackException("Unpaired low surrogate in UTF-16 string.");
                    }

                    bytes[pos++] = 0xEF;
                    bytes[pos++] = 0xBF;
                    bytes[pos++] = 0xBD;
                }
                else
                {
                    bytes[pos++] = (byte)(0xE0 | (c >> 12));
                    bytes[pos++] = (byte)(0x80 | ((c >> 6) & 0x3F));
                    bytes[pos++] = (byte)(0x80 | (c & 0x3F));
                }
            }

            return pos - byteIndex;
        }

        private int CountBytes(string s, int charIndex, int charCount)
        {
            int total = 0;
            int end = charIndex + charCount;
            for (int i = charIndex; i < end; i++)
            {
                int c = s[i];
                if (c < 0x80)
                {
                    total += 1;
                }
                else if (c < 0x800)
                {
                    total += 2;
                }
                else if (c >= 0xD800 && c <= 0xDBFF)
                {
                    if (i + 1 < end)
                    {
                        int low = s[i + 1];
                        if (low >= 0xDC00 && low <= 0xDFFF)
                        {
                            i++;
                            total += 4;
                            continue;
                        }
                    }

                    if (_throwOnInvalidBytes)
                    {
                        throw new EncoderFallbackException("Unpaired high surrogate in UTF-16 string.");
                    }

                    total += 3;
                }
                else if (c >= 0xDC00 && c <= 0xDFFF)
                {
                    if (_throwOnInvalidBytes)
                    {
                        throw new EncoderFallbackException("Unpaired low surrogate in UTF-16 string.");
                    }

                    total += 3;
                }
                else
                {
                    total += 3;
                }
            }

            return total;
        }

        public override int GetCharCount(byte[] bytes, int index, int count)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException("bytes");
            }

            if (index < 0 || count < 0 || index > bytes.Length - count)
            {
                throw new ArgumentOutOfRangeException("index");
            }

            int chars = 0;
            int i = index;
            int end = index + count;
            while (i < end)
            {
                int cp = DecodeOne(bytes, ref i, end, _throwOnInvalidBytes);
                chars += cp > 0xFFFF ? 2 : 1;
            }

            return chars;
        }

        public override string GetString(byte[] bytes, int index, int count)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException("bytes");
            }

            if (index < 0 || count < 0 || index > bytes.Length - count)
            {
                throw new ArgumentOutOfRangeException("index");
            }

            if (count == 0)
            {
                return "";
            }

            var sb = new StringBuilder();
            int i = index;
            int end = index + count;
            while (i < end)
            {
                int cp = DecodeOne(bytes, ref i, end, _throwOnInvalidBytes);
                if (cp <= 0xFFFF)
                {
                    sb.Append((char)cp);
                }
                else
                {
                    int adj = cp - 0x10000;
                    sb.Append((char)(0xD800 + (adj >> 10)));
                    sb.Append((char)(0xDC00 + (adj & 0x3FF)));
                }
            }

            return sb.ToString();
        }

        internal static int DecodeOne(byte[] bytes, ref int i, int end, bool throwOnInvalid)
        {
            int b0 = bytes[i++];
            if (b0 < 0x80)
            {
                return b0;
            }

            if (b0 >= 0xC2 && b0 <= 0xDF)
            {
                if (i < end)
                {
                    int b1 = bytes[i];
                    if ((b1 & 0xC0) == 0x80)
                    {
                        i++;
                        return ((b0 & 0x1F) << 6) | (b1 & 0x3F);
                    }
                }
            }
            else if (b0 >= 0xE0 && b0 <= 0xEF)
            {
                if (i + 1 < end)
                {
                    int b1 = bytes[i];
                    int b2 = bytes[i + 1];
                    bool validB1 = (b1 & 0xC0) == 0x80
                        && !(b0 == 0xE0 && b1 < 0xA0)
                        && !(b0 == 0xED && b1 >= 0xA0);
                    if (validB1 && (b2 & 0xC0) == 0x80)
                    {
                        i += 2;
                        return ((b0 & 0x0F) << 12) | ((b1 & 0x3F) << 6) | (b2 & 0x3F);
                    }
                }
            }
            else if (b0 >= 0xF0 && b0 <= 0xF4)
            {
                if (i + 2 < end)
                {
                    int b1 = bytes[i];
                    int b2 = bytes[i + 1];
                    int b3 = bytes[i + 2];
                    bool validB1 = (b1 & 0xC0) == 0x80
                        && !(b0 == 0xF0 && b1 < 0x90)
                        && !(b0 == 0xF4 && b1 >= 0x90);
                    if (validB1 && (b2 & 0xC0) == 0x80 && (b3 & 0xC0) == 0x80)
                    {
                        i += 3;
                        return ((b0 & 0x07) << 18) | ((b1 & 0x3F) << 12) | ((b2 & 0x3F) << 6) | (b3 & 0x3F);
                    }
                }
            }

            if (throwOnInvalid)
            {
                throw new DecoderFallbackException("Invalid UTF-8 byte sequence.");
            }

            return 0xFFFD;
        }
    }
}
