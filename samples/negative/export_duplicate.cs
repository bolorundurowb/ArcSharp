using System.Runtime.InteropServices;

namespace ExportDuplicateSample;

public static class Exports
{
    [UnmanagedCallersOnly(EntryPoint = "dup_fn")]
    public static int First(int x)
    {
        return x;
    }

    [UnmanagedCallersOnly(EntryPoint = "dup_fn")]
    public static int Second(int x)
    {
        return x + 1;
    }
}
