using System.IO;
using System.Text;

namespace System.Text.Json
{
    public sealed class Utf8JsonWriter : IDisposable
    {
        private const int MaxDepth = 64;
        private const int BufferCapacity = 4096;

        private Stream _stream;
        private byte[] _buffer;
        private int _buffered;
        private long _bytesCommitted;
        private bool _indented;
        private bool _disposed;

        private long _containerMask;
        private int _depth;
        private bool _needsComma;
        private bool _hasPropertyName;
        private bool _hasRootValue;

        public Utf8JsonWriter(Stream utf8Json)
            : this(utf8Json, default)
        {
        }

        public Utf8JsonWriter(Stream utf8Json, JsonWriterOptions options)
        {
            if (utf8Json == null)
            {
                throw new ArgumentNullException("utf8Json");
            }

            _stream = utf8Json;
            _buffer = new byte[BufferCapacity];
            _buffered = 0;
            _bytesCommitted = 0;
            _indented = options.Indented;
            _disposed = false;
            _containerMask = 0;
            _depth = 0;
            _needsComma = false;
            _hasPropertyName = false;
            _hasRootValue = false;
        }

        public long BytesCommitted => _bytesCommitted;

        public int BytesPending => _buffered;

        public int CurrentDepth => _depth;

        private bool InObject => _depth > 0 && (((_containerMask >> (_depth - 1)) & 1L) != 0);

        public void WriteStartObject()
        {
            EnsureNotDisposed();
            BeginValue();
            if (_depth >= MaxDepth)
            {
                throw new InvalidOperationException("JSON writer maximum depth exceeded.");
            }

            WriteByte((byte)'{');
            _containerMask = _containerMask | (1L << _depth);
            _depth = _depth + 1;
            _needsComma = false;
        }

        public void WriteStartObject(string propertyName)
        {
            WritePropertyName(propertyName);
            WriteStartObject();
        }

        public void WriteEndObject()
        {
            EnsureNotDisposed();
            if (!InObject || _hasPropertyName)
            {
                throw new InvalidOperationException("Cannot end JSON object in the current writer state.");
            }

            _depth = _depth - 1;
            _containerMask = _containerMask & ~(1L << _depth);
            if (_indented && _needsComma)
            {
                WriteIndent();
            }

            WriteByte((byte)'}');
            EndValue();
        }

        public void WriteStartArray()
        {
            EnsureNotDisposed();
            BeginValue();
            if (_depth >= MaxDepth)
            {
                throw new InvalidOperationException("JSON writer maximum depth exceeded.");
            }

            WriteByte((byte)'[');
            _containerMask = _containerMask & ~(1L << _depth);
            _depth = _depth + 1;
            _needsComma = false;
        }

        public void WriteStartArray(string propertyName)
        {
            WritePropertyName(propertyName);
            WriteStartArray();
        }

        public void WriteEndArray()
        {
            EnsureNotDisposed();
            if (_depth == 0 || InObject)
            {
                throw new InvalidOperationException("Cannot end JSON array in the current writer state.");
            }

            _depth = _depth - 1;
            if (_indented && _needsComma)
            {
                WriteIndent();
            }

            WriteByte((byte)']');
            EndValue();
        }

        public void WritePropertyName(string propertyName)
        {
            EnsureNotDisposed();
            if (propertyName == null)
            {
                throw new ArgumentNullException("propertyName");
            }

            if (!InObject || _hasPropertyName)
            {
                throw new InvalidOperationException("Cannot write JSON property name in the current writer state.");
            }

            if (_needsComma)
            {
                WriteByte((byte)',');
            }

            if (_indented)
            {
                WriteIndent();
            }

            WriteEscapedString(propertyName);
            WriteByte((byte)':');
            if (_indented)
            {
                WriteByte((byte)' ');
            }

            _hasPropertyName = true;
            _needsComma = false;
        }

        public void WriteStringValue(string value)
        {
            EnsureNotDisposed();
            if (value == null)
            {
                WriteNullValue();
                return;
            }

            BeginValue();
            WriteEscapedString(value);
            EndValue();
        }

        public void WriteString(string propertyName, string value)
        {
            WritePropertyName(propertyName);
            WriteStringValue(value);
        }

        public void WriteNumberValue(int value)
        {
            EnsureNotDisposed();
            BeginValue();
            WriteInt64(value);
            EndValue();
        }

        public void WriteNumber(string propertyName, int value)
        {
            WritePropertyName(propertyName);
            WriteNumberValue(value);
        }

        public void WriteNumberValue(long value)
        {
            EnsureNotDisposed();
            BeginValue();
            WriteInt64(value);
            EndValue();
        }

