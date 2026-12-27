namespace System;

public readonly struct Memory<T>
{
    private readonly T[] _array;
    private readonly int _start;
    private readonly int _length;

    public Memory(T[] array) : this(array, 0, array == null ? 0 : array.Length)
    {
    }

    public Memory(T[] array, int start, int length) : this(array, start, length, true)
    {
    }

    internal Memory(T[] array, int start, int length, bool requireExactType)
    {
        if (requireExactType)
        {
            RequireExactArrayType(array);
        }

        int arrayLength = array == null ? 0 : array.Length;
        if (start < 0 || start > arrayLength || length < 0 || length > arrayLength - start)
        {
            throw new ArgumentOutOfRangeException();
        }

        _array = array;
        _start = start;
        _length = length;
    }

    // The frontend replaces calls in this file with the native array identity check.
    private static void RequireExactArrayType(T[] array)
    {
    }

    internal ref T this[int index] => ref _array[CheckedOffset(index)];

    internal ref readonly T ReadAt(int index) => ref _array[CheckedOffset(index)];

    private int CheckedOffset(int index)
    {
        if (index < 0 || index >= _length)
        {
            throw new IndexOutOfRangeException();
        }

        return _start + index;
    }

    internal T[] Buffer => _array;

    internal int Start => _start;

    public int Length => _length;

    public bool IsEmpty => _length == 0;

    public Span<T> Span => new Span<T>(_array, _start, _length);

    public Memory<T> Slice(int start)
    {
        if (start < 0 || start > _length)
        {
            throw new ArgumentOutOfRangeException();
        }

        return new Memory<T>(_array, _start + start, _length - start, false);
    }

    public Memory<T> Slice(int start, int length)
    {
        if (start < 0 || start > _length || length < 0 || length > _length - start)
        {
            throw new ArgumentOutOfRangeException();
        }

        return new Memory<T>(_array, _start + start, length, false);
    }

    internal void Fill(T value)
    {
        RequireExactArrayType(_array);
        for (int i = 0; i < _length; i++)
        {
            _array[_start + i] = value;
        }
    }

    public T[] ToArray()
    {
        var result = new T[_length];
        for (int i = 0; i < _length; i++)
        {
            result[i] = _array[_start + i];
        }

        return result;
    }

    public static implicit operator ReadOnlyMemory<T>(Memory<T> memory) => new ReadOnlyMemory<T>(memory);

    public ReadOnlyMemory<T> AsReadOnly() => new ReadOnlyMemory<T>(this);

    public void CopyTo(Memory<T> destination)
    {
        if (!TryCopyTo(destination))
        {
            throw new ArgumentException("The destination is too short.");
        }
    }

    public bool TryCopyTo(Memory<T> destination)
    {
        if (destination._length < _length)
        {
            return false;
        }

        if (_array == null || destination._array == null || _length == 0)
        {
            return true;
        }

        ArrayOps.Copy(_array, _start, destination._array, destination._start, _length);
        return true;
    }
}
