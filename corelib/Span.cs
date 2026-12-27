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

#if ARCSHARP_REFERENCE
    // Roslyn's IL emitter looks for this signature when compiling stackalloc.
    public unsafe Span(void* pointer, int length)
    {
        _memory = default;
    }
#endif

    private Span(Memory<T> memory)
    {
        _memory = memory;
    }

    internal ReadOnlySpan<T> AsReadOnly() => new ReadOnlySpan<T>(_memory);

    public ref T this[int index] => ref _memory[index];

    public int Length => _memory.Length;

    public bool IsEmpty => _memory.IsEmpty;

    public Span<T> Slice(int start) => new Span<T>(_memory.Slice(start));

    public Span<T> Slice(int start, int length) => new Span<T>(_memory.Slice(start, length));

    public void Clear() => _memory.Fill(default);

    public void Fill(T value) => _memory.Fill(value);

    public T[] ToArray() => _memory.ToArray();

    internal Memory<T> AsMemory() => _memory;

    public void CopyTo(Span<T> destination) => _memory.CopyTo(destination.AsMemory());

    public bool TryCopyTo(Span<T> destination) => _memory.TryCopyTo(destination.AsMemory());
}

public readonly ref struct ReadOnlySpan<T>
{
    private readonly Memory<T> _view;

    public ReadOnlySpan(T[] array)
    {
        _view = new Memory<T>(array, 0, array == null ? 0 : array.Length, false);
    }

    public ReadOnlySpan(T[] array, int start, int length)
    {
        _view = new Memory<T>(array, start, length, false);
    }

#if ARCSHARP_REFERENCE
    public unsafe ReadOnlySpan(void* pointer, int length)
    {
        _view = default;
    }
#endif

    internal ReadOnlySpan(Memory<T> view)
    {
        _view = view;
    }

    public static implicit operator ReadOnlySpan<T>(Span<T> span) => span.AsReadOnly();

    public ref readonly T this[int index] => ref _view.ReadAt(index);

    public int Length => _view.Length;

    public bool IsEmpty => _view.IsEmpty;

    public ReadOnlySpan<T> Slice(int start) => new ReadOnlySpan<T>(_view.Slice(start));

    public ReadOnlySpan<T> Slice(int start, int length) => new ReadOnlySpan<T>(_view.Slice(start, length));

    public T[] ToArray() => _view.ToArray();

    public void CopyTo(Span<T> destination) => _view.CopyTo(destination.AsMemory());

    public bool TryCopyTo(Span<T> destination) => _view.TryCopyTo(destination.AsMemory());
}
