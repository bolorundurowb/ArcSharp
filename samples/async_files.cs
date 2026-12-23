using System.IO;
using System.Threading;
using System.Threading.Tasks;

class AsyncFiles
{
    static async Task Main()
    {
        string first = "arc_async_first.tmp";
        string second = "arc_async_second.tmp";
        try
        {
            using (Stream a = new FileStream(first, FileMode.Create, FileAccess.ReadWrite))
            using (Stream b = new FileStream(second, FileMode.Create, FileAccess.ReadWrite))
            {
                byte[] data = new byte[5];
                data[0] = 9;
                data[1] = 1;
                data[2] = 2;
                data[3] = 3;
                data[4] = 8;
                if (Environment.GetEnvironmentVariable("ARC_IO_TEST_GATE") != null)
                {
                    var queuedSource = new CancellationTokenSource();
                    Task queued = a.WriteAsync(data, 0, 1, queuedSource.Token);
                    await Task.Delay(1);
                    if (queued.IsCompleted)
                    {
                        throw new Exception("Queued file work escaped the gate.");
                    }
                    bool busy = false;
                    try
                    {
                        a.Seek(0, SeekOrigin.Begin);
                    }
                    catch (InvalidOperationException)
                    {
                        busy = true;
                    }
                    queuedSource.Cancel();
                    bool queuedCancelled = false;
                    try
                    {
                        await queued;
                    }
                    catch (OperationCanceledException)
                    {
                        queuedCancelled = true;
                    }
                    queuedSource.Dispose();
                    if (!busy || !queuedCancelled || a.Position != 0)
                    {
                        throw new Exception("Queued cancellation or busy stream check failed.");
                    }
                }
                Task wa = a.WriteAsync(data, 1, 3);
                Task wb = b.WriteAsync(data, 2, 2);
                await Task.WhenAll(wa, wb);
                await a.FlushAsync();
                a.Position = 0;
                b.Position = 0;
                byte[] left = new byte[6];
                byte[] right = new byte[5];
                Task<int> ra = a.ReadAsync(left, 1, 5);
                Task<int> rb = b.ReadAsync(right, 2, 3);
                int na = await ra;
                int nb = await rb;
                int eof = await a.ReadAsync(left, 0, 1);
                var source = new CancellationTokenSource();
                source.Cancel();
                bool cancelled = false;
                try
                {
                    await b.ReadAsync(right, 0, 1, source.Token);
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                }
                source.Dispose();
                using (Stream memory = new MemoryStream())
                {
                    await memory.WriteAsync(data, 1, 3);
                    memory.Position = 0;
                    int n = await memory.ReadAsync(data, 0, 3);
                    if (na == 3 && nb == 2 && eof == 0 && left[1] == 1 && left[3] == 3 && right[2] == 2 && right[3] == 3 && cancelled && n == 3 && data[0] == 1)
                    {
                        Console.WriteLine("async files PASS");
                    }
                }
            }
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }
}
