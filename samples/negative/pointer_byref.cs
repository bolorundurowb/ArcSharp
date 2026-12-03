class Program
{
    static void Set(ref int value)
    {
        value = 2;
    }

    static unsafe void Main()
    {
        int value = 0;
        int* pointer = &value;
        Set(ref *pointer);
    }
}
