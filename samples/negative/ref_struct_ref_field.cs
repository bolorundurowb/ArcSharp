ref struct View
{
    public ref int Value;
}

class Program
{
    static View Escape()
    {
        View result = default;
        int local = 1;
        result.Value = ref local;
        return result;
    }

    static void Main()
    {
    }
}
