using System.Text;

namespace System
{
    public struct TimeSpan
    {
        public const long TicksPerMillisecond = 10000L;
        public const long TicksPerSecond = 10000000L;
        public const long TicksPerMinute = 600000000L;
        public const long TicksPerHour = 36000000000L;
        public const long TicksPerDay = 864000000000L;

        private long _ticks;

        public TimeSpan(long ticks)
        {
            _ticks = ticks;
        }

        public TimeSpan(int hours, int minutes, int seconds)
        {
            _ticks = hours * TicksPerHour + minutes * TicksPerMinute + seconds * TicksPerSecond;
        }

        public TimeSpan(int days, int hours, int minutes, int seconds)
        {
            _ticks = days * TicksPerDay + hours * TicksPerHour + minutes * TicksPerMinute + seconds * TicksPerSecond;
        }

        public TimeSpan(int days, int hours, int minutes, int seconds, int milliseconds)
        {
            _ticks = days * TicksPerDay
                + hours * TicksPerHour
                + minutes * TicksPerMinute
                + seconds * TicksPerSecond
                + milliseconds * TicksPerMillisecond;
        }

        public static TimeSpan Zero => new TimeSpan(0);

        public static TimeSpan FromTicks(long value) => new TimeSpan(value);

        public static TimeSpan FromMilliseconds(double value) => new TimeSpan((long)(value * TicksPerMillisecond));

        public static TimeSpan FromSeconds(double value) => new TimeSpan((long)(value * TicksPerSecond));

        public static TimeSpan FromMinutes(double value) => new TimeSpan((long)(value * TicksPerMinute));

        public static TimeSpan FromHours(double value) => new TimeSpan((long)(value * TicksPerHour));

        public static TimeSpan FromDays(double value) => new TimeSpan((long)(value * TicksPerDay));

        public long Ticks => _ticks;

        public int Days => (int)(_ticks / TicksPerDay);

        public int Hours => (int)((_ticks / TicksPerHour) % 24L);

        public int Minutes => (int)((_ticks / TicksPerMinute) % 60L);

        public int Seconds => (int)((_ticks / TicksPerSecond) % 60L);

        public int Milliseconds => (int)((_ticks / TicksPerMillisecond) % 1000L);

        public double TotalDays => (double)_ticks / (double)TicksPerDay;

        public double TotalHours => (double)_ticks / (double)TicksPerHour;

        public double TotalMinutes => (double)_ticks / (double)TicksPerMinute;

        public double TotalSeconds => (double)_ticks / (double)TicksPerSecond;

        public double TotalMilliseconds => (double)_ticks / (double)TicksPerMillisecond;

        public TimeSpan Add(TimeSpan ts) => new TimeSpan(_ticks + ts._ticks);

        public TimeSpan Subtract(TimeSpan ts) => new TimeSpan(_ticks - ts._ticks);

        public TimeSpan Negate() => new TimeSpan(-_ticks);

        public TimeSpan Duration() => new TimeSpan(_ticks >= 0 ? _ticks : -_ticks);

        public int CompareTo(TimeSpan value)
        {
            if (_ticks < value._ticks)
            {
                return -1;
            }

            if (_ticks > value._ticks)
            {
                return 1;
            }

            return 0;
        }

        public bool Equals(TimeSpan obj) => _ticks == obj._ticks;

        public override bool Equals(object obj) => obj is TimeSpan other && _ticks == other._ticks;

        public override int GetHashCode() => (int)(_ticks ^ (_ticks >> 32));

        public static TimeSpan operator +(TimeSpan t1, TimeSpan t2) => new TimeSpan(t1._ticks + t2._ticks);

        public static TimeSpan operator -(TimeSpan t1, TimeSpan t2) => new TimeSpan(t1._ticks - t2._ticks);

        public static TimeSpan operator -(TimeSpan t) => new TimeSpan(-t._ticks);

        public static bool operator ==(TimeSpan t1, TimeSpan t2) => t1._ticks == t2._ticks;

        public static bool operator !=(TimeSpan t1, TimeSpan t2) => t1._ticks != t2._ticks;

        public static bool operator <(TimeSpan t1, TimeSpan t2) => t1._ticks < t2._ticks;

        public static bool operator <=(TimeSpan t1, TimeSpan t2) => t1._ticks <= t2._ticks;

        public static bool operator >(TimeSpan t1, TimeSpan t2) => t1._ticks > t2._ticks;

        public static bool operator >=(TimeSpan t1, TimeSpan t2) => t1._ticks >= t2._ticks;

        public override string ToString()
        {
            var sb = new StringBuilder();
            long ticks = _ticks;
            if (ticks < 0)
            {
                sb.Append('-');
                ticks = -ticks;
            }

            long days = ticks / TicksPerDay;
            long rem = ticks % TicksPerDay;
            int hours = (int)(rem / TicksPerHour);
            rem = rem % TicksPerHour;
            int minutes = (int)(rem / TicksPerMinute);
            rem = rem % TicksPerMinute;
            int seconds = (int)(rem / TicksPerSecond);
            long fraction = rem % TicksPerSecond;

            if (days > 0)
            {
                sb.Append(days.ToString());
                sb.Append('.');
            }

            AppendTwoDigits(sb, hours);
            sb.Append(':');
            AppendTwoDigits(sb, minutes);
            sb.Append(':');
            AppendTwoDigits(sb, seconds);

            if (fraction > 0)
            {
                sb.Append('.');
                AppendSevenDigits(sb, (int)fraction);
            }

            return sb.ToString();
        }

        private static void AppendTwoDigits(StringBuilder sb, int value)
        {
            sb.Append((char)('0' + (value / 10)));
            sb.Append((char)('0' + (value % 10)));
        }

        private static void AppendSevenDigits(StringBuilder sb, int value)
        {
            int divisor = 1000000;
            while (divisor > 0)
            {
                sb.Append((char)('0' + ((value / divisor) % 10)));
                divisor = divisor / 10;
            }
        }
    }
}
