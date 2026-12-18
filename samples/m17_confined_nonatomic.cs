using System;

class ConfinedNode
{
    public int Value;
    public ConfinedNode Child;
}

class Program
{
    static void Main()
    {
        long total = 0;
        for (int i = 0; i < 500; i++)
        {
            var leaf = new ConfinedNode { Value = i };
            var root = new ConfinedNode { Value = i + 1, Child = leaf };
            ConfinedNode copy = root.Child;
            total = total + root.Value + copy.Value;
        }

        Console.WriteLine("m17_confined_nonatomic PASS total=" + total.ToString());
    }
}
