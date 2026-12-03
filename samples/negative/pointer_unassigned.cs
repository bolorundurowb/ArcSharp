class Program
{
    static unsafe void Main()
    {
        int value;
        int* pointer = &value;
        Console.WriteLine(*pointer);
    }
}
