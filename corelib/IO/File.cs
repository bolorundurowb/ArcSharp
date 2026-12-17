using System.Collections.Generic;
using System.Text;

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
    }
}
