using System.Runtime.InteropServices;

namespace ExportUnsupportedSample;

public static class Exports
{
    [UnmanagedCallersOnly(EntryPoint = "arc_library_init")]
    public static void Reserved()
    {
    }

    [UnmanagedCallersOnly(EntryPoint = "bad_bool")]
    public static bool Bad(bool flag)
    {
        return flag;
    }
}
