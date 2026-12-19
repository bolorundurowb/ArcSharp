using System.Text;

namespace System.Text.Json
{
    public ref struct Utf8JsonReader
    {
        private const int DefaultMaxDepth = 64;

        private ReadOnlySpan<byte> _buffer;
        private bool _isFinalBlock;
        private int _consumed;
        private int _tokenStart;
        private int _valueStart;
        private int _valueLength;
        private bool _valueHasEscapes;

        private JsonReaderOptions _options;
        private long _containerMask;
        private int _depth;
        private JsonTokenType _tokenType;
        private bool _hasRootValue;
        private bool _expectingPropertyName;
        private bool _expectingColon;
        private bool _expectingValue;
        private bool _needsComma;
        private long _totalBytesConsumed;

        public Utf8JsonReader(ReadOnlySpan<byte> jsonData)
        {
            _buffer = jsonData;
            _isFinalBlock = true;
            _consumed = 0;
            _tokenStart = 0;
            _valueStart = 0;
            _valueLength = 0;
            _valueHasEscapes = false;
            _options = default;
            _containerMask = 0;
            _depth = 0;
            _tokenType = JsonTokenType.None;
            _hasRootValue = false;
            _expectingPropertyName = false;
            _expectingColon = false;
            _expectingValue = false;
            _needsComma = false;
            _totalBytesConsumed = 0;
        }

        public Utf8JsonReader(ReadOnlySpan<byte> jsonData, bool isFinalBlock, JsonReaderState state)
        {
            _buffer = jsonData;
            _isFinalBlock = isFinalBlock;
            _consumed = 0;
            _tokenStart = 0;
            _valueStart = 0;
            _valueLength = 0;
            _valueHasEscapes = false;
            _options = state._options;
            _containerMask = state._containerMask;
            _depth = state._depth;
            _tokenType = (JsonTokenType)state._tokenType;
            _hasRootValue = state._hasRootValue;
            _expectingPropertyName = state._expectingPropertyName;
            _expectingColon = state._expectingColon;
            _expectingValue = state._expectingValue;
            _needsComma = state._needsComma;
            _totalBytesConsumed = state._totalBytesConsumed;
        }

        public JsonTokenType TokenType => _tokenType;

        public int CurrentDepth => _depth;

        public long BytesConsumed => _consumed;

        public long TokenStartIndex => _totalBytesConsumed + _tokenStart;

        public bool IsFinalBlock => _isFinalBlock;

        public ReadOnlySpan<byte> ValueSpan => _buffer.Slice(_valueStart, _valueLength);

        public JsonReaderState CurrentState
        {
            get
            {
                var state = new JsonReaderState(_options);
                state._containerMask = _containerMask;
                state._depth = _depth;
                state._tokenType = (int)_tokenType;
                state._hasRootValue = _hasRootValue;
                state._expectingPropertyName = _expectingPropertyName;
                state._expectingColon = _expectingColon;
                state._expectingValue = _expectingValue;
                state._needsComma = _needsComma;
                state._totalBytesConsumed = _totalBytesConsumed + _consumed;
                return state;
            }
        }

        private int EffectiveMaxDepth => _options.MaxDepth > 0 && _options.MaxDepth <= DefaultMaxDepth ? _options.MaxDepth : DefaultMaxDepth;

        private bool InObject => _depth > 0 && (((_containerMask >> (_depth - 1)) & 1L) != 0);

        public bool Read()
        {
            SkipWhitespace();

            if (_consumed >= _buffer.Length)
            {
                if (_isFinalBlock)
                {
                    if (_depth > 0 || _expectingColon || _expectingValue || _expectingPropertyName)
                    {
                        throw new JsonException("Unexpected end of JSON input.");
                    }
                }

                return false;
            }

            if (_expectingColon)
            {
                if (_buffer[_consumed] != (byte)':')
                {
                    throw new JsonException("Expected ':' after JSON property name.");
                }

                _consumed = _consumed + 1;
                _expectingColon = false;
                _expectingValue = true;
                SkipWhitespace();
                if (_consumed >= _buffer.Length)
                {
                    if (_isFinalBlock)
                    {
                        throw new JsonException("Unexpected end of JSON input after ':'.");
                    }

                    return false;
                }
            }

            if (_needsComma)
            {
                byte peek = _buffer[_consumed];
                if (peek == (byte)'}' && InObject)
                {
                    return ReadEndObject();
                }

                if (peek == (byte)']' && !InObject && _depth > 0)
                {
                    return ReadEndArray();
                }

                if (peek != (byte)',')
                {
                    throw new JsonException("Expected ',' or closing container delimiter in JSON.");
                }

                _consumed = _consumed + 1;
                _needsComma = false;
                if (InObject)
                {
                    _expectingPropertyName = true;
                }
                else
                {
                    _expectingValue = true;
                }

                SkipWhitespace();
                if (_consumed >= _buffer.Length)
                {
                    if (_isFinalBlock)
                    {
                        throw new JsonException("Unexpected end of JSON input after ','.");
                    }

                    return false;
                }

                byte afterComma = _buffer[_consumed];
                if (afterComma == (byte)'}' && InObject)
                {
                    if (!_options.AllowTrailingCommas)
                    {
                        throw new JsonException("Trailing comma is not allowed in JSON object.");
                    }

                    _expectingPropertyName = false;
                    return ReadEndObject();
                }

                if (afterComma == (byte)']' && !InObject && _depth > 0)
                {
                    if (!_options.AllowTrailingCommas)
                    {
                        throw new JsonException("Trailing comma is not allowed in JSON array.");
                    }

                    _expectingValue = false;
                    return ReadEndArray();
                }
            }

            if (_depth == 0 && _hasRootValue)
            {
                throw new JsonException("Unexpected trailing data after JSON root value.");
            }

            byte b = _buffer[_consumed];
            if (_expectingPropertyName)
            {
                if (b == (byte)'}' && InObject && !_needsComma)
                {
                    // Empty object {}
                    if (_tokenType == JsonTokenType.StartObject)
                    {
                        _expectingPropertyName = false;
                        return ReadEndObject();
                    }
                }

                if (b != (byte)'"')
                {
                    throw new JsonException("Expected JSON property name string.");
                }

                return ReadStringToken(true);
            }

            if (b == (byte)'}')
            {
                if (!InObject || _expectingValue)
                {
                    throw new JsonException("Unexpected '}' in JSON.");
                }

                return ReadEndObject();
            }

            if (b == (byte)']')
            {
                if (_depth == 0 || InObject || (_expectingValue && _tokenType != JsonTokenType.StartArray))
                {
                    throw new JsonException("Unexpected ']' in JSON.");
                }

                return ReadEndArray();
            }

            if (b == (byte)'{')
            {
                return ReadStartObject();
            }

            if (b == (byte)'[')
            {
                return ReadStartArray();
            }

            if (b == (byte)'"')
            {
                return ReadStringToken(false);
            }

            if (b == (byte)'t')
            {
                return ReadLiteral(JsonTokenType.True, (byte)'t', (byte)'r', (byte)'u', (byte)'e', 4);
            }

            if (b == (byte)'f')
            {
                return ReadFalseLiteral();
            }

            if (b == (byte)'n')
            {
                return ReadLiteral(JsonTokenType.Null, (byte)'n', (byte)'u', (byte)'l', (byte)'l', 4);
            }

            if (b == (byte)'-' || (b >= (byte)'0' && b <= (byte)'9'))
            {
                return ReadNumberToken();
            }

            throw new JsonException("Unexpected character in JSON input.");
        }

        public string GetString()
        {
            if (_tokenType == JsonTokenType.Null)
            {
                return null;
            }

            if (_tokenType != JsonTokenType.String && _tokenType != JsonTokenType.PropertyName)
            {
                throw new InvalidOperationException("Current JSON token is not a string or property name.");
            }

            if (!_valueHasEscapes)
            {
                return DecodeUtf8Strict(_buffer, _valueStart, _valueLength);
            }

            return UnescapeString(_buffer, _valueStart, _valueLength);
        }

        public bool ValueTextEquals(string text)
        {
            if (_tokenType != JsonTokenType.String && _tokenType != JsonTokenType.PropertyName)
            {
                throw new InvalidOperationException("Current JSON token is not a string or property name.");
            }

            return string.Equals(GetString(), text);
        }

        public bool GetBoolean()
        {
            if (_tokenType == JsonTokenType.True)
            {
                return true;
            }

            if (_tokenType == JsonTokenType.False)
            {
                return false;
            }

            throw new InvalidOperationException("Current JSON token is not a boolean.");
        }

        public bool TryGetInt32(out int value)
        {
            value = 0;
            if (!TryGetInt64(out long longVal))
            {
                return false;
            }

            if (longVal < -2147483648L || longVal > 2147483647L)
            {
                return false;
            }

            value = (int)longVal;
            return true;
        }

        public int GetInt32()
        {
            if (!TryGetInt32(out int value))
            {
                throw new FormatException("JSON number cannot be represented as Int32.");
            }

            return value;
        }

        public bool TryGetInt64(out long value)
        {
            value = 0;
            if (_tokenType != JsonTokenType.Number || _valueLength == 0)
            {
                return false;
            }

            string text = DecodeAscii(_buffer, _valueStart, _valueLength);
            return long.TryParse(text, out value);
        }

        public long GetInt64()
        {
            if (!TryGetInt64(out long value))
            {
                throw new FormatException("JSON number cannot be represented as Int64.");
            }

            return value;
        }

        public bool TryGetDouble(out double value)
        {
            value = 0.0;
            if (_tokenType != JsonTokenType.Number || _valueLength == 0)
            {
                return false;
            }

            int pos = _valueStart;
            int end = _valueStart + _valueLength;
            bool negative = false;
            if (_buffer[pos] == (byte)'-')
            {
                negative = true;
                pos = pos + 1;
            }

            double result = 0.0;
            while (pos < end && _buffer[pos] >= (byte)'0' && _buffer[pos] <= (byte)'9')
            {
                result = result * 10.0 + (_buffer[pos] - (byte)'0');
                pos = pos + 1;
            }

            if (pos < end && _buffer[pos] == (byte)'.')
            {
                pos = pos + 1;
                double scale = 0.1;
                while (pos < end && _buffer[pos] >= (byte)'0' && _buffer[pos] <= (byte)'9')
                {
                    result = result + (_buffer[pos] - (byte)'0') * scale;
                    scale = scale * 0.1;
                    pos = pos + 1;
                }
            }

            if (pos < end && (_buffer[pos] == (byte)'e' || _buffer[pos] == (byte)'E'))
            {
                pos = pos + 1;
                bool expNeg = false;
                if (pos < end && (_buffer[pos] == (byte)'+' || _buffer[pos] == (byte)'-'))
                {
                    expNeg = _buffer[pos] == (byte)'-';
                    pos = pos + 1;
                }

                int exp = 0;
                while (pos < end && _buffer[pos] >= (byte)'0' && _buffer[pos] <= (byte)'9')
                {
                    if (exp < 1000)
                    {
                        exp = exp * 10 + (_buffer[pos] - (byte)'0');
                    }

                    pos = pos + 1;
                }

                double factor = 1.0;
                double base10 = 10.0;
                int e = exp;
                while (e > 0)
                {
                    if ((e & 1) != 0)
                    {
                        factor = factor * base10;
                    }

                    base10 = base10 * base10;
                    e = e >> 1;
                }

                if (expNeg)
                {
                    result = result / factor;
                }
                else
                {
                    result = result * factor;
                }
            }

            value = negative ? -result : result;
            return true;
        }

        public double GetDouble()
        {
            if (!TryGetDouble(out double value))
            {
                throw new FormatException("JSON number cannot be represented as Double.");
            }

            return value;
        }

        public void Skip()
        {
            if (_tokenType == JsonTokenType.PropertyName)
            {
                if (!Read())
                {
                    throw new JsonException("Incomplete JSON value during Skip.");
                }
            }

            if (_tokenType == JsonTokenType.StartObject || _tokenType == JsonTokenType.StartArray)
            {
                int targetDepth = _depth - 1;
                while (_depth > targetDepth)
                {
                    if (!Read())
                    {
                        throw new JsonException("Incomplete JSON container during Skip.");
                    }
                }
            }
        }

        private bool ReadStartObject()
        {
            if (_depth >= EffectiveMaxDepth)
            {
                throw new JsonException("JSON maximum depth exceeded.");
            }

            _tokenStart = _consumed;
            _valueStart = _consumed;
            _valueLength = 1;
            _valueHasEscapes = false;
            _consumed = _consumed + 1;
            _containerMask = _containerMask | (1L << _depth);
            _depth = _depth + 1;
            _tokenType = JsonTokenType.StartObject;
            _expectingPropertyName = true;
            _expectingValue = false;
            _needsComma = false;
            return true;
        }

        private bool ReadEndObject()
        {
            _tokenStart = _consumed;
            _valueStart = _consumed;
            _valueLength = 1;
            _valueHasEscapes = false;
            _consumed = _consumed + 1;
            _depth = _depth - 1;
            _containerMask = _containerMask & ~(1L << _depth);
            _tokenType = JsonTokenType.EndObject;
            _expectingPropertyName = false;
            _expectingColon = false;
            _expectingValue = false;
            if (_depth == 0)
            {
                _hasRootValue = true;
                _needsComma = false;
            }
            else
            {
                _needsComma = true;
            }

            return true;
        }

        private bool ReadStartArray()
        {
            if (_depth >= EffectiveMaxDepth)
            {
                throw new JsonException("JSON maximum depth exceeded.");
            }

            _tokenStart = _consumed;
            _valueStart = _consumed;
            _valueLength = 1;
            _valueHasEscapes = false;
            _consumed = _consumed + 1;
            _containerMask = _containerMask & ~(1L << _depth);
            _depth = _depth + 1;
            _tokenType = JsonTokenType.StartArray;
            _expectingPropertyName = false;
            _expectingValue = true;
            _needsComma = false;
            return true;
        }

        private bool ReadEndArray()
        {
            _tokenStart = _consumed;
            _valueStart = _consumed;
            _valueLength = 1;
            _valueHasEscapes = false;
            _consumed = _consumed + 1;
            _depth = _depth - 1;
            _tokenType = JsonTokenType.EndArray;
            _expectingPropertyName = false;
            _expectingColon = false;
            _expectingValue = false;
            if (_depth == 0)
            {
                _hasRootValue = true;
                _needsComma = false;
            }
            else
            {
                _needsComma = true;
            }

            return true;
        }

        private bool ReadStringToken(bool isPropertyName)
        {
            int start = _consumed;
            int i = start + 1;
            int len = _buffer.Length;
            bool hasEscapes = false;

            while (i < len)
            {
                byte c = _buffer[i];
                if (c == (byte)'"')
                {
                    _tokenStart = start;
                    _valueStart = start + 1;
                    _valueLength = i - (start + 1);
                    _valueHasEscapes = hasEscapes;
                    _consumed = i + 1;

                    if (isPropertyName)
                    {
                        _tokenType = JsonTokenType.PropertyName;
                        _expectingPropertyName = false;
                        _expectingColon = true;
                        _expectingValue = false;
                        _needsComma = false;
                    }
                    else
                    {
                        _tokenType = JsonTokenType.String;
                        FinishScalarValue();
                    }

                    return true;
                }

                if (c == (byte)'\\')
                {
                    hasEscapes = true;
                    if (i + 1 >= len)
                    {
                        if (!_isFinalBlock)
                        {
                            return false;
                        }

                        throw new JsonException("Unterminated escape sequence in JSON string.");
                    }

                    byte esc = _buffer[i + 1];
                    if (esc == (byte)'"' || esc == (byte)'\\' || esc == (byte)'/' ||
                        esc == (byte)'b' || esc == (byte)'f' || esc == (byte)'n' ||
                        esc == (byte)'r' || esc == (byte)'t')
                    {
                        i = i + 2;
                        continue;
                    }

                    if (esc == (byte)'u')
                    {
                        if (i + 5 >= len)
                        {
                            if (!_isFinalBlock)
                            {
                                return false;
                            }

                            throw new JsonException("Incomplete Unicode escape in JSON string.");
                        }

                        for (int h = 0; h < 4; h++)
                        {
                            if (HexValue(_buffer[i + 2 + h]) < 0)
                            {
                                throw new JsonException("Invalid hex digit in JSON Unicode escape.");
                            }
                        }

                        i = i + 6;
                        continue;
                    }

                    throw new JsonException("Invalid escape character in JSON string.");
                }

                if (c < 0x20)
                {
                    throw new JsonException("Unescaped control character in JSON string.");
                }

                i = i + 1;
            }

            if (!_isFinalBlock)
            {
                return false;
            }

            throw new JsonException("Unterminated JSON string.");
        }

        private bool ReadNumberToken()
        {
            int start = _consumed;
            int i = start;
            int len = _buffer.Length;

            if (_buffer[i] == (byte)'-')
            {
                i = i + 1;
                if (i >= len)
                {
                    if (!_isFinalBlock)
                    {
                        return false;
                    }

                    throw new JsonException("Invalid JSON number.");
                }
            }

            if (_buffer[i] == (byte)'0')
            {
                i = i + 1;
                if (i < len && _buffer[i] >= (byte)'0' && _buffer[i] <= (byte)'9')
                {
                    throw new JsonException("Leading zeros are not allowed in JSON numbers.");
                }
            }
            else if (_buffer[i] >= (byte)'1' && _buffer[i] <= (byte)'9')
            {
                i = i + 1;
                while (i < len && _buffer[i] >= (byte)'0' && _buffer[i] <= (byte)'9')
                {
                    i = i + 1;
                }
            }
            else
            {
                throw new JsonException("Invalid JSON number.");
            }

            if (i < len && _buffer[i] == (byte)'.')
            {
                i = i + 1;
                if (i >= len)
                {
                    if (!_isFinalBlock)
                    {
                        return false;
                    }

                    throw new JsonException("Incomplete fractional JSON number.");
                }

                if (_buffer[i] < (byte)'0' || _buffer[i] > (byte)'9')
                {
                    throw new JsonException("Invalid fractional JSON number.");
                }

                while (i < len && _buffer[i] >= (byte)'0' && _buffer[i] <= (byte)'9')
                {
                    i = i + 1;
                }
            }

            if (i < len && (_buffer[i] == (byte)'e' || _buffer[i] == (byte)'E'))
            {
                i = i + 1;
                if (i >= len)
                {
                    if (!_isFinalBlock)
                    {
                        return false;
                    }

                    throw new JsonException("Incomplete exponent in JSON number.");
                }

                if (_buffer[i] == (byte)'+' || _buffer[i] == (byte)'-')
                {
                    i = i + 1;
                    if (i >= len)
                    {
                        if (!_isFinalBlock)
                        {
                            return false;
                        }

                        throw new JsonException("Incomplete exponent in JSON number.");
                    }
                }

                if (_buffer[i] < (byte)'0' || _buffer[i] > (byte)'9')
                {
                    throw new JsonException("Invalid exponent in JSON number.");
                }

                while (i < len && _buffer[i] >= (byte)'0' && _buffer[i] <= (byte)'9')
                {
                    i = i + 1;
                }
            }

            if (i >= len && !_isFinalBlock)
            {
                // More digits, fraction or exponent may arrive in the next chunk.
                return false;
            }

            if (i < len && !IsDelimiter(_buffer[i]))
            {
                throw new JsonException("Unexpected character after JSON number.");
            }

            _tokenStart = start;
            _valueStart = start;
            _valueLength = i - start;
            _valueHasEscapes = false;
            _consumed = i;
            _tokenType = JsonTokenType.Number;
            FinishScalarValue();
            return true;
        }

        private bool ReadLiteral(JsonTokenType kind, byte b0, byte b1, byte b2, byte b3, int length)
        {
            int start = _consumed;
            int available = _buffer.Length - start;
            if (available < length)
            {
                if (available >= 1 && _buffer[start] != b0) { throw new JsonException("Invalid JSON literal."); }
                if (available >= 2 && _buffer[start + 1] != b1) { throw new JsonException("Invalid JSON literal."); }
                if (available >= 3 && _buffer[start + 2] != b2) { throw new JsonException("Invalid JSON literal."); }
                if (!_isFinalBlock)
                {
                    return false;
                }

                throw new JsonException("Incomplete JSON literal.");
            }

            if (_buffer[start] != b0 || _buffer[start + 1] != b1 || _buffer[start + 2] != b2 || _buffer[start + 3] != b3)
            {
                throw new JsonException("Invalid JSON literal.");
            }

            int after = start + length;
            if (after < _buffer.Length && !IsDelimiter(_buffer[after]))
            {
                throw new JsonException("Unexpected character after JSON literal.");
            }

            _tokenStart = start;
            _valueStart = start;
            _valueLength = length;
            _valueHasEscapes = false;
            _consumed = after;
            _tokenType = kind;
            FinishScalarValue();
            return true;
        }

        private bool ReadFalseLiteral()
        {
            int start = _consumed;
            int available = _buffer.Length - start;
            if (available < 5)
            {
                if (available >= 1 && _buffer[start] != (byte)'f') { throw new JsonException("Invalid JSON literal."); }
                if (available >= 2 && _buffer[start + 1] != (byte)'a') { throw new JsonException("Invalid JSON literal."); }
                if (available >= 3 && _buffer[start + 2] != (byte)'l') { throw new JsonException("Invalid JSON literal."); }
                if (available >= 4 && _buffer[start + 3] != (byte)'s') { throw new JsonException("Invalid JSON literal."); }
                if (!_isFinalBlock)
                {
                    return false;
                }

                throw new JsonException("Incomplete JSON literal.");
            }

            if (_buffer[start] != (byte)'f' || _buffer[start + 1] != (byte)'a' ||
                _buffer[start + 2] != (byte)'l' || _buffer[start + 3] != (byte)'s' ||
                _buffer[start + 4] != (byte)'e')
            {
                throw new JsonException("Invalid JSON literal.");
            }

            int after = start + 5;
            if (after < _buffer.Length && !IsDelimiter(_buffer[after]))
            {
                throw new JsonException("Unexpected character after JSON literal.");
            }

            _tokenStart = start;
            _valueStart = start;
            _valueLength = 5;
            _valueHasEscapes = false;
            _consumed = after;
            _tokenType = JsonTokenType.False;
            FinishScalarValue();
            return true;
        }

        private void FinishScalarValue()
        {
            _expectingPropertyName = false;
            _expectingColon = false;
            _expectingValue = false;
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

        private void SkipWhitespace()
        {
            while (_consumed < _buffer.Length)
            {
                byte c = _buffer[_consumed];
                if (c == 0x20 || c == 0x09 || c == 0x0A || c == 0x0D)
                {
                    _consumed = _consumed + 1;
                }
                else
                {
                    break;
                }
            }
        }

        private static bool IsDelimiter(byte c)
        {
            return c == 0x20 || c == 0x09 || c == 0x0A || c == 0x0D || c == (byte)',' || c == (byte)']' || c == (byte)'}';
        }

        private static int HexValue(byte b)
        {
            if (b >= (byte)'0' && b <= (byte)'9')
            {
                return b - (byte)'0';
            }

            if (b >= (byte)'a' && b <= (byte)'f')
            {
                return 10 + (b - (byte)'a');
            }

            if (b >= (byte)'A' && b <= (byte)'F')
            {
                return 10 + (b - (byte)'A');
            }

            return -1;
        }

        private static string DecodeAscii(ReadOnlySpan<byte> buffer, int start, int length)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < length; i++)
            {
                sb.Append((char)buffer[start + i]);
            }

            return sb.ToString();
        }

