using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

class Program
{
    static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    static async Task<int> Main()
    {
        string work = Path.Combine(Path.GetTempPath(), "arcsharp_m19_files_" + Path.GetRandomFileName());
        Directory.CreateDirectory(work);
        string original = Directory.GetCurrentDirectory();
        try
        {
            string source = Path.Combine(work, "source.txt");
            File.WriteAllText(source, "abcd");
            File.AppendAllText(source, "ef");
            if (!string.Equals(File.ReadAllText(source), "abcdef", StringComparison.Ordinal))
            {
                return Fail("append");
            }

            string copy = Path.Combine(work, "copy.txt");
            File.Copy(source, copy);
            try
            {
                File.Copy(source, copy);
                return Fail("copy exists");
            }
            catch (IOException)
            {
            }

            File.WriteAllText(copy, "old");
            File.Copy(source, copy, true);
            if (!string.Equals(File.ReadAllText(copy), "abcdef", StringComparison.Ordinal))
            {
                return Fail("overwrite");
            }

            string moved = Path.Combine(work, "moved.txt");
            File.Move(copy, moved);
            if (File.Exists(copy) || !File.Exists(moved))
            {
                return Fail("move");
            }

            string nested = Path.Combine(work, "nested");
            Directory.CreateDirectory(nested);
            string renamed = Path.Combine(work, "renamed");
            Directory.Move(nested, renamed);
            if (Directory.Exists(nested) || !Directory.Exists(renamed))
            {
                return Fail("directory move");
            }

            string rooted = Path.GetFullPath(source);
            if (!Path.IsPathRooted(rooted) || !string.Equals(Path.GetFileName(rooted), "source.txt", StringComparison.Ordinal))
            {
                return Fail("full path");
            }

            Directory.SetCurrentDirectory(work);
            Environment.CurrentDirectory = work;
            string relative = Path.GetFullPath("source.txt");
            if (!string.Equals(Path.GetFileName(relative), "source.txt", StringComparison.Ordinal))
            {
                return Fail("relative");
            }

            if (!string.Equals(Path.ChangeExtension("source.txt", "bak"), "source.bak", StringComparison.Ordinal))
            {
                return Fail("extension");
            }

            string child = Path.Combine(work, "renamed");
            string relativeChild = Path.GetRelativePath(work, child);
            if (!string.Equals(relativeChild, "renamed", StringComparison.Ordinal))
            {
                return Fail("relative path");
            }

            string tempFile = Path.GetTempFileName();
            if (!File.Exists(tempFile))
            {
                return Fail("temp file");
            }

            File.Delete(tempFile);
            if (File.Exists(tempFile))
            {
                return Fail("temp cleanup");
            }

            using (var stream = new FileStream(source, FileMode.Open, FileAccess.ReadWrite))
            {
                stream.SetLength(3);
                if (stream.Length != 3)
                {
                    return Fail("truncate");
                }

                stream.Position = 0;
                var memory = new MemoryStream();
                stream.CopyTo(memory);
                if (memory.Length != 3)
                {
                    return Fail("copyto");
                }

                stream.Position = 0;
                byte[] buffer = new byte[8];
                int read = await stream.ReadAsync(new Memory<byte>(buffer));
                if (read != 3 || buffer[0] != (byte)'a')
                {
                    return Fail("memory read");
                }

                int eof = stream.Read(buffer, 0, buffer.Length);
                if (eof != 0)
                {
                    return Fail("eof");
                }

                var cancelled = new CancellationTokenSource();
                cancelled.Cancel();
                try
                {
                    await stream.ReadAsync(new Memory<byte>(buffer), cancelled.Token);
                    return Fail("cancelled read");
                }
                catch (OperationCanceledException)
                {
                }

                cancelled.Dispose();
            }

            using (var output = new FileStream(Path.Combine(work, "memory.bin"), FileMode.Create, FileAccess.Write))
            {
                byte[] payload = new byte[2];
                payload[0] = 9;
                payload[1] = 8;
                await output.WriteAsync(new ReadOnlyMemory<byte>(payload));
            }

            if (File.ReadAllBytes(Path.Combine(work, "memory.bin")).Length != 2)
            {
                return Fail("memory write");
            }

            try
            {
                File.Move(Path.Combine(work, "missing.txt"), Path.Combine(work, "nope.txt"));
                return Fail("missing move");
            }
            catch (FileNotFoundException)
            {
            }

            Console.WriteLine("m19 files PASS");
            return 0;
        }
        finally
        {
            Directory.SetCurrentDirectory(original);
            if (Directory.Exists(work))
            {
                Directory.Delete(work, true);
            }
        }
    }
}
