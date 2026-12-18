namespace System.Text.Json
{
    public struct JsonReaderOptions
    {
        private int _maxDepth;
        private bool _allowTrailingCommas;

        public int MaxDepth
        {
            get => _maxDepth;
            set
            {
                if (value < 0)
                {
                    throw new ArgumentOutOfRangeException("MaxDepth cannot be negative.");
                }

                _maxDepth = value;
            }
        }

        public bool AllowTrailingCommas
        {
            get => _allowTrailingCommas;
            set => _allowTrailingCommas = value;
        }
    }
}
