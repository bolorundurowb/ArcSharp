using System;
using System.Collections.Generic;
using System.Linq;

class Program
{
    static int _evaluated;

    static void Main()
    {
        Console.WriteLine(EmptySequences() && NullArguments() && Ranges() && Overflow() && Laziness()
            ? "linq errors PASS" : "linq errors FAIL");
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

    static bool Throws<T>(Func<T> action, string kind)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException)
        {
            return kind == "invalid";
        }
        catch (ArgumentNullException)
        {
            return kind == "null";
        }
        catch (ArgumentOutOfRangeException)
        {
            return kind == "range";
        }
        catch (ArgumentException)
        {
            return kind == "argument";
        }
        catch (OverflowException)
        {
            return kind == "overflow";
        }

        return false;
    }

    static bool EmptySequences()
    {
        List<int> none = new List<int>();
        List<int> two = Numbers(2);
        return Throws(() => none.First(), "invalid")
            && Throws(() => none.Last(), "invalid")
            && Throws(() => none.Single(), "invalid")
            && Throws(() => two.Single(), "invalid")
            && Throws(() => two.Single(x => x > 0), "invalid")
            && Throws(() => two.First(x => x > 5), "invalid")
            && Throws(() => two.Last(x => x > 5), "invalid")
            && Throws(() => none.Min(), "invalid")
            && Throws(() => none.Max(), "invalid")
            && Throws(() => none.Average(), "invalid")
            && Throws(() => none.Aggregate((a, b) => a + b), "invalid")
            && Throws(() => none.MinBy(x => x), "invalid")
            && none.Sum() == 0 && none.Count() == 0
            && none.FirstOrDefault() == 0 && none.SingleOrDefault() == 0
            && Throws(() => two.SingleOrDefault(), "invalid");
    }

    static bool NullArguments()
    {
        List<int> numbers = Numbers(3);
        List<int> missing = null;
        Func<int, bool> noPredicate = null;
        Func<int, int> noSelector = null;
        return Throws(() => missing.Where(x => x > 0), "null")
            && Throws(() => missing.Select(x => x), "null")
            && Throws(() => missing.Count(), "null")
            && Throws(() => missing.ToList(), "null")
            && Throws(() => numbers.Where(noPredicate), "null")
            && Throws(() => numbers.Select(noSelector), "null")
            && Throws(() => numbers.Any(noPredicate), "null")
            && Throws(() => numbers.OrderBy(noSelector), "null")
            && Throws(() => numbers.Concat(missing), "null")
            && Throws(() => numbers.Zip(missing, (a, b) => a), "null");
    }

    static bool Ranges()
    {
        List<int> numbers = Numbers(3);
        return Throws(() => numbers.ElementAt(3), "range")
            && Throws(() => numbers.ElementAt(-1), "range")
            && Throws(() => Enumerable.Range(0, -1), "range")
            && Throws(() => Enumerable.Repeat(1, -1), "range")
            && Throws(() => Enumerable.Range(2147483647, 2), "range")
            && numbers.Take(-5).Count() == 0
            && numbers.Skip(-5).Count() == 3
            && numbers.Take(100).Count() == 3
            && numbers.Skip(100).Count() == 0;
    }

    static bool Overflow()
    {
        List<int> big = new List<int>();
        big.Add(2147483647);
        big.Add(1);
        List<long> huge = new List<long>();
        huge.Add(9223372036854775807L);
        huge.Add(1L);
        return Throws(() => big.Sum(), "overflow")
            && Throws(() => huge.Sum(), "overflow")
            && Throws(() => big.Sum(x => x), "overflow")
            && big.Select(x => (long)x).Sum() == 2147483648L;
    }

    static bool Laziness()
    {
        List<int> numbers = Numbers(3);
        _evaluated = 0;
        // Building a query reads no elements. They are read when it is enumerated.
        IEnumerable<int> query = numbers.Select(x =>
        {
            _evaluated++;
            return x;
        });
        bool built = _evaluated == 0;
        int first = query.First();
        bool one = _evaluated == 1 && first == 1;
        query.Count();
        return built && one && _evaluated == 4;
    }
}
