using System.IO;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Security
{
    public class SslStream : Stream
    {
        private readonly Stream _inner;
        private readonly Socket _socket;
        private readonly bool _leaveOpen;
        private long _tls;
        private bool _authenticated;
        private bool _disposed;

        public SslStream(Stream innerStream)
            : this(innerStream, false)
        {
        }

        public SslStream(Stream innerStream, bool leaveInnerStreamOpen)
        {
            if (innerStream == null)
            {
                throw new ArgumentNullException("innerStream");
            }

            NetworkStream network = innerStream as NetworkStream;
            if (network == null)
            {
                throw new ArgumentException("SslStream requires a NetworkStream.");
            }

            _inner = innerStream;
            _socket = network.Socket;
            _leaveOpen = leaveInnerStreamOpen;
        }

        public bool IsAuthenticated => _authenticated;

        public override bool CanRead => !_disposed;

        public override bool CanWrite => !_disposed;

        public override bool CanSeek => false;

        public override long Length
        {
            get
            {
                throw new NotSupportedException("SslStream does not support seeking.");
            }
        }

        public override long Position
        {
            get
            {
                throw new NotSupportedException("SslStream does not support seeking.");
            }
            set
            {
                throw new NotSupportedException("SslStream does not support seeking.");
            }
        }

        public void AuthenticateAsClient(string targetHost)
        {
            AuthenticateAsClientAsync(targetHost).GetAwaiter().GetResult();
        }

        public Task AuthenticateAsClientAsync(string targetHost)
        {
            return AuthenticateAsClientAsync(targetHost, CancellationToken.None);
        }

        public async Task AuthenticateAsClientAsync(string targetHost, CancellationToken cancellationToken)
        {
            if (targetHost == null)
            {
                throw new ArgumentNullException("targetHost");
            }

            if (_disposed)
            {
                throw new ObjectDisposedException("SslStream");
            }

            if (_tls == 0)
            {
                _tls = NativeNet.TlsCreate(_socket.Handle, targetHost);
                if (_tls == 0)
                {
                    throw new AuthenticationException("The TLS session could not be created.");
                }
            }

            await TlsOperation.Handshake(_tls, cancellationToken);
            _authenticated = true;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            WriteAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            EnsureReady();
            return TlsOperation.Transfer(_tls, buffer, offset, count, 9, cancellationToken);
        }

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            EnsureReady();
            int written = 0;
            while (written < count)
            {
                int sent = await TlsOperation.Transfer(_tls, buffer, offset + written, count - written, 8, cancellationToken);
                if (sent <= 0)
                {
                    throw new IOException("The TLS write failed.");
                }

                written = written + sent;
            }
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException("SslStream does not support seeking.");
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException("SslStream does not support seeking.");
        }

        public override void Flush()
        {
        }

        public override void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_tls != 0)
            {
                NativeNet.TlsDestroy(_tls);
                _tls = 0;
            }

            if (!_leaveOpen)
            {
                _inner.Dispose();
            }
        }

        private void EnsureReady()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("SslStream");
            }

            if (!_authenticated)
            {
                throw new InvalidOperationException("The SslStream has not been authenticated.");
            }
        }
    }

    internal sealed class TlsOperation : NetPendingOperation
    {
        private readonly Task _task;
        private readonly Task<int> _intTask;
        private readonly byte[] _buffer;
        private readonly int _offset;
        private readonly int _kind;
        private readonly long _id;
        private readonly CancellationToken _token;

        private TlsOperation(Task task, Task<int> intTask, byte[] buffer, int offset, int kind, long id, CancellationToken token)
        {
            _task = task;
            _intTask = intTask;
            _buffer = buffer;
            _offset = offset;
            _kind = kind;
            _id = id;
            _token = token;
        }

        internal override CancellationToken Token => _token;

        internal override void Cancel() => NativeNet.Cancel(_id);

        internal override bool TryComplete()
        {
            int error = NativeNet.Status(_id);
            if (error == -2)
            {
                return false;
            }

            Exception exception = null;
            if (_kind == 7)
            {
                NativeNet.Finish(_id, null, 0);
                if (error == -1)
                {
                    exception = new TaskCanceledException(_token);
                }
                else if (error != 0)
                {
                    exception = new AuthenticationException("The TLS handshake failed.");
                }

                AsyncScheduler.CompleteAndScheduleUnlocked(_task, exception);
                return true;
            }

            int result = NativeNet.Finish(_id, _buffer, _offset);
            if (error == -1)
            {
                exception = new TaskCanceledException(_token);
            }
            else if (error != 0)
            {
                exception = new IOException("The TLS transfer failed.");
            }
            else
            {
                _intTask.SetResultValueUnlocked(result);
            }

            AsyncScheduler.CompleteAndScheduleUnlocked(_intTask, exception);
            return true;
        }

        internal static Task Handshake(long tls, CancellationToken token)
        {
            Task task = new Task();
            AsyncScheduler.EnterLock();
            AsyncScheduler.PollExternalUnlocked();
            try
            {
                long id = NativeNet.Submit(tls, 7, null, 0, 0, 0, null, 0, 0);
                if (id == 0)
                {
                    throw new IOException("The TLS handshake could not be started.");
                }

                AsyncScheduler.RegisterNetUnlocked(new TlsOperation(task, null, null, 0, 7, id, token));
            }
            finally
            {
                AsyncScheduler.Unlock();
            }

            return task;
        }

        internal static Task<int> Transfer(long tls, byte[] buffer, int offset, int count, int kind, CancellationToken token)
        {
            Task<int> task = new Task<int>();
            AsyncScheduler.EnterLock();
            AsyncScheduler.PollExternalUnlocked();
            try
            {
                long id = NativeNet.Submit(tls, kind, buffer, offset, count, 0, null, 0, 0);
                if (id == 0)
                {
                    throw new IOException("The TLS transfer could not be started.");
                }

                AsyncScheduler.RegisterNetUnlocked(new TlsOperation(null, task, buffer, offset, kind, id, token));
            }
            finally
            {
                AsyncScheduler.Unlock();
            }

            return task;
        }
    }
}
