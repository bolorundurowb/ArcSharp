class Program
{
    static unsafe void Main()
    {
        int value = 0;
        int* pointer = &value;
        Console.WriteLine((long)pointer);
    }
}
