using System;
using System.Collections.Generic;
using System.Linq;

class Program
{
    static string Text<T>(IEnumerable<T> items)
    {
        string text = "";
        foreach (T item in items)
        {
            text += (text.Length == 0 ? "" : ",") + item;
        }

        return text;
    }

    static void Main()
    {
        Console.WriteLine(Filters() && Projections() && Combining() && Quantifiers() && Elements() && Aggregates() && Conversions()
            ? "linq basic PASS" : "linq basic FAIL");
    }

    static List<int> Numbers(int count)
    {
        var list = new List<int>();
        for (int i = 1; i <= count; i++)
        {
            list.Add(i);
        }

        return list;
    }

    static bool Filters()
    {
        List<int> xs = Numbers(10);
        int[] array = new int[4];
        array[0] = 3; array[1] = 1; array[2] = 3; array[3] = 2;
        return Text(xs.Where(x => x % 3 == 0)) == "3,6,9"
            && Text(xs.Where((x, i) => i < 2)) == "1,2"
            && Text(xs.Take(3)) == "1,2,3"
            && Text(xs.Skip(8)) == "9,10"
            && Text(xs.TakeWhile(x => x < 4)) == "1,2,3"
            && Text(xs.SkipWhile(x => x < 8)) == "8,9,10"
            && Text(xs.TakeLast(2)) == "9,10"
            && Text(xs.SkipLast(8)) == "1,2"
            && Text(array.Distinct()) == "3,1,2"
            && Text(array.Where(x => x > 1)) == "3,3,2"
            && Text(Enumerable.Range(5, 3)) == "5,6,7"
            && Text(Enumerable.Repeat("ab", 3)) == "ab,ab,ab"
            && Text(Enumerable.Empty<int>()) == "";
    }

    static bool Projections()
    {
        List<int> xs = Numbers(4);
        List<string> words = new List<string>();
        words.Add("one");
        words.Add("three");
        return Text(xs.Select(x => x * x)) == "1,4,9,16"
            && Text(xs.Select((x, i) => x * i)) == "0,2,6,12"
            && Text(words.Select(w => w.Length)) == "3,5"
            && Text(xs.SelectMany(x => Enumerable.Range(0, x))) == "0,0,1,0,1,2,0,1,2,3"
            && Text(xs.SelectMany(x => Enumerable.Range(0, x), (x, y) => x * 10 + y)).StartsWith("10,20,21")
            && Text(xs.Zip(words, (n, w) => n + w)) == "1one,2three";
    }

    static bool Combining()
    {
        List<int> a = Numbers(4);
        List<int> b = new List<int>();
        b.Add(3); b.Add(4); b.Add(5);
        return Text(a.Concat(b)) == "1,2,3,4,3,4,5"
            && Text(a.Append(9)) == "1,2,3,4,9"
            && Text(a.Prepend(0)) == "0,1,2,3,4"
            && Text(a.Union(b)) == "1,2,3,4,5"
            && Text(a.Intersect(b)) == "3,4"
            && Text(a.Except(b)) == "1,2"
            && Text(a.Reverse()) == "4,3,2,1"
            && Text(new List<int>().DefaultIfEmpty()) == "0"
            && Text(new List<int>().DefaultIfEmpty(7)) == "7"
            && Text(a.DefaultIfEmpty(7)) == "1,2,3,4";
    }

    static bool Quantifiers()
    {
        List<int> xs = Numbers(5);
        List<int> none = new List<int>();
        return xs.Any() && !none.Any()
            && xs.Any(x => x > 4) && !xs.Any(x => x > 5)
            && xs.All(x => x > 0) && !xs.All(x => x > 1) && none.All(x => x > 100)
            && xs.Contains(3) && !xs.Contains(8)
            && xs.Count() == 5 && xs.Count(x => x % 2 == 1) == 3
            && xs.LongCount() == 5L && xs.LongCount(x => x > 3) == 2L
            && xs.SequenceEqual(Numbers(5)) && !xs.SequenceEqual(Numbers(4)) && !xs.SequenceEqual(none);
    }

    static bool Elements()
    {
        List<int> xs = Numbers(5);
        List<int> none = new List<int>();
        List<int> one = new List<int>();
        one.Add(42);
        return xs.First() == 1 && xs.First(x => x > 3) == 4
            && xs.FirstOrDefault() == 1 && none.FirstOrDefault() == 0 && xs.FirstOrDefault(x => x > 9) == 0
            && xs.Last() == 5 && xs.Last(x => x < 3) == 2
            && xs.LastOrDefault() == 5 && none.LastOrDefault() == 0 && xs.LastOrDefault(x => x > 9) == 0
            && one.Single() == 42 && xs.Single(x => x == 4) == 4
            && none.SingleOrDefault() == 0 && one.SingleOrDefault() == 42 && xs.SingleOrDefault(x => x == 9) == 0
            && xs.ElementAt(2) == 3 && xs.ElementAtOrDefault(9) == 0 && xs.ElementAtOrDefault(1) == 2;
    }

    static bool Aggregates()
    {
        List<int> xs = Numbers(4);
        // Floating-point and decimal elements cannot be stored in a collection, so they sit in arrays.
        decimal[] money = new decimal[2];
        money[0] = 1.50m; money[1] = 2.25m;
        List<long> big = new List<long>();
        big.Add(3000000000L); big.Add(4000000000L);
        double[] halves = new double[2];
        halves[0] = 0.5; halves[1] = 1.5;
        List<string> words = new List<string>();
        words.Add("pear"); words.Add("fig"); words.Add("banana");
        return xs.Sum() == 10 && xs.Sum(x => x * 2) == 20
            && big.Sum() == 7000000000L
            && halves.Sum() == 2.0 && halves.Average() == 1.0
            && money.Sum() == 3.75m && money.Average() == 1.875m
            && xs.Average() == 2.5 && xs.Average(x => x * 2) == 5.0
            && xs.Min() == 1 && xs.Max() == 4 && xs.Min(x => -x) == -4 && xs.Max(x => -x) == -1
            && words.Min() == "banana" && words.Max() == "pear"
            && words.MinBy(w => w.Length) == "fig" && words.MaxBy(w => w.Length) == "banana"
            && xs.Aggregate((a, b) => a * b) == 24
            && xs.Aggregate(100, (a, b) => a - b) == 90
            && xs.Aggregate("", (a, b) => a + b, r => r + "!") == "1234!";
    }

    static bool Conversions()
    {
        List<int> xs = Numbers(3);
        int[] array = xs.Select(x => x * 2).ToArray();
        List<int> list = xs.Where(x => x != 2).ToList();
        HashSet<int> set = xs.Concat(xs).ToHashSet();
        Dictionary<int, string> map = xs.ToDictionary(x => x, x => "n" + x);
        Dictionary<int, int> same = xs.ToDictionary(x => x * 10);
        IEnumerable<int> sequence = array;
        return array.Length == 3 && array[2] == 6
            && list.Count == 2 && list[1] == 3
            && set.Count == 3
            && map.Count == 3 && map[2] == "n2" && same[30] == 3
            && sequence.Count() == 3 && Text(sequence.Select(x => x + 1)) == "3,5,7"
            && Text(array.AsEnumerable().Reverse()) == "6,4,2";
    }
}
