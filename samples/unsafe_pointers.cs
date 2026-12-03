class PinnedValue
{
    public int Value;
    public static int Finalised;

    ~PinnedValue()
    {
        Finalised = Value;
    }
}

class UnsafePointers
{
    static unsafe void Main()
    {
        int local = 2;
        int* stack = &local;
        *stack += 3;

        var instance = new PinnedValue();
        bool pinnedInBody = false;
        try
        {
            fixed (int* field = &instance.Value)
            {
                instance = null;
                *field = 7;
                pinnedInBody = PinnedValue.Finalised == 0;

                throw new Exception();
            }
        }
        catch (Exception)
        {
            if (!pinnedInBody || PinnedValue.Finalised != 7)
            {
                Console.WriteLine("incorrect finalisation");
                return;
            }
        }

        int[] array = new int[3];
        array[1] = 20;
        fixed (int* items = array)
        {
            array = null;
            items[1] += *stack;
            int offset = 2;
            *(items + offset) = *(items - -1) + 1;
            if (items[2] != 26)
            {
                Console.WriteLine("incorrect pointer arithmetic");
                return;
            }
            try
            {
                Console.WriteLine(items[-1]);
                return;
            }
            catch (IndexOutOfRangeException)
            {
                // The offset must be rejected even when ordinary array checks are disabled.
            }
        }

        int[] single = new int[1];
        fixed (int* element = &single[0])
        {
            *element = 42;
            if (*element != 42)
            {
                Console.WriteLine("incorrect element address");
                return;
            }
        }

        Console.WriteLine("unsafe pointers PASS");
    }
}
