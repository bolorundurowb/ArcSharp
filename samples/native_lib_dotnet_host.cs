using System;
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

    private static int Main(string[] args)
    {
        var library = NativeLibrary.Load(args[0]);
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
            || add_accum(12) != 0
            || divide_i32(0, ref result) != 1 || result != -1
            || divide_i32(2, ref result) != 0 || result != 21
            || arc_library_shutdown() != 0)
        {
            return 1;
        }

        Console.WriteLine($"P/Invoke result={result}");
        return 0;
    }
}
