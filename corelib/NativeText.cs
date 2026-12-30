namespace System.Text;

// Representation bridges used by the embedded StringBuilder implementation.
internal static class NativeText
{
    internal static int CheckedLength(long length) => (int)length;
    internal static void CopyToChars(string value, char[] buffer, int offset) { }
    internal static string FromChars(char[] buffer, int length) => "";
}
