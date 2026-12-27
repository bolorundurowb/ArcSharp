namespace System
{
    public class Random
    {
        private ulong _s0;
        private ulong _s1;
        private ulong _s2;
        private ulong _s3;
        private int _gate;
        private readonly bool _shared;

        public Random() : this(unchecked((int)NativeMath.Entropy64()))
        {
        }

        public Random(int seed)
        {
            ulong state = (uint)seed;
            _s0 = SplitMix(ref state);
            _s1 = SplitMix(ref state);
            _s2 = SplitMix(ref state);
            _s3 = SplitMix(ref state);
        }

        private Random(bool shared)
        {
            _shared = shared;
            ulong state = (ulong)NativeMath.Entropy64();
            _s0 = SplitMix(ref state);
            _s1 = SplitMix(ref state);
            _s2 = SplitMix(ref state);
            _s3 = SplitMix(ref state);
        }

        public static Random Shared => RandomHolder.Instance;

        public virtual int Next() => Next(2147483647);

        public virtual int Next(int maxValue)
        {
            if (maxValue < 0)
            {
                throw new ArgumentOutOfRangeException("maxValue");
            }

            if (maxValue == 0)
            {
                return 0;
            }

            return (int)NextBounded((uint)maxValue);
        }

        public virtual int Next(int minValue, int maxValue)
        {
            if (minValue > maxValue)
            {
                throw new ArgumentOutOfRangeException("minValue");
            }

            long range = (long)maxValue - minValue;
            if (range <= 1)
            {
                return minValue;
            }

            return minValue + (int)NextBounded((uint)range);
        }

        public virtual long NextInt64() => NextInt64(9223372036854775807L);

        public virtual long NextInt64(long maxValue)
        {
            if (maxValue < 0)
            {
                throw new ArgumentOutOfRangeException("maxValue");
            }

            if (maxValue == 0)
            {
                return 0;
            }

            return (long)NextBounded64((ulong)maxValue);
        }

        public virtual long NextInt64(long minValue, long maxValue)
        {
            if (minValue > maxValue)
            {
                throw new ArgumentOutOfRangeException("minValue");
            }

            ulong range = (ulong)(maxValue - minValue);
            if (range <= 1)
            {
                return minValue;
            }

            return minValue + (long)NextBounded64(range);
        }

        public virtual double NextDouble() => (NextUInt64() >> 11) * (1.0 / 9007199254740992.0);

        public virtual float NextSingle() => (float)NextDouble();

        public virtual void NextBytes(byte[] buffer)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException("buffer");
            }

            int i = 0;
            while (i < buffer.Length)
            {
                ulong bits = NextUInt64();
                for (int b = 0; b < 8 && i < buffer.Length; b++)
                {
                    buffer[i++] = (byte)bits;
                    bits >>= 8;
                }
            }
        }

        private uint NextBounded(uint maxValue)
        {
            uint threshold = (uint)(-(int)maxValue) % maxValue;
            while (true)
            {
                uint value = (uint)NextUInt64();
                if (value >= threshold)
                {
                    return value % maxValue;
                }
            }
        }

        private ulong NextBounded64(ulong maxValue)
        {
            ulong threshold = (0UL - maxValue) % maxValue;
            while (true)
            {
                ulong value = NextUInt64();
                if (value >= threshold)
                {
                    return value % maxValue;
                }
            }
        }

        private ulong NextUInt64()
        {
            if (_shared)
            {
                Enter();
            }

            ulong result = Rotate(_s1 * 5, 7) * 9;
            ulong t = _s1 << 17;
            _s2 ^= _s0;
            _s3 ^= _s1;
            _s1 ^= _s2;
            _s0 ^= _s3;
            _s2 ^= t;
            _s3 = Rotate(_s3, 45);

            if (_shared)
            {
                Leave();
            }

            return result;
        }

        private void Enter()
        {
            while (System.Threading.Interlocked.CompareExchange(ref _gate, 1, 0) != 0)
            {
            }
        }

        private void Leave()
        {
            System.Threading.Interlocked.Exchange(ref _gate, 0);
        }

        private static ulong SplitMix(ref ulong state)
        {
            state += 0x9E3779B97F4A7C15UL;
            ulong z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        private static ulong Rotate(ulong value, int bits) => (value << bits) | (value >> (64 - bits));

        private static class RandomHolder
        {
            internal static readonly Random Instance = new Random(true);
        }
    }
}
