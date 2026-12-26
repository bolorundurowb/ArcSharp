namespace System
{
    internal static class NativeMath
    {
        internal static double Unary(int op, double value) => 0;

        internal static double Binary(int op, double left, double right) => 0;

        internal static double Round(double value, int digits, int mode) => 0;

        internal static long Entropy64() => 1;

        internal static int Int32Status(string s, out int value)
        {
            value = 0;
            return 0;
        }

        internal static int Int64Status(string s, out long value)
        {
            value = 0;
            return 0;
        }

        internal static int UInt32Status(string s, out uint value)
        {
            value = 0;
            return 0;
        }

        internal static int UInt64Status(string s, out ulong value)
        {
            value = 0;
            return 0;
        }

        internal static int Int16Status(string s, out short value)
        {
            value = 0;
            return 0;
        }

        internal static int UInt16Status(string s, out ushort value)
        {
            value = 0;
            return 0;
        }

        internal static int ByteStatus(string s, out byte value)
        {
            value = 0;
            return 0;
        }

        internal static int SByteStatus(string s, out sbyte value)
        {
            value = 0;
            return 0;
        }

        internal static bool Boolean(string s, out bool value)
        {
            value = false;
            return false;
        }

        internal static bool Single(string s, out float value)
        {
            value = 0;
            return false;
        }

        internal static bool Double(string s, out double value)
        {
            value = 0;
            return false;
        }

        internal static int DecimalStatus(string s, out decimal value)
        {
            value = 0;
            return 0;
        }

        internal static decimal DecimalRound(decimal value, int digits, int mode) => value;

        internal static decimal DecimalTruncate(decimal value) => value;

        internal static decimal DecimalFloor(decimal value) => value;

        internal static decimal DecimalCeiling(decimal value) => value;
    }
}
