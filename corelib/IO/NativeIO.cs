namespace System.IO
{
    internal static class NativeIO
    {
        internal static long Submit(long handle, byte[] buffer, int offset, int count, int kind) => 0;
        internal static void Cancel(long id) {}
        internal static int Status(long id) => -2;
        internal static int Finish(long id, byte[] buffer, int offset) => 0;
        internal static void Stop() {}

        internal static int LastError() => 0;

        internal static int PathSeparator() => '/';

        internal static long Open(string path, int mode, int access) => -1;

        internal static int Close(long handle) => 0;

        internal static int Read(long handle, byte[] buffer, int offset, int count) => -1;

        internal static int Write(long handle, byte[] buffer, int offset, int count) => -1;

        internal static long Seek(long handle, long offset, int origin) => -1;

        internal static long Length(long handle) => -1;

        internal static int FileExists(string path) => 0;

        internal static int DirectoryExists(string path) => 0;

        internal static int CreateDirectory(string path) => -1;

        internal static int DeleteFile(string path) => -1;

        internal static int DeleteDirectory(string path) => -1;

        internal static string[] ListDirectory(string path, int kind) => null;

        internal static int SetLength(long handle, long length) => -1;
        internal static int SameFile(long first, long second) => -1;

        internal static int MoveFile(string source, string destination, bool overwrite) => -1;

        internal static int MoveDirectory(string source, string destination) => -1;

        internal static string GetCurrentDirectory() => null;

        internal static int SetCurrentDirectory(string path) => -1;

        internal static string GetTempPath() => null;

        internal static void ThrowForError(int error, string path)
        {
            if (error == 1)
            {
                throw new FileNotFoundException("Could not find file '" + path + "'.");
            }

            if (error == 2)
            {
                throw new DirectoryNotFoundException("Could not find a part of the path '" + path + "'.");
            }

            if (error == 3)
            {
                throw new UnauthorizedAccessException("Access to the path '" + path + "' is denied.");
            }

            throw new IOException("I/O operation failed for '" + path + "'.");
        }
    }
}
