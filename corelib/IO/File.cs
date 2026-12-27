using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO
{
    public static class File
    {
        public static bool Exists(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            return NativeIO.FileExists(path) != 0;
        }

        public static FileStream Open(string path, FileMode mode)
        {
            return new FileStream(path, mode);
        }

        public static FileStream Open(string path, FileMode mode, FileAccess access)
        {
            return new FileStream(path, mode, access);
        }

        public static FileStream OpenRead(string path)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read);
        }

        public static FileStream OpenWrite(string path)
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write);
        }

        public static FileStream Create(string path)
        {
            return new FileStream(path, FileMode.Create, FileAccess.ReadWrite);
        }

        public static StreamReader OpenText(string path)
        {
            return new StreamReader(path);
        }

        public static StreamWriter CreateText(string path)
        {
            return new StreamWriter(path, false);
        }

        public static StreamWriter AppendText(string path)
        {
            return new StreamWriter(path, true);
        }

        public static byte[] ReadAllBytes(string path)
        {
            using (var stream = OpenRead(path))
            {
                long len = stream.Length;
                byte[] buffer = new byte[(int)len];
                int offset = 0;
                while (offset < buffer.Length)
                {
                    int read = stream.Read(buffer, offset, buffer.Length - offset);
                    if (read == 0)
                    {
                        break;
                    }

                    offset += read;
                }

                return buffer;
            }
        }

        public static void WriteAllBytes(string path, byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException("bytes");
            }

            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write))
            {
                stream.Write(bytes, 0, bytes.Length);
            }
        }

        public static string ReadAllText(string path)
        {
            return ReadAllText(path, Encoding.UTF8);
        }

        public static string ReadAllText(string path, Encoding encoding)
        {
            using (var reader = new StreamReader(path, encoding))
            {
                return reader.ReadToEnd();
            }
        }

        public static void WriteAllText(string path, string contents)
        {
            WriteAllText(path, contents, Encoding.UTF8);
        }

        public static void WriteAllText(string path, string contents, Encoding encoding)
        {
            using (var writer = new StreamWriter(path, false, encoding))
            {
                if (contents != null)
                {
                    writer.Write(contents);
                }
            }
        }

        public static string[] ReadAllLines(string path)
        {
            var lines = new List<string>();
            using (var reader = new StreamReader(path))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    lines.Add(line);
                }
            }

            string[] result = new string[lines.Count];
            for (int i = 0; i < lines.Count; i++)
            {
                result[i] = lines[i];
            }

            return result;
        }

        public static void Copy(string sourceFileName, string destFileName)
        {
            Copy(sourceFileName, destFileName, false);
        }

        public static void Copy(string sourceFileName, string destFileName, bool overwrite)
        {
            if (sourceFileName == null)
            {
                throw new ArgumentNullException("sourceFileName");
            }

            if (destFileName == null)
            {
                throw new ArgumentNullException("destFileName");
            }

            if (!overwrite && Exists(destFileName))
            {
                throw new IOException("The destination file already exists.");
            }

            using (var source = OpenRead(sourceFileName))
            using (var destination = new FileStream(destFileName, overwrite ? FileMode.OpenOrCreate : FileMode.CreateNew, FileAccess.Write))
            {
                if (overwrite)
                {
                    int same = NativeIO.SameFile(source.Handle, destination.Handle);
                    if (same != 0)
                    {
                        throw new IOException("Cannot copy a file onto itself or determine file identity.");
                    }

                    destination.SetLength(0);
                }

                source.CopyTo(destination);
            }
        }

        public static void Move(string sourceFileName, string destFileName)
        {
            Move(sourceFileName, destFileName, false);
        }

        public static void Move(string sourceFileName, string destFileName, bool overwrite)
        {
            if (sourceFileName == null)
            {
                throw new ArgumentNullException("sourceFileName");
            }

            if (destFileName == null)
            {
                throw new ArgumentNullException("destFileName");
            }

            int rc = NativeIO.MoveFile(sourceFileName, destFileName, overwrite);
            if (rc == -2)
            {
                Copy(sourceFileName, destFileName, overwrite);
                Delete(sourceFileName);
                return;
            }

            if (rc < 0)
            {
                NativeIO.ThrowForError(NativeIO.LastError(), sourceFileName);
            }
        }

        public static void AppendAllText(string path, string contents)
        {
            AppendAllText(path, contents, Encoding.UTF8);
        }

        public static void AppendAllText(string path, string contents, Encoding encoding)
        {
            using (var writer = new StreamWriter(path, true, encoding))
            {
                if (contents != null)
                {
                    writer.Write(contents);
                }
            }
        }

        public static void AppendAllBytes(string path, byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException("bytes");
            }

            using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write))
            {
                stream.Write(bytes, 0, bytes.Length);
            }
        }

        public static void Delete(string path)
        {
            if (path == null)
            {
                throw new ArgumentNullException("path");
            }

            if (path.Length == 0)
            {
                throw new ArgumentException("Path cannot be empty.");
            }

            if (NativeIO.DeleteFile(path) < 0)
            {
                NativeIO.ThrowForError(NativeIO.LastError(), path);
            }
        }

        public static Task<byte[]> ReadAllBytesAsync(string path)
        {
            return ReadAllBytesAsync(path, CancellationToken.None);
        }

        public static async Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using (var stream = OpenRead(path))
            {
                using (var memory = new MemoryStream())
                {
                    await stream.CopyToAsync(memory, 81920, cancellationToken);
                    return memory.ToArray();
                }
            }
        }

        public static Task WriteAllBytesAsync(string path, byte[] bytes)
        {
            return WriteAllBytesAsync(path, bytes, CancellationToken.None);
        }

        public static async Task WriteAllBytesAsync(string path, byte[] bytes, CancellationToken cancellationToken)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException("bytes");
            }
            cancellationToken.ThrowIfCancellationRequested();
            await using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write))
            {
                if (bytes.Length > 0)
                {
                    await stream.WriteAsync(bytes, 0, bytes.Length, cancellationToken);
                }
            }
        }

        public static Task<string> ReadAllTextAsync(string path)
        {
            return ReadAllTextAsync(path, Encoding.UTF8, CancellationToken.None);
        }

        public static Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken)
        {
            return ReadAllTextAsync(path, Encoding.UTF8, cancellationToken);
        }

        public static Task<string> ReadAllTextAsync(string path, Encoding encoding)
        {
            return ReadAllTextAsync(path, encoding, CancellationToken.None);
        }

        public static async Task<string> ReadAllTextAsync(string path, Encoding encoding, CancellationToken cancellationToken)
        {
            if (encoding == null)
            {
                throw new ArgumentNullException("encoding");
            }
            byte[] bytes = await ReadAllBytesAsync(path, cancellationToken);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                return encoding.GetString(bytes, 3, bytes.Length - 3);
            }
            return encoding.GetString(bytes);
        }

        public static Task WriteAllTextAsync(string path, string contents)
        {
            return WriteAllTextAsync(path, contents, Encoding.UTF8, CancellationToken.None);
        }

        public static Task WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken)
        {
            return WriteAllTextAsync(path, contents, Encoding.UTF8, cancellationToken);
        }

        public static Task WriteAllTextAsync(string path, string contents, Encoding encoding)
        {
            return WriteAllTextAsync(path, contents, encoding, CancellationToken.None);
        }

        public static async Task WriteAllTextAsync(string path, string contents, Encoding encoding, CancellationToken cancellationToken)
        {
            if (encoding == null)
            {
                throw new ArgumentNullException("encoding");
            }
            cancellationToken.ThrowIfCancellationRequested();
            byte[] bytes = contents == null ? new byte[0] : encoding.GetBytes(contents);
            await WriteAllBytesAsync(path, bytes, cancellationToken);
        }
    }
}
