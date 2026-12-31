using System.Collections.Generic;

class CountingComparer : IComparer<int>
{
    public long Comparisons;

    public int Compare(int left, int right)
    {
        Comparisons++;
        return left < right ? -1 : left > right ? 1 : 0;
    }
}

class Program
{
    static int Value(int i, int size, string shape)
    {
        if (shape == "sorted")
        {
            return i;
        }

        if (shape == "duplicates")
        {
            return (size - i) % 8;
        }

        return size - 1 - i;
    }

    static void Main(string[] args)
    {
        string mode = args[0];
        int size = int.Parse(args[1]);
        string shape = args[2];
        var comparer = new CountingComparer();
        long expected = 0;
        long sum = 0;
        int previous = int.MinValue;
        if (mode == "array")
        {
            int[] values = new int[size];
            for (int i = 0; i < size; i++)
            {
                values[i] = Value(i, size, shape);
                expected += values[i];
            }

            Array.Sort(values, comparer);
            for (int i = 0; i < size; i++)
            {
                int value = values[i];
                if (value < previous)
                {
                    throw new InvalidOperationException("array order");
                }
                previous = value;
                sum += value;
            }
        }
        else
        {
            var values = new List<int>(size + 64);
            for (int i = 0; i < size; i++)
            {
                int value = Value(i, size, shape);
                values.Add(value);
                expected += value;
            }

            values.Sort(comparer);
            for (int i = 0; i < size; i++)
            {
                int value = values[i];
                if (value < previous)
                {
                    throw new InvalidOperationException("list order");
                }
                previous = value;
                sum += value;
            }
        }

        if (sum != expected)
        {
            throw new InvalidOperationException("sort checksum");
        }
        Console.WriteLine("mode=" + mode + " shape=" + shape + " n=" + size + " checksum=" + sum + " comparisons=" + comparer.Comparisons);
    }
}
