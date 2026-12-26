using System.Collections.Generic;

namespace System.IO
{
    public static class Directory
    {
        public static bool Exists(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            return NativeIO.DirectoryExists(path) != 0;
        }

        public static void CreateDirectory(string path)
        {
            if (path == null)
            {
                throw new ArgumentNullException("path");
            }

            if (path.Length == 0)
            {
                throw new ArgumentException("Path cannot be empty.");
            }

            if (NativeIO.CreateDirectory(path) < 0)
            {
                NativeIO.ThrowForError(NativeIO.LastError(), path);
            }
        }

        public static string GetCurrentDirectory()
        {
            string path = NativeIO.GetCurrentDirectory();
            if (path == null)
            {
                NativeIO.ThrowForError(NativeIO.LastError(), ".");
            }

            return path;
        }

        public static void SetCurrentDirectory(string path)
        {
            if (path == null)
            {
                throw new ArgumentNullException("path");
            }

            if (path.Length == 0)
            {
                throw new ArgumentException("Path cannot be empty.");
            }

            if (NativeIO.SetCurrentDirectory(path) < 0)
            {
                NativeIO.ThrowForError(NativeIO.LastError(), path);
            }
        }

        public static void Move(string sourceDirName, string destDirName)
        {
            if (sourceDirName == null)
            {
                throw new ArgumentNullException("sourceDirName");
            }

            if (destDirName == null)
            {
                throw new ArgumentNullException("destDirName");
            }

            if (NativeIO.MoveDirectory(sourceDirName, destDirName) < 0)
            {
                NativeIO.ThrowForError(NativeIO.LastError(), sourceDirName);
            }
        }

        public static void Delete(string path)
        {
            Delete(path, false);
        }

        public static void Delete(string path, bool recursive)
        {
            if (path == null)
            {
                throw new ArgumentNullException("path");
            }

            if (path.Length == 0)
            {
                throw new ArgumentException("Path cannot be empty.");
            }

            if (recursive && Exists(path))
            {
                string[] files = GetFiles(path);
                for (int i = 0; i < files.Length; i++)
                {
                    File.Delete(files[i]);
                }

                string[] dirs = GetDirectories(path);
                for (int i = 0; i < dirs.Length; i++)
                {
                    Delete(dirs[i], true);
                }
            }

            if (NativeIO.DeleteDirectory(path) < 0)
            {
                NativeIO.ThrowForError(NativeIO.LastError(), path);
            }
        }

        public static string[] GetFiles(string path)
        {
            return ListEntries(path, 0);
        }

        public static string[] GetDirectories(string path)
        {
            return ListEntries(path, 1);
        }

        public static string[] GetFileSystemEntries(string path)
        {
            return ListEntries(path, 2);
        }

        public static IEnumerable<string> EnumerateFiles(string path)
        {
            string[] items = GetFiles(path);
            for (int i = 0; i < items.Length; i++)
            {
                yield return items[i];
            }
        }

        public static IEnumerable<string> EnumerateDirectories(string path)
        {
            string[] items = GetDirectories(path);
            for (int i = 0; i < items.Length; i++)
            {
                yield return items[i];
            }
        }

        public static IEnumerable<string> EnumerateFileSystemEntries(string path)
        {
            string[] items = GetFileSystemEntries(path);
            for (int i = 0; i < items.Length; i++)
            {
                yield return items[i];
            }
        }

        private static string[] ListEntries(string path, int kind)
        {
            if (path == null)
            {
                throw new ArgumentNullException("path");
            }

            if (path.Length == 0)
            {
                throw new ArgumentException("Path cannot be empty.");
            }

            string[] names = NativeIO.ListDirectory(path, kind);
            if (names == null)
            {
                NativeIO.ThrowForError(NativeIO.LastError(), path);
            }

            string[] fullPaths = new string[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                fullPaths[i] = Path.Combine(path, names[i]);
            }

            return fullPaths;
        }
    }
}
