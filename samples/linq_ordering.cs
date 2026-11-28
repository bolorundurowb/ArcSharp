using System;
using System.Collections.Generic;
using System.Linq;

class Version : IComparable<Version>
{
    public int Major;
    public int Minor;
    public Version(int major, int minor) { Major = major; Minor = minor; }

    public int CompareTo(Version other)
    {
        return Major != other.Major ? Major - other.Major : Minor - other.Minor;
    }

    public override string ToString() { return Major + "." + Minor; }
}

class Entry
{
    public string Name;
    public int Group;
    public Entry(string name, int group) { Name = name; Group = group; }
}

class ByLength : IComparer<string>
{
    public int Compare(string left, string right) { return left.Length - right.Length; }
}

enum Level { Low, Mid, High }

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
        Console.WriteLine(Primitives() && Strings() && Classes() && ThenBy() && Stability() && Comparers() && Reordering()
            ? "linq ordering PASS" : "linq ordering FAIL");
    }

    static bool Primitives()
    {
        List<int> xs = new List<int>();
        xs.Add(5); xs.Add(-2); xs.Add(9); xs.Add(0); xs.Add(5);
        List<long> longs = new List<long>();
        longs.Add(3000000000L); longs.Add(-1L); longs.Add(2L);
        List<char> letters = new List<char>();
        letters.Add('c'); letters.Add('a'); letters.Add('b');
        List<bool> flags = new List<bool>();
        flags.Add(true); flags.Add(false); flags.Add(true);
        List<Level> levels = new List<Level>();
        levels.Add(Level.High); levels.Add(Level.Low); levels.Add(Level.Mid);
        return Text(xs.OrderBy(x => x)) == "-2,0,5,5,9"
            && Text(xs.OrderByDescending(x => x)) == "9,5,5,0,-2"
            && Text(longs.OrderBy(x => x)) == "-1,2,3000000000"
            && Text(letters.OrderBy(c => c)) == "a,b,c"
            && Text(flags.OrderBy(f => f)) == "False,True,True"
            && Text(levels.OrderBy(l => l)) == "0,1,2"
            && xs.Min() == -2 && xs.Max() == 9;
    }

    static bool Strings()
    {
        List<string> words = new List<string>();
        words.Add("pear"); words.Add("Apple"); words.Add("fig"); words.Add("apple"); words.Add("");
        return Text(words.OrderBy(w => w)) == "Apple,apple,fig,pear"
            && Text(words.OrderByDescending(w => w)) == "pear,fig,apple,Apple,"
            && Text(words.OrderBy(w => w.Length)) == "fig,pear,Apple,apple";
    }

    static bool Classes()
    {
        List<Version> versions = new List<Version>();
        versions.Add(new Version(2, 1)); versions.Add(new Version(1, 9)); versions.Add(new Version(2, 0)); versions.Add(null);
        return Text(versions.OrderBy(v => v)) == "1.9,2.0,2.1"
            && Text(versions.OrderByDescending(v => v)) == "2.1,2.0,1.9,"
            && versions.Where(v => v != null).Min().ToString() == "1.9"
            && versions.Where(v => v != null).Max().ToString() == "2.1";
    }

    static bool ThenBy()
    {
        List<Entry> entries = new List<Entry>();
        entries.Add(new Entry("d", 2)); entries.Add(new Entry("b", 1)); entries.Add(new Entry("c", 2)); entries.Add(new Entry("a", 1));
        return Text(entries.OrderBy(e => e.Group).ThenBy(e => e.Name).Select(e => e.Name)) == "a,b,c,d"
            && Text(entries.OrderBy(e => e.Group).ThenByDescending(e => e.Name).Select(e => e.Name)) == "b,a,d,c"
            && Text(entries.OrderByDescending(e => e.Group).ThenBy(e => e.Name).Select(e => e.Name)) == "c,d,a,b"
            && Text(entries.OrderBy(e => e.Group).ThenBy(e => e.Name).ThenBy(e => e.Group).Select(e => e.Name)) == "a,b,c,d";
    }

    static bool Stability()
    {
        List<Entry> entries = new List<Entry>();
        entries.Add(new Entry("first", 1)); entries.Add(new Entry("second", 0)); entries.Add(new Entry("third", 1)); entries.Add(new Entry("fourth", 0));
        return Text(entries.OrderBy(e => e.Group).Select(e => e.Name)) == "second,fourth,first,third"
            && Text(entries.OrderByDescending(e => e.Group).Select(e => e.Name)) == "first,third,second,fourth";
    }

    static bool Comparers()
    {
        List<string> words = new List<string>();
        words.Add("ccc"); words.Add("a"); words.Add("bb"); words.Add("d");
        return Text(words.OrderBy(w => w, new ByLength())) == "a,d,bb,ccc"
            && Text(words.OrderByDescending(w => w, new ByLength())) == "ccc,bb,a,d"
            && Text(words.OrderBy(w => w.Length > 1 ? 1 : 0).ThenBy(w => w, new ByLength()).ThenBy(w => w)) == "a,d,bb,ccc";
    }

    static bool Reordering()
    {
        List<int> xs = new List<int>();
        xs.Add(3); xs.Add(1); xs.Add(2);
        IOrderedEnumerable<int> ordered = xs.OrderBy(x => x);
        xs.Add(0);
        // The sort runs when the sequence is enumerated, so it sees the later element.
        return Text(ordered) == "0,1,2,3" && Text(ordered.Reverse()) == "3,2,1,0" && Text(ordered.Take(2)) == "0,1";
    }
}
