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

            IComparer<T> order = comparer == null ? Comparer<T>.Default : (IComparer<T>)comparer;

            for (int i = 1; i < array.Length; i++)
            {
                T item = array[i];
                int j = i - 1;
                while (j >= 0 && order.Compare(array[j], item) > 0)
                {
                    array[j + 1] = array[j];
                    j--;
                }

                array[j + 1] = item;
            }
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
