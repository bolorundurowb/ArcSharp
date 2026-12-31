using System.Collections.Generic;
using System.Linq;

class CountingKey
{
    public static long Hashes;
    public static long Equalities;
    public int Id;

    public CountingKey(int id)
    {
        Id = id;
    }

    public override int GetHashCode()
    {
        Hashes++;
        return Id % 16;
    }

    public override bool Equals(object other)
    {
        Equalities++;
        return other is CountingKey key && key.Id == Id;
    }
}

class Program
{
    static long Read(IEnumerable<int> source, int n, int rounds)
    {
        long checksum = 0;
        for (int i = 0; i < rounds; i++)
        {
            checksum += source.Count() + source.LongCount() + (source.Any() ? 1 : 0)
                + source.First() + source.Last() + source.ElementAt(n / 2);
        }

        return checksum;
    }

    static long Materialise(IEnumerable<int> source, int n, int rounds)
    {
        long checksum = 0;
        for (int i = 0; i < rounds; i++)
        {
            int[] array = source.ToArray();
            List<int> list = source.ToList();
            checksum += array.Length + list.Count + array[n - 1] + list[n - 1];
        }

        return checksum;
    }

    static void Main(string[] args)
    {
        string mode = args[0];
        int n = int.Parse(args[1]);
        int rounds = int.Parse(args[2]);
        long checksum = 0;
        if (mode == "hashset")
        {
            var set = new HashSet<CountingKey>();
            for (int i = 0; i < n; i++)
            {
                if (set.Add(new CountingKey(i)))
                {
                    checksum++;
                }
            }
            for (int i = 0; i < n; i++)
            {
                if (set.Add(new CountingKey(i)))
                {
                    throw new InvalidOperationException("duplicate inserted");
                }
            }
            if (set.Count != n || checksum != n)
            {
                throw new InvalidOperationException("hashset count");
            }
            Console.WriteLine("hashes=" + CountingKey.Hashes + " equalities=" + CountingKey.Equalities);
        }
        else if (mode == "dict-grow" || mode == "dict-fixed")
        {
            var map = new Dictionary<int, int>(mode == "dict-fixed" ? n : 4);
            for (int i = 0; i < n; i++)
            {
                map.Add(i, i);
            }
            checksum = map.Count;
        }
        else if (mode == "empty")
        {
            for (int i = 0; i < rounds; i++)
            {
                checksum += Array.Empty<int>().Length + Enumerable.Empty<int>().Count();
            }
        }
        else
        {
            IEnumerable<int> source;
            if (mode == "list-read" || mode == "list-materialise")
            {
                var list = new List<int>(n);
                for (int i = 0; i < n; i++)
                {
                    list.Add(i);
                }
                source = list;
            }
            else
            {
                int[] array = new int[n];
                for (int i = 0; i < n; i++)
                {
                    array[i] = i;
                }
                source = array;
            }
            bool materialise = mode == "list-materialise" || mode == "array-materialise";
            checksum = materialise ? Materialise(source, n, rounds) : Read(source, n, rounds);
            long expected = materialise ? (4L * n - 2) * rounds : (3L * n + n / 2) * rounds;
            if (checksum != expected)
            {
                throw new InvalidOperationException("LINQ checksum");
            }
        }

        Console.WriteLine("mode=" + mode + " n=" + n + " rounds=" + rounds + " checksum=" + checksum);
    }
}