        private static string DecodeUtf8Strict(ReadOnlySpan<byte> buffer, int start, int length)
        {
            byte[] copy = new byte[length];
            for (int i = 0; i < length; i++)
            {
                copy[i] = buffer[start + i];
            }

            var utf8 = new UTF8Encoding(false, true);
            try
            {
                return utf8.GetString(copy, 0, length);
            }
            catch (DecoderFallbackException)
            {
                throw new JsonException("Invalid UTF-8 byte sequence in JSON string.");
            }
        }

        private static string UnescapeString(ReadOnlySpan<byte> buffer, int start, int length)
        {
            var sb = new StringBuilder();
            int end = start + length;
            int i = start;
            int segmentStart = start;

            while (i < end)
            {
                if (buffer[i] == (byte)'\\')
                {
                    if (i > segmentStart)
                    {
                        sb.Append(DecodeUtf8Strict(buffer, segmentStart, i - segmentStart));
                    }

                    byte esc = buffer[i + 1];
                    if (esc == (byte)'"') { sb.Append('"'); i = i + 2; }
                    else if (esc == (byte)'\\') { sb.Append('\\'); i = i + 2; }
                    else if (esc == (byte)'/') { sb.Append('/'); i = i + 2; }
                    else if (esc == (byte)'b') { sb.Append('\b'); i = i + 2; }
                    else if (esc == (byte)'f') { sb.Append('\f'); i = i + 2; }
                    else if (esc == (byte)'n') { sb.Append('\n'); i = i + 2; }
                    else if (esc == (byte)'r') { sb.Append('\r'); i = i + 2; }
                    else if (esc == (byte)'t') { sb.Append('\t'); i = i + 2; }
                    else if (esc == (byte)'u')
                    {
                        int codeUnit = (HexValue(buffer[i + 2]) << 12)
                            | (HexValue(buffer[i + 3]) << 8)
                            | (HexValue(buffer[i + 4]) << 4)
                            | HexValue(buffer[i + 5]);
                        sb.Append((char)codeUnit);
                        i = i + 6;
                    }
                    else
                    {
                        throw new JsonException("Invalid escape character in JSON string.");
                    }

                    segmentStart = i;
                }
                else
                {
                    i = i + 1;
                }
            }

            if (end > segmentStart)
            {
                sb.Append(DecodeUtf8Strict(buffer, segmentStart, end - segmentStart));
            }

            return sb.ToString();
        }
    }
}
