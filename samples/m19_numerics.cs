using System;

class Program
{
    static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    static int Main()
    {
        if (Math.Abs(-7) != 7 || Math.Min(3, 9) != 3 || Math.Max(3, 9) != 9 || Math.Clamp(12, 0, 10) != 10)
        {
            return Fail("integer math");
        }

        if (Math.Abs(-2.5) != 2.5 || Math.Floor(1.9) != 1.0 || Math.Ceiling(1.1) != 2.0 || Math.Truncate(-1.9) != -1.0)
        {
            return Fail("float math");
        }

        if (Math.Round(1.5) != 2.0 || Math.Round(2.5) != 2.0 || Math.Round(1.25, 1, MidpointRounding.AwayFromZero) != 1.3)
        {
            return Fail("round ties");
        }

        if (Math.Sqrt(9.0) != 3.0 || Math.Pow(2.0, 3.0) != 8.0 || MathF.Sqrt(16.0f) != 4.0f)
        {
            return Fail("roots");
        }

        if (double.IsNaN(Math.Sqrt(-1.0)) == false || Math.Sign(-4) != -1)
        {
            return Fail("nan and sign");
        }

        if (Math.IEEERemainder(5.0, 3.0) != -1.0 || 1.0 / Math.Min(0.0, -0.0) > 0 || 1.0 / Math.Max(0.0, -0.0) < 0)
        {
            return Fail("remainder and signed zero");
        }

        int overflow = 0;
        if (int.Parse("  -42 ") != -42 || int.TryParse("999999999999", out overflow) || overflow != 0)
        {
            return Fail("integer parse");
        }

        try
        {
            int.Parse("999999999999");
            return Fail("expected overflow");
        }
        catch (OverflowException)
        {
        }

        try
        {
            int.Parse("nope");
            return Fail("expected format");
        }
        catch (FormatException)
        {
        }

        if (!bool.Parse(" True ") || bool.Parse("false") || !bool.TryParse("FALSE", out bool flag) || flag)
        {
            return Fail("bool parse");
        }

        if (double.Parse("1.25") != 1.25 || float.Parse("-2.5") != -2.5f || decimal.Parse("1.10") != 1.10m)
        {
            return Fail("real parse");
        }

        double discarded;
        if (!double.TryParse("NaN", out double nan) || !double.IsNaN(nan) || double.TryParse("x", out discarded))
        {
            return Fail("double tryparse");
        }

        if (decimal.Round(1.25m, 1) != 1.2m || decimal.Round(1.35m, 1) != 1.4m
            || decimal.Truncate(1.9m) != 1m || decimal.Floor(-1.1m) != -2m || decimal.Ceiling(-1.1m) != -1m)
        {
            return Fail("decimal rounding");
        }

        if (Convert.ToInt32("17") != 17 || Convert.ToBoolean("true") == false || Convert.ToDouble("3.5") != 3.5)
        {
            return Fail("convert");
        }

        byte[] payload = new byte[4];
        payload[0] = 1;
        payload[1] = 2;
        payload[2] = 3;
        payload[3] = 4;
        string encoded = Convert.ToBase64String(payload);
        byte[] decoded = Convert.FromBase64String(encoded);
        if (encoded != "AQIDBA==" || decoded.Length != 4 || decoded[0] != 1 || decoded[3] != 4)
        {
            return Fail("base64");
        }

        var first = new Random(12345);
        var second = new Random(12345);
        if (first.Next() != second.Next() || first.Next(10) != second.Next(10) || first.NextDouble() != second.NextDouble())
        {
            return Fail("seeded random");
        }

        byte[] bytes = new byte[8];
        first.NextBytes(bytes);
        if (Random.Shared.Next(1) != 0)
        {
            return Fail("shared random");
        }

        Console.WriteLine("m19 numerics PASS");
        return 0;
    }
}
