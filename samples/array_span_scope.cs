class Program
{
    static Span<int> View(WeakReference<int[]> owner)
    {
        var array = new int[3];
        owner.SetTarget(array);
        Memory<int> memory = new Memory<int>(array, 1, 2);
        return memory.Span;
    }

    static void Main()
    {
        var owner = new WeakReference<int[]>(null);
        {
            Span<int> view = View(owner);
            view.Fill(9);
            view.Slice(1).Clear();
            if (!owner.TryGetTarget(out int[] array))
            {
                return;
            }

            ReadOnlySpan<int> read = new ReadOnlySpan<int>(array, 1, 2);
            int[] values = read.ToArray();
            if (values[0] != 9 || values[1] != 0 || view.Length != 2)
            {
                return;
            }

            array = null;
        }

        if (!owner.TryGetTarget(out int[] remaining))
        {
            Console.WriteLine("array span scope PASS");
        }
    }
}
