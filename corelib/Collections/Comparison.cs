namespace System
{
    // A class or struct that declares CompareTo(T) and implements this interface
    // can be ordered by LINQ and compared with Min and Max.
    public interface IComparable<T>
    {
        int CompareTo(T other);
    }
}

namespace System.Collections.Generic
{
    public interface IComparer<T>
    {
        int Compare(T left, T right);
    }
}
