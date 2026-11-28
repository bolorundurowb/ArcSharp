// Expected: ARC3001, because a class that is ordered must declare CompareTo.
using System;
using System.Collections.Generic;
using System.Linq;

class Plain
{
    public int Value;
}

class Program
{
    static void Main()
    {
        var values = new List<Plain>();
        values.Add(new Plain { Value = 1 });
        Console.WriteLine(values.OrderBy(p => p).Count());
    }
}
