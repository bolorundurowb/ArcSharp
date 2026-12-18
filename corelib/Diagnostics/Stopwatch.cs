namespace System.Diagnostics
{
    public class Stopwatch
    {
        private long _elapsed;
        private long _startTimestamp;
        private bool _isRunning;

        public static long Frequency => NativeTime.StopwatchFrequency();

        public static bool IsHighResolution => true;

        public static long GetTimestamp() => NativeTime.StopwatchTimestamp();

        public static Stopwatch StartNew()
        {
            var sw = new Stopwatch();
            sw.Start();
            return sw;
        }

        public static TimeSpan GetElapsedTime(long startingTimestamp)
        {
            return GetElapsedTime(startingTimestamp, GetTimestamp());
        }

        public static TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
        {
            long delta = endingTimestamp - startingTimestamp;
            return new TimeSpan(RawTicksToTimeSpanTicks(delta));
        }

        public bool IsRunning => _isRunning;

        public void Start()
        {
            if (!_isRunning)
            {
                _startTimestamp = GetTimestamp();
                _isRunning = true;
            }
        }

        public void Stop()
        {
            if (_isRunning)
            {
                long end = GetTimestamp();
                long delta = end - _startTimestamp;
                if (delta > 0)
                {
                    _elapsed = _elapsed + delta;
                }

                _isRunning = false;
            }
        }

        public void Reset()
        {
            _elapsed = 0;
            _startTimestamp = 0;
            _isRunning = false;
        }

        public void Restart()
        {
            _elapsed = 0;
            _startTimestamp = GetTimestamp();
            _isRunning = true;
        }

        public long ElapsedTicks
        {
            get
            {
                long raw = _elapsed;
                if (_isRunning)
                {
                    long delta = GetTimestamp() - _startTimestamp;
                    if (delta > 0)
                    {
                        raw = raw + delta;
                    }
                }

                return raw;
            }
        }

        public TimeSpan Elapsed => new TimeSpan(RawTicksToTimeSpanTicks(ElapsedTicks));

        public long ElapsedMilliseconds => RawTicksToTimeSpanTicks(ElapsedTicks) / TimeSpan.TicksPerMillisecond;

        private static long RawTicksToTimeSpanTicks(long rawTicks)
        {
            long freq = Frequency;
            if (freq <= 0)
            {
                return 0;
            }

            long wholeSeconds = rawTicks / freq;
            long remainder = rawTicks % freq;
            return wholeSeconds * TimeSpan.TicksPerSecond + (remainder * TimeSpan.TicksPerSecond) / freq;
        }
    }
}
