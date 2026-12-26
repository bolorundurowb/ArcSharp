namespace System.Threading
{
    public static class Interlocked
    {
        public static int Increment(ref int location) => Add(ref location, 1);

        public static int Decrement(ref int location) => Add(ref location, -1);

        public static int Add(ref int location1, int value) => 0;

        public static int Exchange(ref int location1, int value) => 0;

        public static int CompareExchange(ref int location1, int value, int comparand) => 0;

        public static long Increment(ref long location) => Add(ref location, 1L);

        public static long Add(ref long location1, long value) => 0;

        public static long Read(ref long location) => 0;

        public static long Exchange(ref long location1, long value) => 0;

        public static long CompareExchange(ref long location1, long value, long comparand) => 0;

        public static long Decrement(ref long location) => Add(ref location, -1L);
    }
}
