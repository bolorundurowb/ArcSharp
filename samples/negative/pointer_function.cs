class Program
{
    static void Target() { }

    static unsafe void Main()
    {
        delegate*<void> pointer = &Target;
        pointer();
    }
}
