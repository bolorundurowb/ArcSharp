namespace System.Text.Json
{
    public struct JsonWriterOptions
    {
        private bool _indented;

        public bool Indented
        {
            get => _indented;
            set => _indented = value;
        }
    }
}
