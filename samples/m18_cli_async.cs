using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

class M18CliAsync
{
    static async Task Main()
    {
        string inputA = "arc_m18_5_a.tmp";
        string inputB = "arc_m18_5_b.tmp";
        string output = "arc_m18_5_out.tmp";
        try
        {
            await File.WriteAllTextAsync(inputA, "alpha=10\nbeta=20\n");
            await File.WriteAllTextAsync(inputB, "gamma=30\ndelta=40\n");

            byte[] bufA = new byte[64];
            byte[] bufB = new byte[64];
            int totalA = 0;
            int totalB = 0;

            await using (var streamA = File.OpenRead(inputA))
            await using (var streamB = File.OpenRead(inputB))
            {
                // Start reads on two independent files before awaiting either.
                Task<int> readA = streamA.ReadAsync(bufA, 0, bufA.Length);
                Task<int> readB = streamB.ReadAsync(bufB, 0, bufB.Length);
                await Task.WhenAll(readA, readB);
                totalA = await readA;
                totalB = await readB;
            }

            string textA = Encoding.UTF8.GetString(bufA, 0, totalA);
            string textB = Encoding.UTF8.GetString(bufB, 0, totalB);
            string combined = textA + textB;

            await using (var outStream = new FileStream(output, FileMode.Create, FileAccess.Write))
            {
                byte[] outBytes = Encoding.UTF8.GetBytes(combined);
                await outStream.WriteAsync(outBytes, 0, outBytes.Length);
                await outStream.FlushAsync();
            }

            string verified = await File.ReadAllTextAsync(output);
            if (verified != combined)
            {
                throw new Exception("Output mismatch.");
            }

            // Exercise cancellation handling on a convenience read.
            var cts = new CancellationTokenSource();
            cts.Cancel();
            bool cancelled = false;
            try
            {
                await File.ReadAllBytesAsync(output, cts.Token);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            cts.Dispose();

            if (!cancelled)
            {
                throw new Exception("Expected cancellation.");
            }

            Console.WriteLine("m18 cli async PASS bytes=" + (totalA + totalB));
        }
        finally
        {
            if (File.Exists(inputA)) File.Delete(inputA);
            if (File.Exists(inputB)) File.Delete(inputB);
            if (File.Exists(output)) File.Delete(output);
        }
    }
}
