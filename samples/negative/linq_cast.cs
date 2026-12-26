// Expected: ARC3001, because Cast requires a class element type.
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
