using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Sockets
{
    public class NetworkStream : Stream
    {
        private readonly Socket _socket;
        private readonly bool _ownsSocket;
        private bool _disposed;

        public NetworkStream(Socket socket)
            : this(socket, false)
        {
        }

        public NetworkStream(Socket socket, bool ownsSocket)
        {
            if (socket == null)
            {
                throw new ArgumentNullException("socket");
            }

            _socket = socket;
            _ownsSocket = ownsSocket;
        }

        public override bool CanRead => !_disposed;

        public override bool CanWrite => !_disposed;

        public override bool CanSeek => false;

        public override long Length
        {
            get
            {
                throw new NotSupportedException("Network streams do not support seeking.");
            }
        }

        public override long Position
        {
            get
            {
                throw new NotSupportedException("Network streams do not support seeking.");
            }
            set
            {
                throw new NotSupportedException("Network streams do not support seeking.");
            }
        }

        public Socket Socket => _socket;

        public override int Read(byte[] buffer, int offset, int count)
        {
            EnsureOpen();
            return _socket.Receive(buffer, offset, count);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            EnsureOpen();
            System.Net.Sockets.Socket.ValidateBuffer(buffer, offset, count);
            int written = 0;
            while (written < count)
            {
                written += _socket.Send(buffer, offset + written, count - written);
            }
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException("Network streams do not support seeking.");
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException("Network streams do not support seeking.");
        }

        public override void Flush()
        {
            EnsureOpen();
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            EnsureOpen();
            return _socket.ReceiveAsync(buffer, offset, count, cancellationToken);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            EnsureOpen();
            System.Net.Sockets.Socket.ValidateBuffer(buffer, offset, count);
            return WriteAllAsync(buffer, offset, count, cancellationToken);
        }

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            EnsureOpen();
            return Task.CompletedTask;
        }

        public override void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_ownsSocket)
            {
                _socket.Dispose();
            }
        }

        private async Task WriteAllAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            int written = 0;
            while (written < count)
            {
                int sent = await _socket.SendAsync(buffer, offset + written, count - written, cancellationToken);
                written = written + sent;
            }
        }

        private void EnsureOpen()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("NetworkStream");
            }
        }
    }
}
