using System;
using System.Collections.Generic;
using System.Linq;

class Word
{
}

struct Holder
{
    public Word Item;
}

class Descending : IComparer<int>
{
    public int Compare(int left, int right)
    {
        if (left == right)
        {
            return 0;
        }

        return left > right ? -1 : 1;
    }
}

class Program
{
    static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    static int Main()
    {
        int[] values = new int[4];
        values[0] = 3;
        values[1] = 1;
        values[2] = 2;
        values[3] = 1;
        Array.Sort(values);
        if (values[0] != 1 || values[1] != 1 || values[2] != 2 || values[3] != 3)
        {
            return Fail("sort");
        }

        int[] copy = new int[4];
        Array.Copy(values, copy, 4);
        Array.Reverse(copy);
        if (copy[0] != 3 || Array.IndexOf(values, 2) != 2)
        {
            return Fail("copy");
        }

        Array.Clear(copy, 1, 2);
        if (copy[1] != 0 || copy[2] != 0)
        {
            return Fail("clear");
        }

        Array.Resize(ref copy, 2);
        if (copy.Length != 2 || copy[0] != 3)
        {
            return Fail("resize");
        }

        if (Array.Empty<int>().Length != 0)
        {
            return Fail("empty");
        }

        int[] overlap = new int[4];
        overlap[0] = 1;
        overlap[1] = 2;
        overlap[2] = 3;
        overlap[3] = 4;
        Array.Copy(overlap, 0, overlap, 1, 3);
        if (overlap[0] != 1 || overlap[1] != 1 || overlap[2] != 2 || overlap[3] != 3)
        {
            return Fail("overlap");
        }

        Array.Copy(values, values, 4);
        int[] descending = new int[3];
        descending[0] = 1;
        descending[1] = 3;
        descending[2] = 2;
        Array.Sort(descending, new Descending());
        if (descending[0] != 3 || descending[1] != 2 || descending[2] != 1)
        {
            return Fail("comparer sort");
        }

        Holder[] holders = new Holder[2];
        holders[0].Item = new Word();
        holders[1].Item = new Word();
        Array.Copy(holders, 0, holders, 1, 1);
        Array.Clear(holders, 0, 1);
        if (holders[0].Item != null || holders[1].Item == null)
        {
            return Fail("struct copy");
        }

        Span<int> span = new Span<int>(values);
        int[] dest = new int[4];
        span.CopyTo(new Span<int>(dest));
        if (!span.SequenceEqual(new ReadOnlySpan<int>(dest)) || span.IndexOf(2) != 2)
        {
            return Fail("span");
        }

        Memory<int> memory = new Memory<int>(values);
        ReadOnlyMemory<int> readonlyMemory = memory;
        int[] copied = new int[4];
        readonlyMemory.CopyTo(new Memory<int>(copied));
        if (copied[3] != 3 || readonlyMemory.Length != 4)
        {
            return Fail("memory");
        }

        var list = new List<int>();
        list.Add(2);
        list.AddRange(values);
        list.RemoveAll(item => item == 1);
        list.Sort();
        if (list.Count != 3 || list[0] != 2 || list.Capacity < list.Count)
        {
            return Fail("list");
        }

        IList<int> contract = list;
        if (contract.Count != 3 || contract[2] != 3)
        {
            return Fail("ilist");
        }

        var map = new Dictionary<string, int>();
        if (!map.TryAdd("a", 1) || map.TryAdd("a", 2) || map.Keys.Count != 1 || map.Values.Count != 1)
        {
            return Fail("dictionary");
        }

        var set = new HashSet<int>();
        set.Add(1);
        set.Add(2);
        var other = new HashSet<int>();
        other.Add(2);
        other.Add(3);
        set.UnionWith(other);
        if (set.Count != 3 || !set.SetEquals(set))
        {
            return Fail("set");
        }

        var queue = new Queue<int>();
        queue.Enqueue(4);
        if (!queue.TryDequeue(out int queued) || queued != 4 || queue.TryPeek(out queued))
        {
            return Fail("queue");
        }

        var stack = new Stack<int>();
        stack.Push(5);
        if (!stack.TryPop(out int stacked) || stacked != 5)
        {
            return Fail("stack");
        }

        if (!values.Contains(2) || !values.SequenceEqual(dest) || values.Distinct().Count() != 3)
        {
            return Fail("linq");
        }

        if (EqualityComparer<int>.Default.Equals(1, 1) == false || Comparer<int>.Default.Compare(1, 2) >= 0)
        {
            return Fail("comparer");
        }

        var words = new List<Word>();
        words.Add(new Word());
        words.Add(new Word());
        int castCount = 0;
        foreach (Word word in words.Cast<Word>())
        {
            castCount++;
        }

        foreach (Word word in words.OfType<Word>())
        {
            castCount++;
        }

        if (castCount != 4)
        {
            return Fail("cast");
        }

        Console.WriteLine("m19 collections PASS");
        return 0;
    }
}
