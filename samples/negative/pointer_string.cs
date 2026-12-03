class Program
{
    static unsafe void Main()
    {
        fixed (char* pointer = "text")
        {
            Console.WriteLine(*pointer);
        }
    }
}
