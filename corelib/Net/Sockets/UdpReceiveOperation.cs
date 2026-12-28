using System.Net;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Sockets
{
    internal sealed class UdpReceiveOperation : NetPendingOperation
    {
        private readonly Socket _socket;
        private readonly Task<UdpReceiveResult> _task;
        private readonly byte[] _buffer;
        private readonly long _id;

        private UdpReceiveOperation(Socket socket, Task<UdpReceiveResult> task, byte[] buffer, long id)
        {
            _socket = socket;
            _task = task;
            _buffer = buffer;
            _id = id;
        }

        internal override CancellationToken Token => CancellationToken.None;

        internal override void Cancel() => NativeNet.Cancel(_id);

        internal override bool TryComplete()
        {
            int error = NativeNet.Status(_id);
            if (error == -2)
            {
                return false;
            }

            int received = NativeNet.Finish(_id, _buffer, 0);
            Exception exception = null;
            if (error != 0)
            {
                exception = new SocketException(error);
            }
            else
            {
                IPEndPoint endpoint = Socket.LastEndPoint();
                byte[] result = new byte[received];
                for (int i = 0; i < received; i++)
                {
                    result[i] = _buffer[i];
                }

                _task.SetResultValueUnlocked(new UdpReceiveResult(result, endpoint));
            }

            _socket.ReceiveBusy = false;
            AsyncScheduler.CompleteAndScheduleUnlocked(_task, exception);
            return true;
        }

        internal static Task<UdpReceiveResult> Start(Socket socket)
        {
            Task<UdpReceiveResult> task = new Task<UdpReceiveResult>();
            byte[] buffer = new byte[65507];
            AsyncScheduler.EnterLock();
            AsyncScheduler.PollExternalUnlocked();
            try
            {
                socket.EnsureOpen();
                if (socket.ReceiveBusy)
                {
                    throw new InvalidOperationException("A receive operation is already pending.");
                }

                if (!AsyncScheduler.FileSubmissionOpenUnlocked)
                {
                    throw new InvalidOperationException("The network scheduler is closed.");
                }

                long id = NativeNet.Submit(socket.Handle, 5, buffer, 0, buffer.Length, (int)socket.AddressFamily, null, 0, 0);
                if (id == 0)
                {
                    throw new SocketException((int)SocketError.NoBufferSpaceAvailable);
                }

                socket.ReceiveBusy = true;
                AsyncScheduler.RegisterNetUnlocked(new UdpReceiveOperation(socket, task, buffer, id));
            }
            finally
            {
                AsyncScheduler.Unlock();
            }

            return task;
        }
    }
}
