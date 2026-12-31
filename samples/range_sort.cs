using System.Collections.Generic;

class Entry : IComparable<Entry>
{
    public int Id;
    public int Key;

    public Entry(int id, int key)
    {
        Id = id;
        Key = key;
    }

    public int CompareTo(Entry other) => Key - other.Key;
}

class ReverseEntryComparer : IComparer<Entry>
{
    public int Compare(Entry left, Entry right) => right.Key - left.Key;
}

class ThrowingEntryComparer : IComparer<Entry>
{
    private int _calls;

    public int Compare(Entry left, Entry right)
    {
        _calls++;
        if (_calls == 9)
        {
            throw new InvalidOperationException("comparison failed");
        }

        return right.Key - left.Key;
    }
}

class Program
{
    static void Require(bool condition)
    {
        if (!condition)
        {
            throw new InvalidOperationException("range sort mismatch");
        }
    }

    static void CheckPermutation(Entry[] values)
    {
        bool[] seen = new bool[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            Entry value = values[i];
            Require(value != null && value.Id >= 0 && value.Id < values.Length && !seen[value.Id]);
            seen[value.Id] = true;
        }
    }

    static void Main()
    {
        int[] emptyArray = new int[0];
        Array.Sort(emptyArray);
        var emptyList = new List<int>(32);
        emptyList.Sort();
        Require(emptyList.Count == 0 && emptyList.Capacity == 32);

        int[] values = new int[6];
        values[0] = 1;
        values[1] = 1;
        for (int i = 2; i < values.Length; i++)
        {
            values[i] = i;
        }
        Array.Sort(values, (IComparer<int>)null);
        Array.Reverse(values);
        Array.Sort(values);
        Require(values[0] == 1 && values[1] == 1 && values[2] == 2 && values[5] == 5);

        Entry[] entries = new Entry[12];
        var list = new List<Entry>(32);
        for (int i = 0; i < entries.Length; i++)
        {
            Entry entry = new Entry(i, (i * 3) % 7);
            entries[i] = entry;
            list.Add(entry);
        }

        Array.Sort(entries, new ReverseEntryComparer());
        CheckPermutation(entries);
        for (int i = 1; i < entries.Length; i++)
        {
            Require(entries[i - 1].Key >= entries[i].Key);
        }

        IEnumerator<Entry> iterator = list.GetEnumerator();
        Require(iterator.MoveNext());
        list.Sort();
        bool invalidated = false;
        try { iterator.MoveNext(); }
        catch (InvalidOperationException) { invalidated = true; }
        iterator.Dispose();
        Require(invalidated && list.Count == 12 && list.Capacity == 32);
        for (int i = 1; i < list.Count; i++)
        {
            Require(list[i - 1].Key <= list[i].Key);
        }
        CheckPermutation(list.ToArray());

        Array.Reverse(entries);
        bool arrayThrew = false;
        try { Array.Sort(entries, new ThrowingEntryComparer()); }
        catch (InvalidOperationException) { arrayThrew = true; }
        Require(arrayThrew);
        CheckPermutation(entries);

        IEnumerator<Entry> failedIterator = list.GetEnumerator();
        bool listThrew = false;
        try { list.Sort(new ThrowingEntryComparer()); }
        catch (InvalidOperationException) { listThrew = true; }
        Require(listThrew && list.Count == 12 && list.Capacity == 32);
        CheckPermutation(list.ToArray());
        bool failedInvalidated = false;
        try { failedIterator.MoveNext(); }
        catch (InvalidOperationException) { failedInvalidated = true; }
        failedIterator.Dispose();
        Require(failedInvalidated);
        list.Sort(new ReverseEntryComparer());
        for (int i = 1; i < list.Count; i++)
        {
            Require(list[i - 1].Key >= list[i].Key);
        }

        list.Add(new Entry(12, -1));
        Require(list.Count == 13 && list[12].Id == 12);
        Console.WriteLine("range sort PASS");
    }
}
