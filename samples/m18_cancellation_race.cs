using System.Threading;
using System.Threading.Tasks;

class CancelWork
{
    public CancellationTokenSource Source;

    public void Run()
    {
        Source.Cancel();
    }
}

class Program
{
    static async Task Main()
    {
        for (int i = 0; i < 20; i++)
        {
            using (CancellationTokenSource source = new CancellationTokenSource())
            {
                Task delay = Task.Delay(1, source.Token);
                CancelWork work = new CancelWork();
                work.Source = source;
                Task worker = Task.Run(work.Run);
                bool cancelled = false;
                try
                {
                    await delay;
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                }
                await worker;
                if (!delay.IsCompleted || delay.IsCanceled != cancelled)
                {
                    throw new Exception("completion race");
                }
            }
        }
        Console.WriteLine("m18 cancellation race PASS");
    }
}
