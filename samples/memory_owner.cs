class Program
{
    static Memory<int> Store(WeakReference<int[]> owner)
    {
        var array = new int[3];
        array[0] = 10;
        array[1] = 20;
        array[2] = 30;
        owner.SetTarget(array);
        var buffer = new Memory<int>(array);
        return buffer.Slice(1, 2);
    }

    static void Main()
    {
        var owner = new WeakReference<int[]>(null);
        Memory<int> original = Store(owner);
        Memory<int> copy = original;
        original = default;

        if (!owner.TryGetTarget(out int[] array))
        {
            return;
        }

        array = null;
        int[] values = copy.ToArray();
        if (copy.Length != 2 || values[0] != 20 || values[1] != 30)
        {
            return;
        }

        try
        {
            copy.Slice(1, 2);
            return;
        }
        catch (ArgumentOutOfRangeException)
        {
        }

        copy = default;
        if (!copy.IsEmpty || owner.TryGetTarget(out array))
        {
            return;
        }

        Console.WriteLine("memory ownership PASS");
    }
}
