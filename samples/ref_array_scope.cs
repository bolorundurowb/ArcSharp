struct Entry
{
    public string Name;
}

class Program
{
    static int _indexCalls;

    static int Index()
    {
        _indexCalls++;
        return 0;
    }

    static void Increment(ref int value)
    {
        value++;
    }

    static int ReturnFromScope()
    {
        ref int value = ref (new int[1])[0];
        value = 6;
        return value;
    }

    static void Main()
    {
        int[] array = new int[2];
        array[0] = 10;
        var original = new WeakReference<int[]>(array);
        {
            ref int value = ref array[Index()];
            array = null;
            if (!original.TryGetTarget(out array))
            {
                return;
            }

            array = null;
            Increment(ref value);
            value += 2;
            if (value != 13 || _indexCalls != 1)
            {
                return;
            }
        }

        if (original.TryGetTarget(out array))
        {
            return;
        }

        var unwound = new WeakReference<int[]>(null);
        try
        {
            array = new int[1];
            array[0] = 2;
            unwound.SetTarget(array);
            ref readonly int value = ref array[0];
            array = null;
            if (value == 2)
            {
                throw new InvalidOperationException();
            }
        }
        catch (InvalidOperationException)
        {
            if (unwound.TryGetTarget(out array))
            {
                return;
            }
        }

        try
        {
            ref int missing = ref (new int[0])[0];
            return;
        }
        catch (IndexOutOfRangeException)
        {
        }

        var entries = new Entry[1];
        ref Entry entry = ref entries[0];
        Entry replacement = default;
        replacement.Name = "kept";
        entry = replacement;
        entries = null;

        if (entry.Name == "kept" && ReturnFromScope() == 6)
        {
            Console.WriteLine("array ref local PASS");
        }
    }
}
