using System.Runtime.InteropServices;

namespace NativeLibSdkSample;

public static class MathOps
{
    [UnmanagedCallersOnly(EntryPoint = "sdk_add_i32")]
    public static int Add(int a, int b)
    {
        return a + b;
    }
}
