using System.Threading;
using System.Threading.Tasks;

class Program
{
    static int _started;
    static int _gate;

    static void Work()
    {
        Interlocked.Increment(ref _started);
        while (Interlocked.CompareExchange(ref _gate, 0, 0) == 0)
        {
        }
    }

    static async Task Main()
    {
        Task[] workers = new Task[4];
        for (int i = 0; i < workers.Length; i++)
        {
            workers[i] = Task.Run(Work);
        }
        while (Interlocked.CompareExchange(ref _started, 0, 0) != 4)
        {
            await Task.Yield();
        }
        await Task.Delay(10);
        Interlocked.Exchange(ref _gate, 1);
        await Task.WhenAll(workers);
        Console.WriteLine("m18 busy workers PASS");
    }
}
