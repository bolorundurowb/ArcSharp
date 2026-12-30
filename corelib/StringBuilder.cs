namespace System.Text;

public sealed class StringBuilder
{
    private char[] _buffer;
    private int _length;
    private string _snapshot;

    public StringBuilder()
    {
        _snapshot = "";
    }

    public StringBuilder(string value)
    {
        _snapshot = value ?? "";
        _length = _snapshot.Length;
    }

    public int Length => _length;

    private void EnsureCapacity(int additional)
    {
        char[] buffer = _buffer;
        if (buffer != null && additional <= buffer.Length - _length)
        {
            return;
        }

        long required = (long)_length + additional;
        long capacity = buffer == null ? 16 : (long)buffer.Length * 2;
        if (capacity < required || capacity > int.MaxValue)
        {
            capacity = required;
        }

        var grown = new char[NativeText.CheckedLength(capacity)];
        if (buffer != null)
        {
            for (int i = 0; i < _length; i++)
            {
                grown[i] = buffer[i];
            }
        }
        else if (_length != 0)
        {
            // A string constructor keeps its immutable snapshot until the first mutation.
            NativeText.CopyToChars(_snapshot, grown, 0);
        }

        _buffer = grown;
    }

    public StringBuilder Append(string value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            EnsureCapacity(value.Length);
            NativeText.CopyToChars(value, _buffer, _length);
            _length += value.Length;
            _snapshot = null;
        }

        return this;
    }

    public StringBuilder Append(char value)
    {
        EnsureCapacity(1);
        _buffer[_length] = value;
        _length++;
        _snapshot = null;
        return this;
    }

    public StringBuilder Append(bool value) => Append(value.ToString());
    public StringBuilder Append(sbyte value) => Append(value.ToString());
    public StringBuilder Append(byte value) => Append(value.ToString());
    public StringBuilder Append(short value) => Append(value.ToString());
    public StringBuilder Append(ushort value) => Append(value.ToString());
    public StringBuilder Append(int value) => Append(value.ToString());
    public StringBuilder Append(uint value) => Append(value.ToString());
    public StringBuilder Append(long value) => Append(value.ToString());
    public StringBuilder Append(ulong value) => Append(value.ToString());
    public StringBuilder Append(float value) => Append(value.ToString());
    public StringBuilder Append(double value) => Append(value.ToString());
    public StringBuilder Append(decimal value) => Append(value.ToString());

    public StringBuilder AppendLine() => Append(Environment.NewLine);
    public StringBuilder AppendLine(string value) => Append(value).AppendLine();

    public StringBuilder Clear()
    {
        _length = 0;
        _snapshot = "";
        return this;
    }

    public override string ToString()
    {
        if (_snapshot == null)
        {
            _snapshot = NativeText.FromChars(_buffer, _length);
        }

        return _snapshot;
    }
}
