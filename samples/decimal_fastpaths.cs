using System;

class Program
{
    static int Main()
    {
        // Equal-scale addition and subtraction, preserving trailing zeros
        decimal a = 1.20m;
        decimal b = 0.30m;
        decimal sum = a + b;
        if (sum != 1.50m || sum.ToString() != "1.50") return 1;

        decimal diff = a - a;
        if (diff != 0m || diff.ToString() != "0.00") return 2;

        // Opposite signs with equal scale
        if ((-5.25m + 2.00m).ToString() != "-3.25") return 3;
        if ((2.00m + -5.25m).ToString() != "-3.25") return 4;
        if ((-5.25m + 5.25m).ToString() != "0.00") return 5;

        // Mixed-scale addition and comparison
        if ((1.5m + 0.005m).ToString() != "1.505") return 6;
        if (!(1.5m == 1.500m) || !(1.5m < 1.501m) || !(-1.5m < 1.5m)) return 7;
        if (!(-0.0m == 0.00m)) return 8;

        // Equal-scale 96-bit carry fallback (rounds down by 1 digit, half to even)
        decimal halfMax = 3961408125713216879677197516.7m;
        decimal doubled = halfMax + halfMax;
        if (doubled != 7922816251426433759354395033.4m) return 9;

        // Half-to-even rounding ties (n <= 9 fast path and n > 9 fallback)
        decimal tieOdd = 0.0000000000000000000000000015m * 0.1m;
        if (tieOdd != 0.0000000000000000000000000002m) return 10;
        decimal tieEven = 0.0000000000000000000000000025m * 0.1m;
        if (tieEven != 0.0000000000000000000000000002m) return 11;

        // n > 9 fallback in dec_pack (product scale 40 > 28, n = 12)
        decimal small20 = 0.00000000000000000001m;
        decimal small40 = small20 * small20;
        if (small40 != 0m) return 12;

        // Extreme values and 64-bit integer conversions
        decimal max = decimal.MaxValue;
        decimal min = decimal.MinValue;
        decimal one = 1m;
        if (max - max != 0m) return 13;
        if (min - min != 0m) return 14;
        if (((decimal)long.MinValue).ToString() != "-9223372036854775808") return 15;
        if (((decimal)long.MaxValue).ToString() != "9223372036854775807") return 16;

        // Overflow checks
        bool overflowAdd = false;
        try { decimal _ = max + one; }
        catch (OverflowException) { overflowAdd = true; }
        if (!overflowAdd) return 17;

        bool overflowSub = false;
        try { decimal _ = min - one; }
        catch (OverflowException) { overflowSub = true; }
        if (!overflowSub) return 18;

        Console.WriteLine("decimal_fastpaths PASS");
        return 0;
    }
}
