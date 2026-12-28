using System.Net;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Sockets
{
    internal sealed class SocketOperation : NetPendingOperation
    {
        private readonly Socket _socket;
        private readonly Task _task;
        private readonly Task<int> _intTask;
        private readonly Task<Socket> _socketTask;
        private readonly byte[] _buffer;
        private readonly int _offset;
        private readonly int _kind;
        private readonly IPAddress _address;
        private readonly int _port;
        private readonly long _id;
        private readonly CancellationToken _token;

        private SocketOperation(Socket socket, Task task, Task<int> intTask, Task<Socket> socketTask, byte[] buffer, int offset, int kind, IPAddress address, int port, long id, CancellationToken token)
        {
            _socket = socket;
            _task = task;
            _intTask = intTask;
            _socketTask = socketTask;
            _buffer = buffer;
            _offset = offset;
            _kind = kind;
            _address = address;
            _port = port;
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
            if (_kind == 1)
            {
                long handle = NativeNet.FinishHandle(_id);
                if (error == -1)
                {
                    exception = new TaskCanceledException(_token);
                }
                else if (error != 0)
                {
                    exception = new SocketException(error);
                }
                else
                {
                    _socketTask.SetResultValueUnlocked(_socket.WrapAccepted(handle));
                }

                AsyncScheduler.CompleteAndScheduleUnlocked(_socketTask, exception);
                return true;
            }

            int result = NativeNet.Finish(_id, _buffer, _offset);
            if (_kind == 0)
            {
                if (error == -1)
                {
                    exception = new TaskCanceledException(_token);
                }
                else if (error != 0)
                {
                    exception = new SocketException(error);
                }
                else
                {
                    _socket.OnConnectComplete(_address, _port);
                }

                _socket.SendBusy = false;
                AsyncScheduler.CompleteAndScheduleUnlocked(_task, exception);
                return true;
            }

            if (error == -1)
            {
                exception = new TaskCanceledException(_token);
            }
            else if (error != 0)
            {
                exception = new SocketException(error);
            }
            else
            {
                _intTask.SetResultValueUnlocked(result);
            }

            if (_kind == 3 || _kind == 5)
            {
                _socket.ReceiveBusy = false;
            }
            else
            {
                _socket.SendBusy = false;
            }

            AsyncScheduler.CompleteAndScheduleUnlocked(_intTask, exception);
            return true;
        }

        internal static Task<Socket> StartAccept(Socket socket, CancellationToken token)
        {
            Task<Socket> task = new Task<Socket>();
            AsyncScheduler.EnterLock();
            AsyncScheduler.PollExternalUnlocked();
            try
            {
                socket.EnsureOpen();
                if (!AsyncScheduler.FileSubmissionOpenUnlocked)
                {
                    throw new InvalidOperationException("The network scheduler is closed.");
                }

                if (token.Source != null && token.Source.Cancelled)
                {
                    AsyncScheduler.CompleteAndScheduleUnlocked(task, new TaskCanceledException(token));
                }
                else
                {
                    long id = NativeNet.Submit(socket.Handle, 1, null, 0, 0, (int)socket.AddressFamily, null, 0, 0);
                    if (id == 0)
                    {
                        throw new SocketException((int)SocketError.NoBufferSpaceAvailable);
                    }

                    AsyncScheduler.RegisterNetUnlocked(new SocketOperation(socket, null, null, task, null, 0, 1, null, 0, id, token));
                }
            }
            finally
            {
                AsyncScheduler.Unlock();
            }

            return task;
        }

        internal static Task StartConnect(Socket socket, IPAddress address, int port, CancellationToken token)
        {
            Task task = new Task();
            AsyncScheduler.EnterLock();
            AsyncScheduler.PollExternalUnlocked();
            try
            {
                socket.EnsureOpen();
                if (socket.SendBusy)
                {
                    throw new InvalidOperationException("A send operation is already pending.");
                }

                if (!AsyncScheduler.FileSubmissionOpenUnlocked)
                {
                    throw new InvalidOperationException("The network scheduler is closed.");
                }

                if (token.Source != null && token.Source.Cancelled)
                {
                    AsyncScheduler.CompleteAndScheduleUnlocked(task, new TaskCanceledException(token));
                }
                else
                {
                    long id = NativeNet.Submit(socket.Handle, 0, null, 0, 0, (int)address.AddressFamily, address.GetAddressBytes(), port, address.AddressFamily == AddressFamily.InterNetworkV6 ? (int)address.ScopeId : 0);
                    if (id == 0)
                    {
                        throw new SocketException((int)SocketError.NoBufferSpaceAvailable);
                    }

                    socket.SendBusy = true;
                    AsyncScheduler.RegisterNetUnlocked(new SocketOperation(socket, task, null, null, null, 0, 0, address, port, id, token));
                }
            }
            finally
            {
                AsyncScheduler.Unlock();
            }

            return task;
        }

        internal static Task<int> StartTransfer(Socket socket, byte[] buffer, int offset, int count, int kind, IPAddress address, int port, CancellationToken token)
        {
            Task<int> task = new Task<int>();
            AsyncScheduler.EnterLock();
            AsyncScheduler.PollExternalUnlocked();
            try
            {
                socket.EnsureOpen();
                bool receive = kind == 3 || kind == 5;
                if (receive ? socket.ReceiveBusy : socket.SendBusy)
                {
                    throw new InvalidOperationException(receive ? "A receive operation is already pending." : "A send operation is already pending.");
                }

                if (!AsyncScheduler.FileSubmissionOpenUnlocked)
                {
                    throw new InvalidOperationException("The network scheduler is closed.");
                }

                if (token.Source != null && token.Source.Cancelled)
                {
                    AsyncScheduler.CompleteAndScheduleUnlocked(task, new TaskCanceledException(token));
                }
                else
                {
                    byte[] addr = address == null ? null : address.GetAddressBytes();
                    int family = address == null ? (int)socket.AddressFamily : (int)address.AddressFamily;
                    int scope = address != null && address.AddressFamily == AddressFamily.InterNetworkV6 ? (int)address.ScopeId : 0;
                    long id = NativeNet.Submit(socket.Handle, kind, buffer, offset, count, family, addr, port, scope);
                    if (id == 0)
                    {
                        throw new SocketException((int)SocketError.NoBufferSpaceAvailable);
                    }

                    if (receive)
                    {
                        socket.ReceiveBusy = true;
                    }
                    else
                    {
                        socket.SendBusy = true;
                    }

                    AsyncScheduler.RegisterNetUnlocked(new SocketOperation(socket, null, task, null, buffer, offset, kind, address, port, id, token));
                }
            }
            finally
            {
                AsyncScheduler.Unlock();
            }

            return task;
        }
    }
}
