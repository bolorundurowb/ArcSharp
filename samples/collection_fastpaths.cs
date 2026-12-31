using System.Collections;
using System.Collections.Generic;
using System.Linq;

class CollisionKey
{
    public static int Hashes;
    public static int Equalities;
    public int Id;

    public CollisionKey(int id) { Id = id; }

    public override int GetHashCode()
    {
        Hashes++;
        return 1;
    }

    public override bool Equals(object other)
    {
        Equalities++;
        return other is CollisionKey key && key.Id == Id;
    }
}

class AbsoluteComparer : IEqualityComparer<int>
{
    public bool Equals(int left, int right) => Math.Abs(left) == Math.Abs(right);
    public int GetHashCode(int value) => Math.Abs(value);
}

class OneShot : IEnumerable<int>
{
    public int Enumerations;
    public int Disposals;
    public int Moves;
    public bool Fail;

    public IEnumerator<int> GetEnumerator()
    {
        Enumerations++;
        if (Enumerations != 1)
        {
            throw new InvalidOperationException("repeated enumeration");
        }

        return new OneShotEnumerator(this);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

class OneShotEnumerator : IEnumerator<int>
{
    private readonly OneShot _owner;
    private int _position;

    public OneShotEnumerator(OneShot owner) { _owner = owner; }

    public int Current => _position;
    object IEnumerator.Current
    {
        get { throw new NotSupportedException(); }
    }

    public bool MoveNext()
    {
        _owner.Moves++;
        if (_owner.Fail && _position == 1)
        {
            throw new InvalidOperationException("move failed");
        }

        if (_position == 3)
        {
            return false;
        }

        _position++;
        return true;
    }

    public void Reset() { throw new NotSupportedException(); }
    public void Dispose() { _owner.Disposals++; }
}

class KnownCollection : ICollection<int>
{
    public int Copies;
    public int Enumerations;
    public int ContainsCalls;
    public bool Fail;
    public int Count => 3;
    public bool IsReadOnly => true;

    public void CopyTo(int[] array, int index)
    {
        Copies++;
        array[index] = 1;
        if (Fail)
        {
            throw new InvalidOperationException("copy failed");
        }

        array[index + 1] = 2;
        array[index + 2] = 3;
    }

    public bool Contains(int value)
    {
        ContainsCalls++;
        return value >= 1 && value <= 3;
    }

    public IEnumerator<int> GetEnumerator()
    {
        Enumerations++;
        throw new InvalidOperationException("unexpected enumeration");
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public void Add(int value) { throw new NotSupportedException(); }
    public void Clear() { throw new NotSupportedException(); }
    public bool Remove(int value) { throw new NotSupportedException(); }
}

class KnownList : IReadOnlyList<int>
{
    public int Count => 3;
    public int this[int index] => (index + 1) * 10;
    public IEnumerator<int> GetEnumerator() { throw new InvalidOperationException("unexpected enumeration"); }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

class Box
{
    public int Value;
    public Box(int value) { Value = value; }
}

class Program
{
    static void Require(bool value)
    {
        if (!value)
        {
            throw new InvalidOperationException("collection fast-path mismatch");
        }
    }

    static void Main()
    {
        var set = new HashSet<CollisionKey>();
        Require(set.Add(new CollisionKey(1)) && set.Add(new CollisionKey(2)) && set.Add(new CollisionKey(3)));
        Require(!set.Add(new CollisionKey(1)) && set.Count == 3);
        Require(CollisionKey.Hashes == 4 && CollisionKey.Equalities == 6);

        var known = new KnownCollection();
        Require(known.Count() == 3 && known.LongCount() == 3 && known.Any() && known.Contains(2));
        Require(Enumerable.Contains(known, 2) && known.ContainsCalls == 2);
        int[] items = known.ToArray();
        List<int> copied = known.ToList();
        Require(items.Length == 3 && items[1] == 2 && copied.Count == 3 && copied[2] == 3);
        Require(known.Enumerations == 0 && known.Copies == 2);
        known.Fail = true;
        bool copyThrew = false;
        try { known.ToArray(); }
        catch (InvalidOperationException) { copyThrew = true; }
        Require(copyThrew && known.Enumerations == 0 && known.Copies == 3);

        var indexed = new KnownList();
        Require(indexed.Count() == 3 && indexed.Any() && indexed.First() == 10 && indexed.Last() == 30);
        Require(indexed.ElementAt(1) == 20 && indexed.ElementAtOrDefault(3) == 0);
        Require(indexed.ToArray()[2] == 30 && indexed.ToList()[0] == 10);

        Box[] boxes = new Box[2];
        boxes[0] = new Box(1);
        boxes[1] = new Box(2);
        IEnumerable<Box> sequence = boxes;
        Require(sequence.Count() == 2 && sequence.Any() && sequence.First().Value == 1 && sequence.Last().Value == 2);
        Box[] snapshot = sequence.ToArray();
        List<Box> list = sequence.ToList();
        boxes[0] = new Box(3);
        Require(sequence.ElementAt(0).Value == 3 && snapshot[0].Value == 1 && list[0].Value == 1);
        list[0] = new Box(4);
        Require(snapshot[0].Value == 1 && boxes[0].Value == 3);
        Require(copied.Contains(-2, new AbsoluteComparer()) && !copied.Contains(-2));

        IEnumerable<int> empty = new int[0];
        Require(!empty.Any() && empty.Count() == 0 && empty.LongCount() == 0 && empty.FirstOrDefault() == 0
            && empty.LastOrDefault() == 0 && empty.ElementAtOrDefault(0) == 0 && empty.ElementAtOrDefault(-1) == 0
            && empty.ToArray().Length == 0 && empty.ToList().Count == 0);
        int errors = 0;
        try { empty.First(); }
        catch (InvalidOperationException) { errors++; }
        try { empty.Last(); }
        catch (InvalidOperationException) { errors++; }
        try { empty.ElementAt(0); }
        catch (ArgumentOutOfRangeException) { errors++; }
        IEnumerable<int> missing = null;
        try { missing.Any(); }
        catch (ArgumentNullException) { errors++; }
        Require(errors == 4);

        var count = new OneShot();
        Require(count.Count() == 3 && count.Enumerations == 1 && count.Disposals == 1 && count.Moves == 4);
        var any = new OneShot();
        Require(any.Any() && any.Enumerations == 1 && any.Disposals == 1 && any.Moves == 1);
        var singleUse = new OneShot();
        Require(singleUse.ToArray()[2] == 3 && singleUse.Enumerations == 1 && singleUse.Disposals == 1);
        var lazy = new OneShot();
        IEnumerable<int> pending = lazy.Where(value => value > 1);
        Require(lazy.Enumerations == 0 && pending.Count() == 2 && lazy.Enumerations == 1 && lazy.Disposals == 1);
        var failure = new OneShot();
        failure.Fail = true;
        bool moveThrew = false;
        try { failure.ToList(); }
        catch (InvalidOperationException) { moveThrew = true; }
        Require(moveThrew && failure.Enumerations == 1 && failure.Disposals == 1);
        Console.WriteLine("collection fastpaths PASS");
    }
}
