class Program
{
    static unsafe void Main()
    {
        int* pointer = stackalloc int[4];
        Console.WriteLine(*pointer);
    }
}
