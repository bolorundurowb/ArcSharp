using System.Runtime.InteropServices;

namespace NativeLibSample;

public static class MathOps
{
    private static int _accum;
    private static State _state;

    private struct State
    {
        public Box Value;
    }

    private sealed class Box
    {
        ~Box()
        {
            Console.WriteLine("library state finalised");
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "add_i32")]
    public static int Add(int a, int b)
    {
        return a + b;
    }

    [UnmanagedCallersOnly(EntryPoint = "mix_widths")]
    public static long MixWidths(sbyte a, byte b, short c, ushort d, uint e, ulong f)
    {
        return a + b + c + d + (long)e + (long)f;
    }

    [UnmanagedCallersOnly(EntryPoint = "fma_f64")]
    public static double Fma(float a, double b, double c)
    {
        return a * b + c;
    }

    [UnmanagedCallersOnly(EntryPoint = "add_accum")]
    public static void AddAccum(int delta)
    {
        if (_accum == 0)
        {
            _state.Value = new Box();
        }

        _accum += delta;
    }

    [UnmanagedCallersOnly(EntryPoint = "get_accum")]
    public static int GetAccum()
    {
        return _accum;
    }

    [UnmanagedCallersOnly(EntryPoint = "divide_i32")]
    public static int Divide(int divisor)
    {
        return 42 / divisor;
    }
}