        private void WriteInt64(long value)
        {
            if (value == 0)
            {
                WriteByte((byte)'0');
                return;
            }

            if (value < 0)
            {
                WriteByte((byte)'-');
            }

            ulong mag = value < 0 ? (ulong)(-(value + 1)) + 1UL : (ulong)value;
            ulong divisor = 1;
            while (mag / divisor >= 10)
            {
                divisor *= 10;
            }

            while (divisor > 0)
            {
                WriteByte((byte)('0' + (mag / divisor)));
                mag %= divisor;
                divisor /= 10;
            }
        }

        public void WriteNumber(string propertyName, long value)
        {
            WritePropertyName(propertyName);
            WriteNumberValue(value);
        }

        public void WriteNumberValue(double value)
        {
            EnsureNotDisposed();
            BeginValue();
            WriteAscii(value.ToString());
            EndValue();
        }

        public void WriteNumber(string propertyName, double value)
        {
            WritePropertyName(propertyName);
            WriteNumberValue(value);
        }

        public void WriteBooleanValue(bool value)
        {
            EnsureNotDisposed();
            BeginValue();
            WriteAscii(value ? "true" : "false");
            EndValue();
        }

        public void WriteBoolean(string propertyName, bool value)
        {
            WritePropertyName(propertyName);
            WriteBooleanValue(value);
        }

        public void WriteNullValue()
        {
            EnsureNotDisposed();
            BeginValue();
            WriteAscii("null");
            EndValue();
        }

        public void WriteNull(string propertyName)
        {
            WritePropertyName(propertyName);
            WriteNullValue();
        }

        public void Flush()
        {
            EnsureNotDisposed();
            if (_buffered > 0)
            {
                _stream.Write(_buffer, 0, _buffered);
                _bytesCommitted = _bytesCommitted + _buffered;
                _buffered = 0;
            }

            _stream.Flush();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            if (_buffered > 0)
            {
                _stream.Write(_buffer, 0, _buffered);
                _bytesCommitted = _bytesCommitted + _buffered;
                _buffered = 0;
            }

            _disposed = true;
            _stream = null;
        }

        private void EnsureNotDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("Utf8JsonWriter");
            }
        }

        private void BeginValue()
        {
            if (InObject)
            {
                if (!_hasPropertyName)
                {
                    throw new InvalidOperationException("JSON object value requires a property name.");
                }

                _hasPropertyName = false;
                return;
            }

            if (_depth == 0)
            {
                if (_hasRootValue)
                {
                    throw new InvalidOperationException("Cannot write more than one JSON root value.");
                }

                return;
            }

            if (_needsComma)
            {
                WriteByte((byte)',');
            }

            if (_indented)
            {
                WriteIndent();
            }
        }

        private void EndValue()
        {
            if (_depth == 0)
            {
                _hasRootValue = true;
                _needsComma = false;
            }
            else
            {
                _needsComma = true;
            }
        }

        private void WriteIndent()
        {
            WriteByte((byte)'\n');
            for (int i = 0; i < _depth; i++)
            {
                WriteByte((byte)' ');
                WriteByte((byte)' ');
            }
        }

        private void WriteEscapedString(string value)
        {
            WriteByte((byte)'"');
            byte[] utf8 = Encoding.UTF8.GetBytes(value);
            for (int i = 0; i < utf8.Length; i++)
            {
                byte b = utf8[i];
                if (b == (byte)'"') { WriteAscii("\\\""); }
                else if (b == (byte)'\\') { WriteAscii("\\\\"); }
                else if (b == (byte)'\b') { WriteAscii("\\b"); }
                else if (b == (byte)'\f') { WriteAscii("\\f"); }
                else if (b == (byte)'\n') { WriteAscii("\\n"); }
                else if (b == (byte)'\r') { WriteAscii("\\r"); }
                else if (b == (byte)'\t') { WriteAscii("\\t"); }
                else if (b < 0x20)
                {
                    WriteAscii("\\u00");
                    WriteHexByte(b);
                }
                else
                {
                    WriteByte(b);
                }
            }

            WriteByte((byte)'"');
        }

        private void WriteHexByte(byte b)
        {
            WriteByte(HexChar((b >> 4) & 0xF));
            WriteByte(HexChar(b & 0xF));
        }

        private static byte HexChar(int nibble)
        {
            if (nibble < 10)
            {
                return (byte)('0' + nibble);
            }

            return (byte)('a' + (nibble - 10));
        }

        private void WriteAscii(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                WriteByte((byte)text[i]);
            }
        }

        private void WriteByte(byte b)
        {
            if (_buffered >= _buffer.Length)
            {
                _stream.Write(_buffer, 0, _buffered);
                _bytesCommitted = _bytesCommitted + _buffered;
                _buffered = 0;
            }

            _buffer[_buffered] = b;
            _buffered = _buffered + 1;
        }
    }
}
