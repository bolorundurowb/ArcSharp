using System.Text;

namespace System
{
    public struct DateTimeOffset
    {
        private const long UnixEpochTicks = 621355968000000000L;
        private const long DaysTo1970 = 719162L;

        private long _utcTicks;
        private long _offsetTicks;

        public DateTimeOffset(long ticks, TimeSpan offset)
        {
            ValidateOffset(offset);
            _offsetTicks = offset.Ticks;
            _utcTicks = ticks - _offsetTicks;
        }

        public DateTimeOffset(int year, int month, int day, int hour, int minute, int second, TimeSpan offset)
        {
            ValidateOffset(offset);
            long days = DaysFromCivil(year, month, day);
            long localTicks = days * TimeSpan.TicksPerDay
                + hour * TimeSpan.TicksPerHour
                + minute * TimeSpan.TicksPerMinute
                + second * TimeSpan.TicksPerSecond;
            _offsetTicks = offset.Ticks;
            _utcTicks = localTicks - _offsetTicks;
        }

        public DateTimeOffset(int year, int month, int day, int hour, int minute, int second, int millisecond, TimeSpan offset)
        {
            ValidateOffset(offset);
            long days = DaysFromCivil(year, month, day);
            long localTicks = days * TimeSpan.TicksPerDay
                + hour * TimeSpan.TicksPerHour
                + minute * TimeSpan.TicksPerMinute
                + second * TimeSpan.TicksPerSecond
                + millisecond * TimeSpan.TicksPerMillisecond;
            _offsetTicks = offset.Ticks;
            _utcTicks = localTicks - _offsetTicks;
        }

        public static DateTimeOffset UtcNow => new DateTimeOffset(Diagnostics.NativeTime.UtcNowTicks(), TimeSpan.Zero);

        public static DateTimeOffset FromUnixTimeSeconds(long seconds)
        {
            return new DateTimeOffset(UnixEpochTicks + seconds * TimeSpan.TicksPerSecond, TimeSpan.Zero);
        }

        public static DateTimeOffset FromUnixTimeMilliseconds(long milliseconds)
        {
            return new DateTimeOffset(UnixEpochTicks + milliseconds * TimeSpan.TicksPerMillisecond, TimeSpan.Zero);
        }

        public long UtcTicks => _utcTicks;

        public long Ticks => _utcTicks + _offsetTicks;

        public TimeSpan Offset => new TimeSpan(_offsetTicks);

        public int Year
        {
            get
            {
                CivilFromDays(Ticks / TimeSpan.TicksPerDay, out int y, out int m, out int d);
                return y;
            }
        }

        public int Month
        {
            get
            {
                CivilFromDays(Ticks / TimeSpan.TicksPerDay, out int y, out int m, out int d);
                return m;
            }
        }

        public int Day
        {
            get
            {
                CivilFromDays(Ticks / TimeSpan.TicksPerDay, out int y, out int m, out int d);
                return d;
            }
        }

        public int Hour => (int)((Ticks / TimeSpan.TicksPerHour) % 24L);

        public int Minute => (int)((Ticks / TimeSpan.TicksPerMinute) % 60L);

        public int Second => (int)((Ticks / TimeSpan.TicksPerSecond) % 60L);

        public int Millisecond => (int)((Ticks / TimeSpan.TicksPerMillisecond) % 1000L);

        public long ToUnixTimeSeconds()
        {
            return (_utcTicks - UnixEpochTicks) / TimeSpan.TicksPerSecond;
        }

        public long ToUnixTimeMilliseconds()
        {
            return (_utcTicks - UnixEpochTicks) / TimeSpan.TicksPerMillisecond;
        }

        public DateTimeOffset Add(TimeSpan timeSpan)
        {
            return new DateTimeOffset(_utcTicks + _offsetTicks + timeSpan.Ticks, new TimeSpan(_offsetTicks));
        }

        public DateTimeOffset AddSeconds(double seconds)
        {
            return Add(TimeSpan.FromSeconds(seconds));
        }

        public DateTimeOffset AddMilliseconds(double milliseconds)
        {
            return Add(TimeSpan.FromMilliseconds(milliseconds));
        }

        public TimeSpan Subtract(DateTimeOffset value)
        {
            return new TimeSpan(_utcTicks - value._utcTicks);
        }

        public DateTimeOffset Subtract(TimeSpan value)
        {
            return new DateTimeOffset(_utcTicks + _offsetTicks - value.Ticks, new TimeSpan(_offsetTicks));
        }

        public DateTimeOffset ToUniversalTime()
        {
            return new DateTimeOffset(_utcTicks, TimeSpan.Zero);
        }

        public DateTimeOffset ToOffset(TimeSpan offset)
        {
            ValidateOffset(offset);
            return new DateTimeOffset(_utcTicks + offset.Ticks, offset);
        }

        public int CompareTo(DateTimeOffset other)
        {
            if (_utcTicks < other._utcTicks)
            {
                return -1;
            }

            if (_utcTicks > other._utcTicks)
            {
                return 1;
            }

            return 0;
        }

        public bool Equals(DateTimeOffset other) => _utcTicks == other._utcTicks;

