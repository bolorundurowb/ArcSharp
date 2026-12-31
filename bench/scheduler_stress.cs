using System;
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
    static int Inner()
    {
        return 42;
    }

    static int Outer()
    {
        Task<int> nested = Task.Run(Inner);
        return nested.GetAwaiter().GetResult();
    }

    static void Shutdown()
    {
        Console.WriteLine("checksum=42");
    }

    static void Main()
    {
        for (int i = 0; i < 100; i++)
        {
            Task<int> outer = Task.Run(Outer);
            while (!outer.IsCompleted)
            {
            }
            if (outer.GetAwaiter().GetResult() != 42)
            {
                throw new Exception("nested wait");
            }

            using (CancellationTokenSource source = new CancellationTokenSource())
            {
                Task delay = Task.Delay(1, source.Token);
                CancelWork work = new CancelWork();
                work.Source = source;
                Task cancellation = Task.Run(work.Run);
                bool cancelled = false;
                try
                {
                    delay.GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                }
                cancellation.GetAwaiter().GetResult();
                if (!delay.IsCompleted || delay.IsCanceled != cancelled)
                {
                    throw new Exception("cancellation race");
                }
            }
        }

        // Main deliberately returns while a worker can still be queued.
        Task.Run(Shutdown);
    }
}
