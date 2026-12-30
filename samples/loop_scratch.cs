class Probe { }

class Program
{
    static int _calls;

    static bool Mark(bool value)
    {
        _calls++;
        return value;
    }

    static bool Fail(Probe probe)
    {
        _calls++;
        throw new InvalidOperationException("right operand");
    }

    static void Main(string[] args)
    {
        int count = args.Length == 0 ? 250000 : int.Parse(args[0]);
        string seven = "7";
        string nine = "9";
        string oneHalf = "1.5";
        string twoHalf = "2.5";
        string yes = "true";
        long sum = 0;
        for (int i = 0; i < count; i++)
        {
            bool gate = Mark(i % 2 == 0) && (Mark(i % 4 == 0) || Mark(true));
            if (gate != (i % 2 == 0))
            {
                throw new InvalidOperationException("logical result");
            }

            if (!int.TryParse(seven, out int parsed)
                || !ulong.TryParse(nine, out ulong wide)
                || !bool.TryParse(yes, out bool truth)
                || !float.TryParse(oneHalf, out float single)
                || !double.TryParse(twoHalf, out double real))
            {
                throw new InvalidOperationException("parse result");
            }

            sum += parsed + (long)wide + (long)single + (long)real + (truth ? 1 : 0) + (gate ? 1 : 0);
        }

        int evens = (count + 1) / 2;
        int fours = (count + 3) / 4;
        if (_calls != count + 2 * evens - fours || sum != 20L * count + evens)
        {
            throw new InvalidOperationException("short-circuit evaluation order");
        }

        int calls = _calls;
        bool caught = false;
        try
        {
            bool skipAnd = Mark(false) && Fail(new Probe());
            bool skipOr = Mark(true) || Fail(new Probe());
            if (skipAnd || !skipOr)
            {
                throw new InvalidOperationException("skipped operand");
            }

            if (Mark(true) && Fail(new Probe()))
            {
                throw new InvalidOperationException("unreachable operand");
            }
        }
        catch (InvalidOperationException ex)
        {
            caught = ex.Message == "right operand";
        }

        if (!caught || _calls != calls + 4 || int.Parse(seven) != 7 || ulong.Parse(nine) != 9)
        {
            throw new InvalidOperationException("exception or status parse");
        }

        Console.WriteLine("loop scratch PASS sum=" + sum);
    }
}
