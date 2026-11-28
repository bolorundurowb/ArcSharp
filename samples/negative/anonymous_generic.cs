// Expected: ARC3001, because an anonymous type cannot use a type parameter.
using System;

class Program
{
    static void Show<T>(T value)
    {
        var wrapped = new { value };
        Console.WriteLine(wrapped.value);
    }

    static void Main()
    {
        Show(1);
    }
}
