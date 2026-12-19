namespace System.Text.Json
{
    public struct JsonReaderState
    {
        internal JsonReaderOptions _options;
        internal long _containerMask;
        internal int _depth;
        internal int _tokenType;
        internal bool _hasRootValue;
        internal bool _expectingPropertyName;
        internal bool _expectingColon;
        internal bool _expectingValue;
        internal bool _needsComma;
        internal long _totalBytesConsumed;

        public JsonReaderState(JsonReaderOptions options)
        {
            _options = options;
            _containerMask = 0;
            _depth = 0;
            _tokenType = 0;
            _hasRootValue = false;
            _expectingPropertyName = false;
            _expectingColon = false;
            _expectingValue = false;
            _needsComma = false;
            _totalBytesConsumed = 0;
        }

        public JsonReaderOptions Options => _options;
    }
}
