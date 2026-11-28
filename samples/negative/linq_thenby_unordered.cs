// Expected: CS1061, because ThenBy needs a sequence that OrderBy produced.
using System;
using System.Collections.Generic;
using System.Linq;

class Program
{
    static void Main()
    {
        var values = new List<int>();
        values.Add(1);
        Console.WriteLine(values.ThenBy(x => x).Count());
    }
}
