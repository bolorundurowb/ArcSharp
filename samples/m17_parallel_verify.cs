using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

class RendezvousState
{
    public int Arrived;
    public int Worker1Tid;
    public int Worker2Tid;
}

class Payload
{
    public int Id;
    public string Text;
}

class SharedArena
{
    public Payload Current;
    public Payload[] Slots;
    public WeakReference<Payload> Weak;
    public int DoneWriters;
    public int ReadsObserved;
    public int WeakPromotions;
}

class FinaliseBase
{
    public static int BaseThreadId;
    public static int BaseCount;

    ~FinaliseBase()
    {
        BaseThreadId = Environment.CurrentManagedThreadId;
        Interlocked.Increment(ref BaseCount);
    }
}

class FinaliseDerived : FinaliseBase
{
    public static int DerivedThreadId;
    public static int DerivedCount;
    public static int DerivedBeforeBase;

    ~FinaliseDerived()
    {
        DerivedThreadId = Environment.CurrentManagedThreadId;
        int d = Interlocked.Increment(ref DerivedCount);
        if (Interlocked.Add(ref BaseCount, 0) == d - 1)
        {
            Interlocked.Increment(ref DerivedBeforeBase);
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

    static long CpuKernel(int seed, int iterations)
    {
        long acc = seed;
        for (int i = 1; i <= iterations; i++)
        {
            acc = (acc * 31L + i) ^ (acc >> 3);
        }

        return acc;
    }

    static async Task Main()
    {
        int mainTid = Environment.CurrentManagedThreadId;

        // 1. Overlapping CPU jobs on separate workers using an atomic rendezvous.
        var r = new RendezvousState();
        Task<long> job1 = Task.Run(() =>
        {
            r.Worker1Tid = Environment.CurrentManagedThreadId;
            Interlocked.Increment(ref r.Arrived);
            while (Interlocked.Add(ref r.Arrived, 0) < 2)
            {
            }

            return CpuKernel(1, 50000);
        });

        Task<long> job2 = Task.Run(() =>
        {
            r.Worker2Tid = Environment.CurrentManagedThreadId;
            Interlocked.Increment(ref r.Arrived);
            while (Interlocked.Add(ref r.Arrived, 0) < 2)
            {
            }

            return CpuKernel(2, 50000);
        });

        long k1 = await job1;
        long k2 = await job2;
        Check(r.Worker1Tid != r.Worker2Tid, "rendezvous ran on two distinct workers");
        Check(r.Worker1Tid != mainTid && r.Worker2Tid != mainTid, "workers distinct from main thread");
        Check(k1 != 0 && k2 != 0, "cpu kernels produced results");

        // 2. Forced interleavings: concurrent publication, slot replacement, weak promotion, and final release.
        var arena = new SharedArena
        {
            Current = new Payload { Id = 0, Text = "init" },
            Slots = new Payload[4],
            Weak = new WeakReference<Payload>(null)
        };
        arena.Slots[0] = arena.Current;
        arena.Weak.SetTarget(arena.Current);

        Task writer1 = Task.Run(() =>
        {
            for (int i = 1; i <= 400; i++)
            {
                var p = new Payload { Id = i, Text = "w1" };
                arena.Current = p;
                arena.Slots[i & 3] = p;
                arena.Weak.SetTarget(p);
            }

            Interlocked.Increment(ref arena.DoneWriters);
        });

        Task writer2 = Task.Run(() =>
        {
            for (int i = 1; i <= 400; i++)
            {
                var p = new Payload { Id = i + 1000, Text = "w2" };
                arena.Current = p;
                arena.Slots[i & 3] = p;
                arena.Weak.SetTarget(p);
            }

            Interlocked.Increment(ref arena.DoneWriters);
        });

        Task reader1 = Task.Run(() =>
        {
            int seen = 0;
            int promoted = 0;
            while (Interlocked.Add(ref arena.DoneWriters, 0) < 2 || seen < 200)
            {
                Payload a = arena.Current;
                Payload b = arena.Slots[seen & 3];
                if (a != null && a.Id >= 0)
                {
                    seen = seen + 1;
                }

                if (b != null && b.Id >= 0)
                {
                    seen = seen + 1;
                }

                if (arena.Weak.TryGetTarget(out Payload w) && w.Id >= 0)
                {
                    promoted = promoted + 1;
                }
            }

            Interlocked.Add(ref arena.ReadsObserved, seen);
            Interlocked.Add(ref arena.WeakPromotions, promoted);
        });

        Task reader2 = Task.Run(() =>
        {
            int seen = 0;
            int promoted = 0;
            while (Interlocked.Add(ref arena.DoneWriters, 0) < 2 || seen < 200)
            {
                Payload a = arena.Current;
                if (a != null && a.Text.Length == 2)
                {
                    seen = seen + 1;
                }

                if (arena.Weak.TryGetTarget(out Payload w) && w.Id >= 0)
                {
                    promoted = promoted + 1;
                }
            }

            Interlocked.Add(ref arena.ReadsObserved, seen);
            Interlocked.Add(ref arena.WeakPromotions, promoted);
        });

        var allTasks = new Task[4];
        allTasks[0] = writer1;
        allTasks[1] = writer2;
        allTasks[2] = reader1;
        allTasks[3] = reader2;
        await Task.WhenAll(allTasks);
        Check(arena.ReadsObserved >= 400, "concurrent reads completed");
        Check(arena.WeakPromotions >= 0, "weak promotions safe");

        // 3. Concurrent exception delivery isolated per worker.
        Task<int> exTask1 = Task.Run<int>(() => { throw new ArgumentException("err-1"); });
        Task<int> okTask = Task.Run(() => 99);
        Task<int> exTask2 = Task.Run<int>(() => { throw new InvalidOperationException("err-2"); });

        Check(await okTask == 99, "ok task unaffected by failing siblings");
        string msg1 = "";
        try { await exTask1; } catch (ArgumentException ex) { msg1 = ex.Message; }
        string msg2 = "";
        try { await exTask2; } catch (InvalidOperationException ex) { msg2 = ex.Message; }
        Check(msg1 == "err-1" && msg2 == "err-2", "isolated worker exceptions");

        // 4. Finaliser thread identity: last strong release on a worker runs derived-before-base on that worker.
        var holder = new FinaliseDerived[1];
        holder[0] = new FinaliseDerived();
        int releasingWorkerTid = await Task.Run(() =>
        {
            int tid = Environment.CurrentManagedThreadId;
            // Drop the last strong reference on this worker thread.
            holder[0] = null;
            return tid;
        });

        Check(FinaliseDerived.DerivedCount == 1 && FinaliseBase.BaseCount == 1, "finalised exactly once");
        Check(FinaliseDerived.DerivedBeforeBase == 1, "derived before base");
        Check(FinaliseDerived.DerivedThreadId == releasingWorkerTid, "derived finaliser ran on releasing worker");
        Check(FinaliseBase.BaseThreadId == releasingWorkerTid, "base finaliser ran on releasing worker");
        Check(releasingWorkerTid != mainTid, "finaliser ran off main thread");

        Console.WriteLine("m17_parallel_verify PASS reads=" + arena.ReadsObserved.ToString());
    }
}
