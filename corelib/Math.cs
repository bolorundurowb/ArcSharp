namespace System
{
    public static class Math
    {
        public const double E = 2.7182818284590451;
        public const double PI = 3.1415926535897931;
        public const double Tau = 6.2831853071795862;

        public static sbyte Abs(sbyte value)
        {
            if (value == -128)
            {
                throw new OverflowException();
            }

            return value < 0 ? (sbyte)-value : value;
        }

        public static short Abs(short value)
        {
            if (value == -32768)
            {
                throw new OverflowException();
            }

            return value < 0 ? (short)-value : value;
        }

        public static int Abs(int value)
        {
            if (value == -2147483648)
            {
                throw new OverflowException();
            }

            return value < 0 ? -value : value;
        }

        public static long Abs(long value)
        {
            if (value == -9223372036854775808L)
            {
                throw new OverflowException();
            }

            return value < 0 ? -value : value;
        }

        public static float Abs(float value) => (float)NativeMath.Unary(1, value);

        public static double Abs(double value) => NativeMath.Unary(1, value);

        public static decimal Abs(decimal value) => value < 0 ? -value : value;

        public static int Sign(sbyte value) => value < 0 ? -1 : value > 0 ? 1 : 0;

        public static int Sign(short value) => value < 0 ? -1 : value > 0 ? 1 : 0;

        public static int Sign(int value) => value < 0 ? -1 : value > 0 ? 1 : 0;

        public static int Sign(long value) => value < 0 ? -1 : value > 0 ? 1 : 0;

        public static int Sign(float value)
        {
            if ((value != 0 && !(value < 0) && !(value > 0)))
            {
                throw new ArithmeticException("Function does not accept floating point Not-a-Number values.");
            }

            return value < 0 ? -1 : value > 0 ? 1 : 0;
        }

        public static int Sign(double value)
        {
            if ((value != 0 && !(value < 0) && !(value > 0)))
            {
                throw new ArithmeticException("Function does not accept floating point Not-a-Number values.");
            }

            return value < 0 ? -1 : value > 0 ? 1 : 0;
        }

        public static int Sign(decimal value) => value < 0 ? -1 : value > 0 ? 1 : 0;

        public static byte Min(byte val1, byte val2) => val1 < val2 ? val1 : val2;
        public static sbyte Min(sbyte val1, sbyte val2) => val1 < val2 ? val1 : val2;
        public static short Min(short val1, short val2) => val1 < val2 ? val1 : val2;
        public static ushort Min(ushort val1, ushort val2) => val1 < val2 ? val1 : val2;
        public static int Min(int val1, int val2) => val1 < val2 ? val1 : val2;
        public static uint Min(uint val1, uint val2) => val1 < val2 ? val1 : val2;
        public static long Min(long val1, long val2) => val1 < val2 ? val1 : val2;
        public static ulong Min(ulong val1, ulong val2) => val1 < val2 ? val1 : val2;
        public static decimal Min(decimal val1, decimal val2) => val1 < val2 ? val1 : val2;

        public static float Min(float val1, float val2)
        {
            if (IsNaN(val1) || IsNaN(val2))
            {
                return IsNaN(val1) ? val1 : val2;
            }

            if (val1 < val2)
            {
                return val1;
            }

            if (val2 < val1)
            {
                return val2;
            }

            return IsNegative(val1) ? val1 : val2;
        }

        public static double Min(double val1, double val2)
        {
            if (IsNaN(val1) || IsNaN(val2))
            {
                return IsNaN(val1) ? val1 : val2;
            }

            if (val1 < val2)
            {
                return val1;
            }

            if (val2 < val1)
            {
                return val2;
            }

            return IsNegative(val1) ? val1 : val2;
        }

        public static byte Max(byte val1, byte val2) => val1 > val2 ? val1 : val2;
        public static sbyte Max(sbyte val1, sbyte val2) => val1 > val2 ? val1 : val2;
        public static short Max(short val1, short val2) => val1 > val2 ? val1 : val2;
        public static ushort Max(ushort val1, ushort val2) => val1 > val2 ? val1 : val2;
        public static int Max(int val1, int val2) => val1 > val2 ? val1 : val2;
        public static uint Max(uint val1, uint val2) => val1 > val2 ? val1 : val2;
        public static long Max(long val1, long val2) => val1 > val2 ? val1 : val2;
        public static ulong Max(ulong val1, ulong val2) => val1 > val2 ? val1 : val2;
        public static decimal Max(decimal val1, decimal val2) => val1 > val2 ? val1 : val2;

        public static float Max(float val1, float val2)
        {
            if (IsNaN(val1) || IsNaN(val2))
            {
                return IsNaN(val1) ? val1 : val2;
            }

            if (val1 > val2)
            {
                return val1;
            }

            if (val2 > val1)
            {
                return val2;
            }

            return IsNegative(val1) ? val2 : val1;
        }

        public static double Max(double val1, double val2)
        {
            if (IsNaN(val1) || IsNaN(val2))
            {
                return IsNaN(val1) ? val1 : val2;
            }

            if (val1 > val2)
            {
                return val1;
            }

            if (val2 > val1)
            {
                return val2;
            }

            return IsNegative(val1) ? val2 : val1;
        }

        private static bool IsNaN(float value) => value != 0 && !(value < 0) && !(value > 0);

        private static bool IsNaN(double value) => value != 0 && !(value < 0) && !(value > 0);

        private static bool IsNegative(float value) => value < 0 || (value == 0 && 1.0f / value < 0);

        private static bool IsNegative(double value) => value < 0 || (value == 0 && 1.0 / value < 0);

        public static byte Clamp(byte value, byte min, byte max)
        {
            if (min > max)
            {
                throw new ArgumentException("min cannot be greater than max.");
            }

            return value < min ? min : value > max ? max : value;
        }

        public static int Clamp(int value, int min, int max)
        {
            if (min > max)
            {
                throw new ArgumentException("min cannot be greater than max.");
            }

            return value < min ? min : value > max ? max : value;
        }

        public static long Clamp(long value, long min, long max)
        {
            if (min > max)
            {
                throw new ArgumentException("min cannot be greater than max.");
            }

            return value < min ? min : value > max ? max : value;
        }

        public static double Clamp(double value, double min, double max)
        {
            if (min > max)
            {
                throw new ArgumentException("min cannot be greater than max.");
            }

            return value < min ? min : value > max ? max : value;
        }

        public static float Clamp(float value, float min, float max)
        {
            if (min > max)
            {
                throw new ArgumentException("min cannot be greater than max.");
            }

            return value < min ? min : value > max ? max : value;
        }

        public static decimal Clamp(decimal value, decimal min, decimal max)
        {
            if (min > max)
            {
                throw new ArgumentException("min cannot be greater than max.");
            }

            return value < min ? min : value > max ? max : value;
        }

        public static double Pow(double x, double y) => NativeMath.Binary(1, x, y);
        public static double Sqrt(double d) => NativeMath.Unary(2, d);
        public static double Cbrt(double d) => NativeMath.Unary(3, d);
        public static double Exp(double d) => NativeMath.Unary(4, d);
        public static double Log(double d) => NativeMath.Unary(5, d);
        public static double Log10(double d) => NativeMath.Unary(6, d);
        public static double Log2(double d) => NativeMath.Unary(7, d);
        public static double Sin(double a) => NativeMath.Unary(8, a);
        public static double Cos(double d) => NativeMath.Unary(9, d);
        public static double Tan(double a) => NativeMath.Unary(10, a);
        public static double Asin(double d) => NativeMath.Unary(11, d);
        public static double Acos(double d) => NativeMath.Unary(12, d);
        public static double Atan(double d) => NativeMath.Unary(13, d);
        public static double Atan2(double y, double x) => NativeMath.Binary(2, y, x);
        public static double Sinh(double value) => NativeMath.Unary(14, value);
        public static double Cosh(double value) => NativeMath.Unary(15, value);
        public static double Tanh(double value) => NativeMath.Unary(16, value);
        public static double Floor(double d) => NativeMath.Unary(17, d);
        public static double Ceiling(double a) => NativeMath.Unary(18, a);
        public static double Truncate(double d) => NativeMath.Unary(19, d);
        public static double IEEERemainder(double x, double y) => NativeMath.Binary(3, x, y);
        public static double CopySign(double x, double y) => NativeMath.Binary(4, x, y);

        public static double Round(double a) => NativeMath.Round(a, 0, 0);
        public static double Round(double value, int digits) => NativeMath.Round(value, digits, 0);
        public static double Round(double value, MidpointRounding mode) => NativeMath.Round(value, 0, (int)mode);
        public static double Round(double value, int digits, MidpointRounding mode) => NativeMath.Round(value, digits, (int)mode);

        public static decimal Round(decimal d) => NativeMath.DecimalRound(d, 0, 0);
        public static decimal Round(decimal d, int decimals) => NativeMath.DecimalRound(d, decimals, 0);
        public static decimal Round(decimal d, MidpointRounding mode) => NativeMath.DecimalRound(d, 0, (int)mode);
        public static decimal Round(decimal d, int decimals, MidpointRounding mode) => NativeMath.DecimalRound(d, decimals, (int)mode);
        public static decimal Truncate(decimal d) => NativeMath.DecimalTruncate(d);
        public static decimal Floor(decimal d) => NativeMath.DecimalFloor(d);
        public static decimal Ceiling(decimal d) => NativeMath.DecimalCeiling(d);

        public static double Log(double a, double newBase) => Log(a) / Log(newBase);

        public static int DivRem(int a, int b, out int result)
        {
            result = a % b;
            return a / b;
        }

        public static long DivRem(long a, long b, out long result)
        {
            result = a % b;
            return a / b;
        }
    }

    public static class MathF
    {
        public const float E = 2.7182817f;
        public const float PI = 3.1415927f;
        public const float Tau = 6.2831855f;

        public static float Abs(float x) => Math.Abs(x);
        public static float Min(float x, float y) => Math.Min(x, y);
        public static float Max(float x, float y) => Math.Max(x, y);
        public static float Clamp(float value, float min, float max) => Math.Clamp(value, min, max);
        public static float Pow(float x, float y) => (float)Math.Pow(x, y);
        public static float Sqrt(float x) => (float)Math.Sqrt(x);
        public static float Cbrt(float x) => (float)Math.Cbrt(x);
        public static float Exp(float x) => (float)Math.Exp(x);
        public static float Log(float x) => (float)Math.Log(x);
        public static float Log10(float x) => (float)Math.Log10(x);
        public static float Log2(float x) => (float)Math.Log2(x);
        public static float Sin(float x) => (float)Math.Sin(x);
        public static float Cos(float x) => (float)Math.Cos(x);
        public static float Tan(float x) => (float)Math.Tan(x);
        public static float Asin(float x) => (float)Math.Asin(x);
        public static float Acos(float x) => (float)Math.Acos(x);
        public static float Atan(float x) => (float)Math.Atan(x);
        public static float Atan2(float y, float x) => (float)Math.Atan2(y, x);
        public static float Sinh(float x) => (float)Math.Sinh(x);
        public static float Cosh(float x) => (float)Math.Cosh(x);
        public static float Tanh(float x) => (float)Math.Tanh(x);
        public static float Floor(float x) => (float)Math.Floor(x);
        public static float Ceiling(float x) => (float)Math.Ceiling(x);
        public static float Truncate(float x) => (float)Math.Truncate(x);
        public static float Round(float x) => (float)Math.Round(x);
        public static float Round(float x, int digits) => (float)Math.Round(x, digits);
        public static float Round(float x, MidpointRounding mode) => (float)Math.Round(x, mode);
        public static float IEEERemainder(float x, float y) => (float)Math.IEEERemainder(x, y);
        public static float CopySign(float x, float y) => (float)Math.CopySign(x, y);
        public static int Sign(float x) => Math.Sign(x);
    }
}
