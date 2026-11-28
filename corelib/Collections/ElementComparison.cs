namespace System.Collections.Generic;

// LINQ orders and compares elements through this method. The compiler replaces
// each call with the ordering that the closed element type needs, so the body
// below is never lowered. Only the sign of the result is meaningful.
internal static class ElementComparison
{
    public static int Compare<T>(T left, T right)
    {
        return 0;
    }
}
