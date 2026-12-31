using System.Collections.Generic;

namespace System
{
    internal static class ArrayOps
    {
        public static T[] Empty<T>() => new T[0];

        public static void Copy<T>(T[] sourceArray, T[] destinationArray, int length)
        {
            Copy(sourceArray, 0, destinationArray, 0, length);
        }

        public static void Copy<T>(T[] sourceArray, int sourceIndex, T[] destinationArray, int destinationIndex, int length)
        {
            if (sourceArray == null)
            {
                throw new ArgumentNullException("sourceArray");
            }

            if (destinationArray == null)
            {
                throw new ArgumentNullException("destinationArray");
            }

            if (length < 0 || sourceIndex < 0 || destinationIndex < 0
                || sourceIndex > sourceArray.Length - length
                || destinationIndex > destinationArray.Length - length)
            {
                throw new ArgumentException("The range is outside the array.");
            }

            if (sourceArray == destinationArray && destinationIndex > sourceIndex && destinationIndex < sourceIndex + length)
            {
                for (int i = length - 1; i >= 0; i--)
                {
                    destinationArray[destinationIndex + i] = sourceArray[sourceIndex + i];
                }

                return;
            }

            for (int i = 0; i < length; i++)
            {
                destinationArray[destinationIndex + i] = sourceArray[sourceIndex + i];
            }
        }

        public static void Clear<T>(T[] array, int index, int length)
        {
            if (array == null)
            {
                throw new ArgumentNullException("array");
            }

            if (index < 0 || length < 0 || index > array.Length - length)
            {
                throw new IndexOutOfRangeException();
            }

            for (int i = 0; i < length; i++)
            {
                array[index + i] = default(T);
            }
        }

        public static void Reverse<T>(T[] array)
        {
            if (array == null)
            {
                throw new ArgumentNullException("array");
            }

            Reverse(array, 0, array.Length);
        }

        public static void Reverse<T>(T[] array, int index, int length)
        {
            if (array == null)
            {
                throw new ArgumentNullException("array");
            }

            if (index < 0 || length < 0 || index > array.Length - length)
            {
                throw new ArgumentException("The range is outside the array.");
            }

            int left = index;
            int right = index + length - 1;
            while (left < right)
            {
                T swap = array[left];
                array[left] = array[right];
                array[right] = swap;
                left++;
                right--;
            }
        }

        public static int IndexOf<T>(T[] array, T value) => IndexOf(array, value, 0);

        public static int IndexOf<T>(T[] array, T value, int startIndex)
        {
            if (array == null)
            {
                throw new ArgumentNullException("array");
            }

            if (startIndex < 0 || startIndex > array.Length)
            {
                throw new ArgumentOutOfRangeException("startIndex");
            }

            for (int i = startIndex; i < array.Length; i++)
            {
                if (ElementEquality.AreEqual(array[i], value))
                {
                    return i;
                }
            }

            return -1;
        }

        public static void Sort<T>(T[] array)
        {
            SortObject(array, Comparer<T>.Default);
        }

        public static void Sort<T>(T[] array, IComparer<T> comparer)
        {
            SortObject(array, comparer);
        }

        public static void SortObject<T>(T[] array, object comparer)
        {
            if (array == null)
            {
                throw new ArgumentNullException("array");
            }

            SortRange(array, 0, array.Length, comparer);
        }

        // Heapsort uses only swaps: even if the comparer throws, all of the
        // original values are still present in the range.
        internal static void SortRange<T>(T[] array, int index, int length, object comparer)
        {
            IComparer<T> order = comparer == null ? Comparer<T>.Default : (IComparer<T>)comparer;
            int ordered = 1;
            while (ordered < length && order.Compare(array[index + ordered - 1], array[index + ordered]) <= 0)
            {
                ordered++;
            }

            if (ordered >= length)
            {
                return;
            }

            for (int root = length / 2 - 1; root >= 0; root--)
            {
                SiftDown(array, index, root, length, order);
            }

            for (int end = length - 1; end > 0; end--)
            {
                Swap(array, index, index + end);
                SiftDown(array, index, 0, end, order);
            }
        }

        private static void SiftDown<T>(T[] array, int index, int root, int length, IComparer<T> order)
        {
            while (root < length / 2)
            {
                int child = 2 * root + 1;
                if (child + 1 < length && order.Compare(array[index + child], array[index + child + 1]) < 0)
                {
                    child++;
                }

                if (order.Compare(array[index + root], array[index + child]) >= 0)
                {
                    return;
                }

                Swap(array, index + root, index + child);
                root = child;
            }
        }

        private static void Swap<T>(T[] array, int left, int right)
        {
            T value = array[left];
            array[left] = array[right];
            array[right] = value;
        }

        public static void Resize<T>(ref T[] array, int newSize)
        {
            if (newSize < 0)
            {
                throw new ArgumentOutOfRangeException("newSize");
            }

            if (array == null)
            {
                array = new T[newSize];
                return;
            }

            if (array.Length == newSize)
            {
                return;
            }

            T[] resized = new T[newSize];
            int copy = array.Length < newSize ? array.Length : newSize;
            for (int i = 0; i < copy; i++)
            {
                resized[i] = array[i];
            }

            array = resized;
        }
    }
}
