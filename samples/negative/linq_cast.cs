// Expected: CS1061, because Cast is not in the LINQ surface.
using System;
using System.Collections.Generic;
using System.Linq;

class Program
{
    static void Main()
    {
        var values = new List<int>();
        values.Add(1);
        Console.WriteLine(values.Cast<long>().Count());
    }
}
