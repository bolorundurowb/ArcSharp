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

        public static string GetFullPath(string path)
        {
            if (path == null)
            {
                throw new ArgumentNullException("path");
            }

            if (path.Length == 0)
            {
                throw new ArgumentException("Path cannot be empty.");
            }

            string combined = IsPathRooted(path) ? path : Combine(Directory.GetCurrentDirectory(), path);
            return Normalize(combined);
        }

        public static string GetTempPath()
        {
            string path = NativeIO.GetTempPath();
            if (path == null)
            {
                NativeIO.ThrowForError(NativeIO.LastError(), ".");
            }

            return path;
        }

        public static string GetRandomFileName()
        {
            string text = Guid.NewGuid().ToString("N");
            return text.Substring(0, 8) + "." + text.Substring(8, 3);
        }

        public static string GetTempFileName()
        {
            string path = Combine(GetTempPath(), GetRandomFileName());
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            {
            }

            return path;
        }

        public static string ChangeExtension(string path, string extension)
        {
            if (path == null)
            {
                return null;
            }

            string current = GetExtension(path);
            string stem = current.Length == 0 ? path : path.Substring(0, path.Length - current.Length);
            if (extension == null)
            {
                return stem;
            }

            if (extension.Length == 0)
            {
                return stem;
            }

            if (extension[0] == '.')
            {
                return stem + extension;
            }

            return stem + "." + extension;
        }

        public static string GetRelativePath(string relativeTo, string path)
        {
            if (relativeTo == null)
            {
                throw new ArgumentNullException("relativeTo");
            }

            if (path == null)
            {
                throw new ArgumentNullException("path");
            }

            string from = GetFullPath(relativeTo);
            string to = GetFullPath(path);
            if (from.Length > 0 && !IsSeparator(from[from.Length - 1]))
            {
                from = from + DirectorySeparatorChar.ToString();
            }

            if (to.StartsWith(from))
            {
                return to.Substring(from.Length);
            }

            return to;
        }

        private static string Normalize(string path)
        {
            var parts = new System.Collections.Generic.List<string>();
            int start = 0;
            string root = "";
            if (path.Length >= 2 && path[1] == ':' && DirectorySeparatorChar == '\\')
            {
                root = path.Substring(0, 2);
                start = 2;
                if (start < path.Length && IsSeparator(path[start]))
                {
                    root = root + DirectorySeparatorChar.ToString();
                    start++;
                }
            }
            else if (path.Length > 0 && IsSeparator(path[0]))
            {
                root = DirectorySeparatorChar.ToString();
                start = 1;
            }

            int index = start;
            while (index <= path.Length)
            {
                if (index == path.Length || IsSeparator(path[index]))
                {
                    string part = path.Substring(start, index - start);
                    if (part.Length > 0 && !string.Equals(part, ".", StringComparison.Ordinal))
                    {
                        if (string.Equals(part, "..", StringComparison.Ordinal))
                        {
                            if (parts.Count > 0)
                            {
                                parts.RemoveAt(parts.Count - 1);
                            }
                        }
                        else
                        {
                            parts.Add(part);
                        }
                    }

                    start = index + 1;
                }

                index++;
            }

            string result = root;
            for (int i = 0; i < parts.Count; i++)
            {
                if (result.Length > 0 && !IsSeparator(result[result.Length - 1]))
                {
                    result = result + DirectorySeparatorChar.ToString();
                }

                result = result + parts[i];
            }

            return result.Length == 0 ? DirectorySeparatorChar.ToString() : result;
        }
    }
}
