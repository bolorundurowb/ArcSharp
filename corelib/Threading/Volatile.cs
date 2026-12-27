namespace System.Threading
{
    public static class Volatile
    {
        public static int Read(ref int location) => 0;

        public static long Read(ref long location) => 0;

        public static void Write(ref int location, int value) {}

        public static void Write(ref long location, long value) {}

        public static T Read<T>(ref T location) where T : class => null;

        public static void Write<T>(ref T location, T value) where T : class {}
    }
}
