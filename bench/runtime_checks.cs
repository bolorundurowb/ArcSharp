using System;

class Counter
{
    public int Value;
}

// Each mode repeats one runtime check that succeeds, so the time is dominated
// by the check and not by allocation or reference counting.
class Program
{
    static long ArrayElements(int rounds)
    {
        int[] values = new int[1000];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = i;
        }

        long sum = 0;
        for (int round = 0; round < rounds; round++)
        {
            for (int i = 0; i < values.Length; i++)
            {
                sum += values[i];
            }
        }

        return sum;
    }

    static long FieldReads(int rounds)
    {
        Counter counter = new Counter();
        counter.Value = 3;
        long sum = 0;
        for (int i = 0; i < rounds * 1000; i++)
        {
            sum += counter.Value;
        }

        return sum;
    }

    static long Divisions(int rounds)
    {
        long sum = 0;
        for (int round = 0; round < rounds; round++)
        {
            for (int divisor = 1; divisor <= 1000; divisor++)
            {
                sum += 1000000 / divisor;
            }
        }

        return sum;
    }

    static long CheckedAdditions(int rounds)
    {
        long sum = 0;
        for (int round = 0; round < rounds; round++)
        {
            for (int i = 0; i < 1000; i++)
            {
                sum = checked(sum + i);
            }
        }

        return sum;
    }

    static void Main(string[] args)
    {
        string mode = args[0];
        int rounds = int.Parse(args[1]);
        long sum = mode == "array" ? ArrayElements(rounds)
            : mode == "field" ? FieldReads(rounds)
            : mode == "divide" ? Divisions(rounds)
            : CheckedAdditions(rounds);
        Console.WriteLine("mode=" + mode + " checksum=" + sum);
    }
}
