namespace System;

public readonly struct Memory<T>
{
    private readonly T[] _array;
    private readonly int _start;
    private readonly int _length;

    public Memory(T[] array)
    {
        _array = array;
        _start = 0;
        _length = array == null ? 0 : array.Length;
    }

    public Memory(T[] array, int start, int length)
    {
        int arrayLength = array == null ? 0 : array.Length;
        if (start < 0 || start > arrayLength || length < 0 || length > arrayLength - start)
        {
            throw new ArgumentOutOfRangeException();
        }

        _array = array;
        _start = start;
        _length = length;
    }

    public int Length => _length;

    public bool IsEmpty => _length == 0;

    public Span<T> Span => new Span<T>(_array, _start, _length);

    public Memory<T> Slice(int start)
    {
        if (start < 0 || start > _length)
        {
            throw new ArgumentOutOfRangeException();
        }

        return new Memory<T>(_array, _start + start, _length - start);
    }

    public Memory<T> Slice(int start, int length)
    {
        if (start < 0 || start > _length || length < 0 || length > _length - start)
        {
            throw new ArgumentOutOfRangeException();
        }

        return new Memory<T>(_array, _start + start, length);
    }

    internal void Fill(T value)
    {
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
}
