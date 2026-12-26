using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

class AsyncDisposal
{
    static async Task Main()
    {
        string textPath = "arc_m18_4_text.tmp";
        string bytesPath = "arc_m18_4_bytes.tmp";
        string copyPath = "arc_m18_4_copy.tmp";
        string disposePath = "arc_m18_4_dispose.tmp";
        string abandonedPath = "arc_m18_4_abandoned.tmp";
        try
        {
            await File.WriteAllTextAsync(textPath, "hello m18.4");
            string text = await File.ReadAllTextAsync(textPath);
            if (text != "hello m18.4")
            {
                throw new Exception("ReadAllTextAsync mismatch.");
            }

            byte[] payload = new byte[10];
            for (int i = 0; i < payload.Length; i++)
            {
                payload[i] = (byte)(i + 1);
            }
            await File.WriteAllBytesAsync(bytesPath, payload);
            byte[] readBack = await File.ReadAllBytesAsync(bytesPath);
            if (readBack.Length != 10 || readBack[0] != 1 || readBack[9] != 10)
            {
                throw new Exception("ReadAllBytesAsync mismatch.");
            }

            await using (var source = File.OpenRead(bytesPath))
            await using (var dest = new FileStream(copyPath, FileMode.Create, FileAccess.Write))
            {
                await source.CopyToAsync(dest, 4);
            }

            byte[] copied = await File.ReadAllBytesAsync(copyPath);
            if (copied.Length != 10 || copied[0] != 1 || copied[9] != 10)
            {
                throw new Exception("CopyToAsync mismatch.");
            }

            // Test cancellation on File.ReadAllTextAsync
            var cts = new CancellationTokenSource();
            cts.Cancel();
            bool cancelled = false;
            try
            {
                await File.ReadAllTextAsync(textPath, cts.Token);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            cts.Dispose();
            if (!cancelled)
            {
                throw new Exception("Expected cancellation on ReadAllTextAsync.");
            }

            // Test Dispose() and DisposeAsync() while a request is pending
            var disposeStream = new FileStream(disposePath, FileMode.Create, FileAccess.ReadWrite);
            Task pendingWrite = disposeStream.WriteAsync(payload, 0, payload.Length);
            await disposeStream.DisposeAsync();
            await disposeStream.DisposeAsync();
            disposeStream.Dispose();

            bool disposedRejected = false;
            try
            {
                await disposeStream.WriteAsync(payload, 0, 1);
            }
            catch (ObjectDisposedException)
            {
                disposedRejected = true;
            }
            if (!disposedRejected)
            {
                throw new Exception("Expected ObjectDisposedException after DisposeAsync.");
            }

            try
            {
                await pendingWrite;
            }
            catch (OperationCanceledException)
            {
            }

            // Test Dispose() synchronously while a request is pending
            var syncDisposeStream = new FileStream(abandonedPath, FileMode.Create, FileAccess.ReadWrite);
            Task syncPending = syncDisposeStream.WriteAsync(payload, 0, payload.Length);
            syncDisposeStream.Dispose();
            try
            {
                await syncPending;
            }
            catch (OperationCanceledException)
            {
            }

            Console.WriteLine("m18 async disposal PASS");
        }
        finally
        {
            if (File.Exists(textPath)) File.Delete(textPath);
            if (File.Exists(bytesPath)) File.Delete(bytesPath);
            if (File.Exists(copyPath)) File.Delete(copyPath);
            if (File.Exists(disposePath)) File.Delete(disposePath);
            if (File.Exists(abandonedPath)) File.Delete(abandonedPath);
        }
    }
}
