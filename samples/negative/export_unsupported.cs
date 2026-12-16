using System.Runtime.InteropServices;

namespace ExportUnsupportedSample;

public static class Exports
{
    [UnmanagedCallersOnly(EntryPoint = "bad_bool")]
    public static bool Bad(bool flag)
    {
        return flag;
    }
}
