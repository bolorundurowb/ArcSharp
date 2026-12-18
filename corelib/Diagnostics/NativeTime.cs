namespace System.Diagnostics
{
    internal static class NativeTime
    {
        internal static long StopwatchTimestamp() => 0;

        internal static long StopwatchFrequency() => 10000000;

        internal static long UtcNowTicks() => 621355968000000000L;
    }
}
