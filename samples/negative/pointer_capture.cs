class Program
{
    static unsafe void Main()
    {
        int value = 1;
        int* pointer = &value;
        Func<int> read = () => *pointer;
        Console.WriteLine(read());
    }
}
