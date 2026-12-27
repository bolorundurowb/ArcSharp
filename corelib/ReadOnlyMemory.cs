namespace System;

public readonly struct ReadOnlyMemory<T>
{
    private readonly Memory<T> _memory;

    public ReadOnlyMemory(T[] array)
    {
        _memory = new Memory<T>(array, 0, array == null ? 0 : array.Length, false);
    }

    public ReadOnlyMemory(T[] array, int start, int length)
    {
        _memory = new Memory<T>(array, start, length, false);
    }

    internal ReadOnlyMemory(Memory<T> memory)
    {
        _memory = memory;
    }

    internal T[] Buffer => _memory.Buffer;

    internal int Start => _memory.Start;

    public int Length => _memory.Length;

    public bool IsEmpty => _memory.IsEmpty;

    public ReadOnlySpan<T> Span => _memory.Span;

    public ReadOnlyMemory<T> Slice(int start) => new ReadOnlyMemory<T>(_memory.Slice(start));

    public ReadOnlyMemory<T> Slice(int start, int length) => new ReadOnlyMemory<T>(_memory.Slice(start, length));

    public T[] ToArray() => _memory.ToArray();

    public void CopyTo(Memory<T> destination) => _memory.CopyTo(destination);

    public bool TryCopyTo(Memory<T> destination) => _memory.TryCopyTo(destination);
}
