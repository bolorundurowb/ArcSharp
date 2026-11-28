// Expected: ARC3001, because floating-point elements cannot be compared by a collection or by Distinct.
using System;
using System.Collections.Generic;
using System.Linq;

class Program
{
    static void Main()
    {
        var values = new List<int>();
        values.Add(1);
        Console.WriteLine(values.Select(x => x * 1.5).Distinct().Count());
    }
}