        public override bool Equals(object obj) => obj is DateTimeOffset other && _utcTicks == other._utcTicks;

        public override int GetHashCode() => (int)(_utcTicks ^ (_utcTicks >> 32));

        public static TimeSpan operator -(DateTimeOffset left, DateTimeOffset right) => new TimeSpan(left._utcTicks - right._utcTicks);

        public static DateTimeOffset operator +(DateTimeOffset dateTimeOffset, TimeSpan timeSpan) => dateTimeOffset.Add(timeSpan);

        public static DateTimeOffset operator -(DateTimeOffset dateTimeOffset, TimeSpan timeSpan) => dateTimeOffset.Subtract(timeSpan);

        public static bool operator ==(DateTimeOffset left, DateTimeOffset right) => left._utcTicks == right._utcTicks;

        public static bool operator !=(DateTimeOffset left, DateTimeOffset right) => left._utcTicks != right._utcTicks;

        public static bool operator <(DateTimeOffset left, DateTimeOffset right) => left._utcTicks < right._utcTicks;

        public static bool operator <=(DateTimeOffset left, DateTimeOffset right) => left._utcTicks <= right._utcTicks;

        public static bool operator >(DateTimeOffset left, DateTimeOffset right) => left._utcTicks > right._utcTicks;

        public static bool operator >=(DateTimeOffset left, DateTimeOffset right) => left._utcTicks >= right._utcTicks;

        public override string ToString()
        {
            return FormatIso(false);
        }

        public string ToString(string format)
        {
            if (string.Equals(format, "O") || string.Equals(format, "o"))
            {
                return FormatIso(true);
            }

            return FormatIso(false);
        }

        private string FormatIso(bool roundTrip)
        {
            long local = Ticks;
            long days = local / TimeSpan.TicksPerDay;
            long rem = local % TimeSpan.TicksPerDay;
            CivilFromDays(days, out int y, out int m, out int d);
            int hour = (int)(rem / TimeSpan.TicksPerHour);
            rem = rem % TimeSpan.TicksPerHour;
            int minute = (int)(rem / TimeSpan.TicksPerMinute);
            rem = rem % TimeSpan.TicksPerMinute;
            int second = (int)(rem / TimeSpan.TicksPerSecond);
            int fraction = (int)(rem % TimeSpan.TicksPerSecond);

            var sb = new StringBuilder();
            AppendDigits(sb, y, 4);
            sb.Append('-');
            AppendDigits(sb, m, 2);
            sb.Append('-');
            AppendDigits(sb, d, 2);
            sb.Append('T');
            AppendDigits(sb, hour, 2);
            sb.Append(':');
            AppendDigits(sb, minute, 2);
            sb.Append(':');
            AppendDigits(sb, second, 2);
            if (roundTrip)
            {
                sb.Append('.');
                AppendDigits(sb, fraction, 7);
            }

            long off = _offsetTicks;
            if (off < 0)
            {
                sb.Append('-');
                off = -off;
            }
            else
            {
                sb.Append('+');
            }

            int offHours = (int)(off / TimeSpan.TicksPerHour);
            int offMinutes = (int)((off / TimeSpan.TicksPerMinute) % 60L);
            AppendDigits(sb, offHours, 2);
            sb.Append(':');
            AppendDigits(sb, offMinutes, 2);
            return sb.ToString();
        }

        private static void AppendDigits(StringBuilder sb, int value, int count)
        {
            int divisor = 1;
            for (int i = 1; i < count; i++)
            {
                divisor = divisor * 10;
            }

            while (divisor > 0)
            {
                sb.Append((char)('0' + ((value / divisor) % 10)));
                divisor = divisor / 10;
            }
        }

        private static void ValidateOffset(TimeSpan offset)
        {
            long ticks = offset.Ticks;
            if (ticks < -14L * TimeSpan.TicksPerHour || ticks > 14L * TimeSpan.TicksPerHour)
            {
                throw new ArgumentOutOfRangeException("Offset must be within plus or minus 14 hours.");
            }
        }

        // Howard Hinnant's proleptic Gregorian calendar conversion between days since 0001-01-01 and civil date.
        private static long DaysFromCivil(int y, int m, int d)
        {
            long year = y - (m <= 2 ? 1 : 0);
            long era = (year >= 0 ? year : year - 399) / 400;
            long yoe = year - era * 400;
            long doy = (153 * (m + (m > 2 ? -3 : 9)) + 2) / 5 + d - 1;
            long doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
            long daysFrom1970 = era * 146097 + doe - 719468;
            return daysFrom1970 + DaysTo1970;
        }

        private static void CivilFromDays(long daysSince0001, out int year, out int month, out int day)
        {
            long z = (daysSince0001 - DaysTo1970) + 719468;
            long era = (z >= 0 ? z : z - 146096) / 146097;
            long doe = z - era * 146097;
            long yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365;
            long y = yoe + era * 400;
            long doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
            long mp = (5 * doy + 2) / 153;
            long d = doy - (153 * mp + 2) / 5 + 1;
            long m = mp + (mp < 10 ? 3 : -9);
            if (m <= 2)
            {
                y = y + 1;
            }

            year = (int)y;
            month = (int)m;
            day = (int)d;
        }
    }
}
