namespace System.Threading
{
    internal static class NativeParallel
    {
        internal static void Publish(object root)
        {
        }

        internal static void PublishAllRoots()
        {
        }

        internal static int IsShared(object obj) => 0;

        internal static long SharedRetainCount() => 0;

        internal static long SharedReleaseCount() => 0;
    }
}
