class Program
{
    int _value = 0;

    static unsafe void Main()
    {
        var instance = new Program();
        fixed (int* pointer = &instance._value)
        {
            Console.WriteLine(pointer[1]);
        }
    }
}
