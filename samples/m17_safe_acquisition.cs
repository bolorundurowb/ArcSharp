using System;
using System.Threading.Tasks;

class Tracked
{
    public static int WeakFailedInFinaliser;
    public string Name;
    public WeakReference<Tracked> SelfWeak;

    ~Tracked()
    {
        if (SelfWeak != null && !SelfWeak.TryGetTarget(out Tracked alive))
        {
            WeakFailedInFinaliser = WeakFailedInFinaliser + 1;
        }
    }
}

class SharedBox
{
    public Tracked Current;
    public Tracked[] Slots;
}

class Program
{
    static Tracked s_slot;

    static void Check(bool cond, string label)
    {
        if (!cond)
        {
            throw new InvalidOperationException("Failed: " + label);
        }
    }

    static async Task Main()
    {
        var box = new SharedBox { Slots = new Tracked[2] };
        var first = new Tracked { Name = "first" };
        var weakFirst = new WeakReference<Tracked>(first);
        first.SelfWeak = weakFirst;
        box.Current = first;
        box.Slots[0] = first;
        s_slot = first;

        // Release local so only shared slots hold 'first'.
        first = null;

        string observed = await Task.Run(() =>
        {
            // Read shared field, array slot, and static slot while replacing them.
            Tracked a = box.Current;
            Tracked b = box.Slots[0];
            Tracked c = s_slot;
            Check(a.Name == "first" && b.Name == "first" && c.Name == "first", "shared loads");

            var replacement = new Tracked { Name = "second" };
            box.Current = replacement;
            box.Slots[0] = replacement;
            s_slot = replacement;

            // Weak promotion still succeeds while locals a/b/c hold 'first' alive.
            Check(weakFirst.TryGetTarget(out Tracked promoted) && promoted.Name == "first", "weak promote live");
            return box.Current.Name + ":" + s_slot.Name;
        });

        // After locals in Task.Run released 'first', its finaliser ran and saw SelfWeak fail to promote.
        Check(!weakFirst.TryGetTarget(out Tracked dead), "weak dead after release");
        Check(Tracked.WeakFailedInFinaliser == 1, "weak promotion rejected during finalisation");

        s_slot = null;
        Check(observed == "second:second", "observed replacement");
        Console.WriteLine("m17_safe_acquisition PASS observed=" + observed);
    }
}
