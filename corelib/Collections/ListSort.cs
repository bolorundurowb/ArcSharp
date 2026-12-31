namespace System.Collections.Generic;

public static class ListSort
{
    public static void Sort<T>(this List<T> list)
    {
        Sort(list, Comparer<T>.Default);
    }

    public static void Sort<T>(this List<T> list, IComparer<T> comparer)
    {
        if (list == null)
        {
            throw new ArgumentNullException("list");
        }

        ArrayOps.SortRange(list.PrepareSort(), 0, list.Count, comparer);
    }
}
