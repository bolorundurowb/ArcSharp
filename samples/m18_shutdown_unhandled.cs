using System.IO;
using System.Threading.Tasks;

class ShutdownUnhandled
{
    static async Task Main()
    {
        string path = "arc_m18_4_unhandled.tmp";
        byte[] data = new byte[4];
        data[0] = 42;
        var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        Task pending = stream.WriteAsync(data, 0, data.Length);
        pending = null;
        stream = null;
        await Task.Delay(1);
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        throw new InvalidOperationException("m18 shutdown unhandled");
    }
}
