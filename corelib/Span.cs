namespace System;

public readonly ref struct Span<T>
{
    private readonly Memory<T> _memory;

    public Span(T[] array)
    {
        _memory = new Memory<T>(array);
    }

    public Span(T[] array, int start, int length)
    {
        _memory = new Memory<T>(array, start, length);
    }

    private Span(Memory<T> memory)
    {
        _memory = memory;
    }

    public int Length => _memory.Length;

    public bool IsEmpty => _memory.IsEmpty;

    public Span<T> Slice(int start) => new Span<T>(_memory.Slice(start));

    public Span<T> Slice(int start, int length) => new Span<T>(_memory.Slice(start, length));

    public void Clear() => _memory.Fill(default);

    public void Fill(T value) => _memory.Fill(value);

    public T[] ToArray() => _memory.ToArray();
}

public readonly ref struct ReadOnlySpan<T>
{
    private readonly Span<T> _view;

    public ReadOnlySpan(T[] array)
    {
        _view = new Span<T>(array);
    }

    public ReadOnlySpan(T[] array, int start, int length)
    {
        _view = new Span<T>(array, start, length);
    }

    private ReadOnlySpan(Span<T> view)
    {
        _view = view;
    }

    public int Length => _view.Length;

    public bool IsEmpty => _view.IsEmpty;

    public ReadOnlySpan<T> Slice(int start) => new ReadOnlySpan<T>(_view.Slice(start));

    public ReadOnlySpan<T> Slice(int start, int length) => new ReadOnlySpan<T>(_view.Slice(start, length));

    public T[] ToArray() => _view.ToArray();
}
