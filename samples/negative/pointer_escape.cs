class Program
{
    static unsafe int* Escape()
    {
        int value = 0;
        return &value;
    }

    static void Main() { }
}
