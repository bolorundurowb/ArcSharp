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

        T[] live = new T[list.Count];
        for (int i = 0; i < list.Count; i++)
        {
            live[i] = list[i];
        }

        ArrayOps.Sort(live, comparer);
        for (int i = 0; i < list.Count; i++)
        {
            list[i] = live[i];
        }

        list.MarkSorted();
    }
}
