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

        internal static void EnqueueWork(Action action)
        {
        }

        internal static long PendingWorkCount() => 0;

        internal static void Lock()
        {
        }

        internal static void Unlock()
        {
        }

        internal static void Wait()
        {
        }

        internal static long NowMilliseconds() => 0;

        internal static void WaitMilliseconds(long milliseconds)
        {
        }

        internal static void NotifyAll()
        {
        }

        internal static long CurrentThreadId() => 0;
    }
}
