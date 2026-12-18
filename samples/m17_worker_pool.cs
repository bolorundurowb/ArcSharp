using System;
using System.Threading.Tasks;

class BaseResource
{
    public static int BaseFinalised;

    ~BaseResource()
    {
        BaseFinalised = BaseFinalised + 1;
    }
}

class DerivedResource : BaseResource
{
    public static int DerivedFinalised;
    public static int OrderCorrect;
    public string Tag;

    ~DerivedResource()
    {
        DerivedFinalised = DerivedFinalised + 1;
        if (BaseFinalised == DerivedFinalised - 1)
        {
            OrderCorrect = OrderCorrect + 1;
        }
    }
}

class Program
{
    static void Check(bool cond, string label)
    {
        if (!cond)
        {
            throw new InvalidOperationException("Failed: " + label);
        }
    }

    static async Task Main()
    {
        // 1. Concurrent Task.Run<T> work items with isolated exceptions and results.
        Task<int> t1 = Task.Run(() =>
        {
            int acc = 0;
            for (int i = 1; i <= 1000; i++)
            {
                acc = acc + i;
            }

            return acc;
        });

        Task<string> t2 = Task.Run(() =>
        {
            var r = new DerivedResource { Tag = "worker-owned" };
            return r.Tag;
        });

        Task<int> tFail = Task.Run<int>(() =>
        {
            throw new InvalidOperationException("worker boom");
        });

        int sum = await t1;
        string tag = await t2;
        Check(sum == 500500, "t1 sum");
        Check(tag == "worker-owned", "t2 tag");

        bool caught = false;
        try
        {
            int ignored = await tFail;
        }
        catch (InvalidOperationException ex)
        {
            caught = ex.Message == "worker boom";
        }

        Check(caught, "exception propagated from worker");

        // 2. Fire-and-forget queued work drained cleanly at shutdown before arc_report().
        int[] sink = new int[1];
        Task background = Task.Run(() =>
        {
            int x = 0;
            for (int i = 0; i < 5000; i++)
            {
                x = x + 1;
            }

            sink[0] = x;
        });

        await Task.WhenAll(background, Task.CompletedTask);
        Check(sink[0] == 5000, "background work completed");
        Check(DerivedResource.DerivedFinalised == 1 && BaseResource.BaseFinalised == 1 && DerivedResource.OrderCorrect == 1, "derived-before-base finaliser on worker");

        Console.WriteLine("m17_worker_pool PASS sum=" + sum.ToString());
    }
}
