using System;
using System.Collections.Generic;
using System.Linq;

class Tracked
{
    public static int Alive;
    public int Id;

    public Tracked(int id)
    {
        Id = id;
        Alive++;
    }

    ~Tracked()
    {
        Alive--;
    }
}

class Program
{
    static int _closed;

    // An iterator's finally block runs when its enumerator is disposed,
    // which is how these checks see that a LINQ operator disposed its source.
    static IEnumerable<int> Source(int count)
    {
        try
        {
            for (int i = 1; i <= count; i++)
            {
                yield return i;
            }
        }
        finally
        {
            _closed++;
        }
    }

    static void Main()
    {
        Console.WriteLine(Disposal() && Failure() && Temporaries() && Buffers() && Weak() && Deferred()
            ? "linq lifetime PASS" : "linq lifetime FAIL");
    }

    static bool Disposal()
    {
        _closed = 0;
        int first = Source(10).First();
        bool early = _closed == 1 && first == 1;

        _closed = 0;
        int taken = Source(10).Take(2).Count();
        bool take = _closed == 1 && taken == 2;

        _closed = 0;
        bool any = Source(3).Any() && _closed == 1;

        _closed = 0;
        int chained = Source(10).Where(x => x > 2).Select(x => x * 2).First();
        bool chain = _closed == 1 && chained == 6;

        _closed = 0;
        string pair = "";
        foreach (int value in Source(3).Zip(Source(5), (a, b) => a * b))
        {
            pair += value;
        }

        bool zip = _closed == 2 && pair == "149";

        _closed = 0;
        bool contains = Source(5).Contains(2) && _closed == 1;

        _closed = 0;
        bool full = Source(4).Sum() == 10 && _closed == 1;

        _closed = 0;
        foreach (int value in Source(5).Skip(1))
        {
            break;
        }

        bool broken = _closed == 1;
        return early && take && any && chain && zip && contains && full && broken;
    }

    static bool Failure()
    {
        _closed = 0;
        try
        {
            Source(3).Select(x => 10 / (x - 2)).ToList();
            return false;
        }
        catch (DivideByZeroException)
        {
        }

        bool selector = _closed == 1;

        _closed = 0;
        try
        {
            Source(3).Single();
            return false;
        }
        catch (InvalidOperationException)
        {
        }

        return selector && _closed == 1;
    }

    static bool Temporaries()
    {
        Tracked.Alive = 0;
        int count = Enumerable.Range(0, 5).Select(i => new Tracked(i)).Count();
        bool counted = count == 5 && Tracked.Alive == 0;

        int largest = Enumerable.Range(0, 5).Select(i => new Tracked(i)).OrderByDescending(t => t.Id).First().Id;
        bool sorted = largest == 4 && Tracked.Alive == 0;

        int kept = Enumerable.Range(0, 6).Select(i => new Tracked(i)).Where(t => t.Id % 2 == 0).Count();
        bool filtered = kept == 3 && Tracked.Alive == 0;

        int groups = Enumerable.Range(0, 6).Select(i => new Tracked(i)).GroupBy(t => t.Id % 3).Count();
        return counted && sorted && filtered && groups == 3 && Tracked.Alive == 0;
    }

    static bool Buffers()
    {
        Tracked.Alive = 0;
        List<Tracked> list = new List<Tracked>();
        for (int i = 0; i < 4; i++)
        {
            list.Add(new Tracked(i));
        }

        List<Tracked> snapshot = list.OrderByDescending(t => t.Id).ToList();
        Tracked[] array = list.Where(t => t.Id > 1).ToArray();
        list.Clear();
        bool held = Tracked.Alive == 4 && snapshot[0].Id == 3 && array.Length == 2;

        snapshot = null;
        bool partly = Tracked.Alive == 2;

        array = null;
        return held && partly && Tracked.Alive == 0;
    }

    static bool Weak()
    {
        List<Tracked> list = new List<Tracked>();
        Tracked item = new Tracked(7);
        list.Add(item);
        WeakReference<Tracked> weak = new WeakReference<Tracked>(item);
        item = null;
        IEnumerable<Tracked> query = list.Where(t => t.Id == 7);
        Tracked found;
        bool alive = weak.TryGetTarget(out found) && found.Id == 7;
        found = null;
        list.Clear();
        // The query holds the list, not its elements.
        return alive && !weak.TryGetTarget(out found) && !query.Any();
    }

    static bool Deferred()
    {
        Tracked.Alive = 0;
        List<int> ids = new List<int>();
        ids.Add(1);
        IEnumerable<Tracked> lazy = ids.Select(i => new Tracked(i));
        bool none = Tracked.Alive == 0;
        int total = 0;
        foreach (Tracked t in lazy)
        {
            total += t.Id;
        }

        bool each = total == 1 && Tracked.Alive == 0;
        ids.Add(2);
        int again = lazy.Count();
        return none && each && again == 2 && Tracked.Alive == 0;
    }
}
