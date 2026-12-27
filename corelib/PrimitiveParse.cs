namespace System
{
    internal static class PrimitiveParse
    {
        public static sbyte ParseSByte(string s)
        {
            sbyte value = 0;
            int status = NativeMath.SByteStatus(s, out value);
            return FinishSigned(status, value, s);
        }

        public static byte ParseByte(string s)
        {
            byte value = 0;
            int status = NativeMath.ByteStatus(s, out value);
            return FinishUnsigned(status, value, s);
        }

        public static short ParseInt16(string s)
        {
            short value = 0;
            int status = NativeMath.Int16Status(s, out value);
            return FinishSigned(status, value, s);
        }

        public static ushort ParseUInt16(string s)
        {
            ushort value = 0;
            int status = NativeMath.UInt16Status(s, out value);
            return FinishUnsigned(status, value, s);
        }

        public static int ParseInt32(string s)
        {
            int value = 0;
            int status = NativeMath.Int32Status(s, out value);
            return FinishSigned(status, value, s);
        }

        public static uint ParseUInt32(string s)
        {
            uint value = 0;
            int status = NativeMath.UInt32Status(s, out value);
            return FinishUnsigned(status, value, s);
        }

        public static long ParseInt64(string s)
        {
            long value = 0;
            int status = NativeMath.Int64Status(s, out value);
            return FinishSigned(status, value, s);
        }

        public static ulong ParseUInt64(string s)
        {
            ulong value = 0;
            int status = NativeMath.UInt64Status(s, out value);
            return FinishUnsigned(status, value, s);
        }

        public static bool ParseBoolean(string s)
        {
            if (s == null)
            {
                throw new ArgumentNullException("s");
            }

            bool value = false;
            if (!NativeMath.Boolean(s, out value))
            {
                throw new FormatException("String '" + s + "' was not recognized as a valid Boolean.");
            }

            return value;
        }

        public static bool TryParseBoolean(string s, out bool result)
        {
            result = false;
            return NativeMath.Boolean(s, out result);
        }

        public static float ParseSingle(string s)
        {
            if (s == null)
            {
                throw new ArgumentNullException("s");
            }

            float value = 0;
            if (!NativeMath.Single(s, out value))
            {
                throw new FormatException("Input string was not in a correct format.");
            }

            return value;
        }

        public static bool TryParseSingle(string s, out float result)
        {
            result = 0;
            return NativeMath.Single(s, out result);
        }

        public static double ParseDouble(string s)
        {
            if (s == null)
            {
                throw new ArgumentNullException("s");
            }

            double value = 0;
            if (!NativeMath.Double(s, out value))
            {
                throw new FormatException("Input string was not in a correct format.");
            }

            return value;
        }

        public static bool TryParseDouble(string s, out double result)
        {
            result = 0;
            return NativeMath.Double(s, out result);
        }

        public static decimal ParseDecimal(string s)
        {
            if (s == null)
            {
                throw new ArgumentNullException("s");
            }

            decimal value = 0;
            int status = NativeMath.DecimalStatus(s, out value);
            if (status == 1)
            {
                return value;
            }

            if (status < 0)
            {
                throw new OverflowException("Value was either too large or too small for a Decimal.");
            }

            throw new FormatException("Input string was not in a correct format.");
        }

        public static bool TryParseDecimal(string s, out decimal result)
        {
            result = 0;
            int status = NativeMath.DecimalStatus(s, out result);
            if (status != 1)
            {
                result = 0;
                return false;
            }

            return true;
        }

        private static T FinishSigned<T>(int status, T value, string s)
        {
            if (s == null)
            {
                throw new ArgumentNullException("s");
            }

            if (status == 1)
            {
                return value;
            }

            if (status < 0)
            {
                throw new OverflowException("Value was either too large or too small for the destination type.");
            }

            throw new FormatException("Input string was not in a correct format.");
        }

        private static T FinishUnsigned<T>(int status, T value, string s)
        {
            return FinishSigned(status, value, s);
        }
    }
}
