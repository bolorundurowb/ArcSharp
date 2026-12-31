// A failed bounds check that no handler catches. The statement owns a new object
// when the check fails, and the accounting line still shows live=0.
class Item
{
    public int Id;
}

class Program
{
    static void Store(Item[] items, int index)
    {
        items[index] = new Item();
    }

    static void Main()
    {
        Store(new Item[2], -1);
        Console.WriteLine("not reached");
    }
}
