using System.Text;

namespace System.IO
{
    public class StreamReader : IDisposable
    {
        private readonly Stream _stream;
        private readonly bool _leaveOpen;
        private readonly bool _throwOnInvalidBytes;
        private readonly byte[] _byteBuffer;
        private int _bytePos;
        private int _byteLen;
        private bool _eof;
        private bool _bomChecked;
        private bool _disposed;

        public StreamReader(string path)
            : this(new FileStream(path, FileMode.Open, FileAccess.Read), Encoding.UTF8, false, 4096)
        {
        }

        public StreamReader(string path, Encoding encoding)
            : this(new FileStream(path, FileMode.Open, FileAccess.Read), encoding, false, 4096)
        {
        }

        public StreamReader(Stream stream)
            : this(stream, Encoding.UTF8, false, 4096)
        {
        }

        public StreamReader(Stream stream, Encoding encoding)
            : this(stream, encoding, false, 4096)
        {
        }

        public StreamReader(Stream stream, Encoding encoding, bool leaveOpen, int bufferSize)
        {
            if (stream == null)
            {
                throw new ArgumentNullException("stream");
            }

            if (encoding == null)
            {
                throw new ArgumentNullException("encoding");
            }

            if (!stream.CanRead)
            {
                throw new ArgumentException("Stream was not readable.");
            }

            if (bufferSize <= 0)
            {
                throw new ArgumentOutOfRangeException("bufferSize");
            }

            _stream = stream;
            _leaveOpen = leaveOpen;
            _throwOnInvalidBytes = encoding is UTF8Encoding utf8 && utf8.ThrowOnInvalidBytes;
            _byteBuffer = new byte[bufferSize < 16 ? 16 : bufferSize];
        }

        public bool EndOfStream
        {
            get
            {
                EnsureNotDisposed();
                if (_bytePos < _byteLen)
                {
                    return false;
                }

                FillBuffer();
                return _bytePos >= _byteLen;
            }
        }

        public int Read()
        {
            EnsureNotDisposed();
            int cp = ReadNextCodePoint();
            return cp;
        }

        public string ReadLine()
        {
            EnsureNotDisposed();
            if (EndOfStream)
            {
                return null;
            }

            var sb = new StringBuilder();
            while (true)
            {
                int cp = ReadNextCodePoint();
                if (cp < 0)
                {
                    break;
                }

                if (cp == '\n')
                {
                    break;
                }

                if (cp == '\r')
                {
                    if (!EndOfStream && _byteBuffer[_bytePos] == '\n')
                    {
                        _bytePos++;
                    }

                    break;
                }

                AppendCodePoint(sb, cp);
            }

            return sb.ToString();
        }

        public string ReadToEnd()
        {
            EnsureNotDisposed();
            var sb = new StringBuilder();
            while (true)
            {
                int cp = ReadNextCodePoint();
                if (cp < 0)
                {
                    break;
                }

                AppendCodePoint(sb, cp);
            }

            return sb.ToString();
        }

        public void Close()
        {
            Dispose();
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                if (!_leaveOpen)
                {
                    _stream.Dispose();
                }
            }
        }

        private int ReadNextCodePoint()
        {
            if (!EnsureBytes(1))
            {
                return -1;
            }

            int b0 = _byteBuffer[_bytePos];
            if (b0 < 0x80)
            {
                _bytePos++;
                return b0;
            }

            int needed = 1;
            if (b0 >= 0xC2 && b0 <= 0xDF)
            {
                needed = 2;
            }
            else if (b0 >= 0xE0 && b0 <= 0xEF)
            {
                needed = 3;
            }
            else if (b0 >= 0xF0 && b0 <= 0xF4)
            {
                needed = 4;
            }

            EnsureBytes(needed);
            int i = _bytePos;
            int cp = UTF8Encoding.DecodeOne(_byteBuffer, ref i, _byteLen, _throwOnInvalidBytes);
            _bytePos = i;
            return cp;
        }

        private bool EnsureBytes(int count)
        {
            while (_byteLen - _bytePos < count && !_eof)
            {
                FillBuffer();
            }

            return _byteLen - _bytePos >= 1;
        }

        private void FillBuffer()
        {
            int remaining = _byteLen - _bytePos;
            if (remaining > 0 && _bytePos > 0)
            {
                for (int i = 0; i < remaining; i++)
                {
                    _byteBuffer[i] = _byteBuffer[_bytePos + i];
                }
            }

            _bytePos = 0;
            _byteLen = remaining;
            int read = _stream.Read(_byteBuffer, _byteLen, _byteBuffer.Length - _byteLen);
            if (read == 0)
            {
                _eof = true;
                return;
            }

            _byteLen += read;
            if (!_bomChecked)
            {
                _bomChecked = true;
                if (_byteLen >= 3 && _byteBuffer[0] == 0xEF && _byteBuffer[1] == 0xBB && _byteBuffer[2] == 0xBF)
                {
                    _bytePos = 3;
                }
            }
        }

        private static void AppendCodePoint(StringBuilder sb, int cp)
        {
            if (cp <= 0xFFFF)
            {
                sb.Append((char)cp);
            }
            else
            {
                int adj = cp - 0x10000;
                sb.Append((char)(0xD800 + (adj >> 10)));
                sb.Append((char)(0xDC00 + (adj & 0x3FF)));
            }
        }

        private void EnsureNotDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("StreamReader");
            }
        }
    }
}
