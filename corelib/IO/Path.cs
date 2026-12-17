namespace System.IO
{
    public static class Path
    {
        public static char DirectorySeparatorChar => (char)NativeIO.PathSeparator();

        public static char AltDirectorySeparatorChar => '/';

        private static bool IsSeparator(char c) => c == '\\' || c == '/';

        public static bool IsPathRooted(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            if (IsSeparator(path[0]))
            {
                return true;
            }

            return path.Length >= 2 && path[1] == ':' && DirectorySeparatorChar == '\\';
        }

        public static string Combine(string path1, string path2)
        {
            if (path1 == null)
            {
                throw new ArgumentNullException("path1");
            }

            if (path2 == null)
            {
                throw new ArgumentNullException("path2");
            }

            if (path2.Length == 0)
            {
                return path1;
            }

            if (path1.Length == 0 || IsPathRooted(path2))
            {
                return path2;
            }

            char last = path1[path1.Length - 1];
            if (IsSeparator(last))
            {
                return path1 + path2;
            }

            return path1 + DirectorySeparatorChar.ToString() + path2;
        }

        public static string Combine(string path1, string path2, string path3)
        {
            return Combine(Combine(path1, path2), path3);
        }

        public static string Combine(string path1, string path2, string path3, string path4)
        {
            return Combine(Combine(Combine(path1, path2), path3), path4);
        }

        public static string Combine(params string[] paths)
        {
            if (paths == null)
            {
                throw new ArgumentNullException("paths");
            }

            string result = "";
            for (int i = 0; i < paths.Length; i++)
            {
                if (paths[i] == null)
                {
                    throw new ArgumentNullException("paths");
                }

                result = Combine(result, paths[i]);
            }

            return result;
        }

        public static string GetFileName(string path)
        {
            if (path == null)
            {
                return null;
            }

            int lastSep = -1;
            for (int i = path.Length - 1; i >= 0; i--)
            {
                if (IsSeparator(path[i]) || (path[i] == ':' && DirectorySeparatorChar == '\\'))
                {
                    lastSep = i;
                    break;
                }
            }

            return lastSep < 0 ? path : path.Substring(lastSep + 1);
        }

        public static string GetExtension(string path)
        {
            if (path == null)
            {
                return null;
            }

            int length = path.Length;
            for (int i = length - 1; i >= 0; i--)
            {
                char ch = path[i];
                if (ch == '.')
                {
                    return i != length - 1 ? path.Substring(i) : "";
                }

                if (IsSeparator(ch) || (ch == ':' && DirectorySeparatorChar == '\\'))
                {
                    break;
                }
            }

            return "";
        }

        public static string GetFileNameWithoutExtension(string path)
        {
            string fileName = GetFileName(path);
            if (fileName == null)
            {
                return null;
            }

            int dot = -1;
            for (int i = fileName.Length - 1; i >= 0; i--)
            {
                if (fileName[i] == '.')
                {
                    dot = i;
                    break;
                }
            }

            return dot < 0 ? fileName : fileName.Substring(0, dot);
        }

        public static string GetDirectoryName(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            int end = path.Length - 1;
            while (end > 0 && IsSeparator(path[end]))
            {
                end--;
            }

            int lastSep = -1;
            for (int i = end; i >= 0; i--)
            {
                if (IsSeparator(path[i]))
                {
                    lastSep = i;
                    break;
                }
            }

            if (lastSep < 0)
            {
                return "";
            }

            if (lastSep == 0)
            {
                return path.Substring(0, 1);
            }

            return path.Substring(0, lastSep);
        }
    }
}
