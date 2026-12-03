struct PointerCell
{
    public int Value;
}

class UnsafePointerBounds
{
    static unsafe void Main()
    {
        PointerCell[] cells = new PointerCell[1];
        int index = -1;
        try
        {
            fixed (int* pointer = &cells[index].Value)
            {
                *pointer = 42;
            }
        }
        catch (IndexOutOfRangeException)
        {
            Console.WriteLine("pointer bounds PASS");
        }
    }
}
