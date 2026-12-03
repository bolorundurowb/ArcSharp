ref struct Cell
{
    public ref int Value;

    public Cell(ref int value)
    {
        Value = ref value;
    }
}

class Owner
{
    public int Value;

    public ref int Get() => ref Value;
}

class Program
{
    private static int _shared;

    static ref int Shared() => ref _shared;

    static ref T Choose<T>(bool first, ref T left, ref T right)
    {
        return ref (first ? ref left : ref right);
    }

    static ref int Make(WeakReference<Owner> weak)
    {
        Owner owner = new Owner();
        owner.Value = 5;
        weak.SetTarget(owner);
        return ref owner.Get();
    }

    static void Main()
    {
        Shared() = 8;
        int local = 7;
        ref int alias = ref local;
        alias++;
        var weak = new WeakReference<Owner>(null);
        {
            ref int managed = ref Make(weak);
            Cell cell = new Cell(ref managed);
            var copy = cell;
            cell.Value = ref _shared;
            copy.Value += 2;

            ref int chosen = ref Choose(true, ref managed, ref local);
            if (chosen != 7 || cell.Value != 8 || !weak.TryGetTarget(out Owner owner))
            {
                return;
            }

            owner = null;
        }

        if (weak.TryGetTarget(out Owner remaining))
        {
            return;
        }

        static ref int Forward(ref int item) => ref item;

        Span<int> span = stackalloc int[] { 10, 20 };
        span[1] += Shared();
        ref int element = ref Forward(ref span[1]);
        element++;
        element = ref local;
        element += 2;
        ReadOnlySpan<int> read = stackalloc[] { 29, 30 };
        int size = read.Length;
        Span<int> dynamic = stackalloc int[size];
        dynamic[0] = span[1];
        if (dynamic[0] == read[0] && dynamic.Length == 2 && local == 10)
        {
            Console.WriteLine("managed references PASS");
        }
    }
}
