using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

internal static class Program
{
    [DllImport("sample", CallingConvention = CallingConvention.Cdecl)]
    private static extern int arc_library_init();

    [DllImport("sample", CallingConvention = CallingConvention.Cdecl)]
    private static extern int arc_library_shutdown();

    [DllImport("sample", CallingConvention = CallingConvention.Cdecl)]
    private static extern int divide_i32(int divisor, ref int result);

    [DllImport("sample", CallingConvention = CallingConvention.Cdecl)]
    private static extern int add_accum(int delta);

    [DllImport("sample", CallingConvention = CallingConvention.Cdecl)]
    private static extern int get_accum(out int result);

    [DllImport("sample", CallingConvention = CallingConvention.Cdecl)]
    private static extern int add_i32(int left, int right, out int result);

    [DllImport("sample", CallingConvention = CallingConvention.Cdecl)]
    private static extern int mix_widths(sbyte a, byte b, short c, ushort d, uint e, ulong f, out long result);

    [DllImport("sample", CallingConvention = CallingConvention.Cdecl)]
    private static extern int fma_f64(float a, double b, double c, out double result);

    private static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Usage: native_lib_dotnet_host <shared library path>");
            return 2;
        }

        var library = NativeLibrary.Load(Path.GetFullPath(args[0]));
        NativeLibrary.SetDllImportResolver(typeof(Program).Assembly, (_, _, _) => library);
        if (NativeLibrary.TryGetExport(library, "arc_library_begin", out _)
            || NativeLibrary.TryGetExport(library, "arc_release", out _)
            || arc_library_init() != 0)
        {
            return 1;
        }

        var otherStatus = 0;
        var otherShutdown = 0;
        var thread = new Thread(() =>
        {
            otherStatus = add_accum(100);
            otherShutdown = arc_library_shutdown();
        });
        thread.Start();
        thread.Join();

        var result = -1;
        if (otherStatus != 4 || otherShutdown != 4
            || add_accum(7) != 0 || add_accum(5) != 0
            || get_accum(out var accum) != 0 || accum != 12
            || divide_i32(0, ref result) != 1 || result != -1
            || divide_i32(2, ref result) != 0 || result != 21
            || add_i32(19, 23, out var sum) != 0 || sum != 42
            || mix_widths(-10, 20, -300, 400, 5000, 60000, out var mixed) != 0 || mixed != 65110
            || fma_f64(2.5f, 4.0, 1.5, out var fma) != 0 || fma != 11.5
            || arc_library_shutdown() != 0)
        {
            return 1;
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"sum={sum} mixed={mixed} fma={fma:F1} acc={accum}"));
        return 0;
    }
}
