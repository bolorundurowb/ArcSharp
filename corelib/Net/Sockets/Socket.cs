using System.Net;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Sockets
{
    public class Socket : IDisposable
    {
        private long _handle = -1;
        private readonly AddressFamily _family;
        private readonly SocketType _type;
        private readonly ProtocolType _protocol;
        private bool _disposed;
        private bool _receiveBusy;
        private bool _sendBusy;
        private IPEndPoint _local;
        private IPEndPoint _remote;

        public Socket(AddressFamily family, SocketType type, ProtocolType protocol)
        {
            if (family != AddressFamily.InterNetwork && family != AddressFamily.InterNetworkV6)
            {
                throw new SocketException((int)SocketError.AddressFamilyNotSupported);
            }

            if (NativeNet.Startup() != 0)
            {
                throw new SocketException(NativeNet.LastError());
            }

            _family = family;
            _type = type;
            _protocol = protocol;
            _handle = NativeNet.Socket((int)family, (int)type, (int)protocol);
            if (_handle < 0)
            {
                throw new SocketException(NativeNet.LastError());
            }
        }

        internal Socket(long handle, AddressFamily family, SocketType type, ProtocolType protocol)
        {
            _handle = handle;
            _family = family;
            _type = type;
            _protocol = protocol;
        }

        ~Socket()
        {
            CloseHandle();
        }

        public AddressFamily AddressFamily => _family;

        public SocketType SocketType => _type;

        public ProtocolType ProtocolType => _protocol;

        public bool Connected => _remote != null && !_disposed;

        public EndPoint LocalEndPoint
        {
            get
            {
                EnsureOpen();
                if (_local == null)
                {
                    RefreshLocal();
                }

                return _local;
            }
        }

        public EndPoint RemoteEndPoint
        {
            get
            {
                EnsureOpen();
                if (_remote == null)
                {
                    RefreshRemote();
                }

                return _remote;
            }
        }

        public void Bind(EndPoint localEP)
        {
            IPEndPoint endpoint = RequireEndPoint(localEP);
            EnsureOpen();
            if (NativeNet.Bind(_handle, (int)endpoint.Address.AddressFamily, endpoint.Address.GetAddressBytes(), endpoint.Port, ScopeOf(endpoint.Address)) != 0)
            {
                throw new SocketException(NativeNet.LastError());
            }

            RefreshLocal();
        }

        public void Listen(int backlog)
        {
            EnsureOpen();
            if (backlog < 0)
            {
                backlog = 0;
            }

            if (NativeNet.Listen(_handle, backlog) != 0)
            {
                throw new SocketException(NativeNet.LastError());
            }
        }

        public Socket Accept()
        {
            EnsureOpen();
            long client = NativeNet.Accept(_handle);
            if (client < 0)
            {
                throw new SocketException(NativeNet.LastError());
            }

            return WrapAccepted(client);
        }

        public Task<Socket> AcceptAsync()
        {
            return AcceptAsync(CancellationToken.None);
        }

        public Task<Socket> AcceptAsync(CancellationToken cancellationToken)
        {
            EnsureOpen();
            return SocketOperation.StartAccept(this, cancellationToken);
        }

        public void Connect(EndPoint remoteEP)
        {
            IPEndPoint endpoint = RequireEndPoint(remoteEP);
            Connect(endpoint.Address, endpoint.Port);
        }

        public void Connect(IPAddress address, int port)
        {
            if (address == null)
            {
                throw new ArgumentNullException("address");
            }

            ValidatePort(port);

            EnsureOpen();
            if (NativeNet.Connect(_handle, (int)address.AddressFamily, address.GetAddressBytes(), port, ScopeOf(address)) != 0)
            {
                throw new SocketException(NativeNet.LastError());
            }

            _remote = new IPEndPoint(address, port);
            RefreshLocal();
        }

        public Task ConnectAsync(IPAddress address, int port)
        {
            return ConnectAsync(address, port, CancellationToken.None);
        }

        public Task ConnectAsync(IPAddress address, int port, CancellationToken cancellationToken)
        {
            if (address == null)
            {
                throw new ArgumentNullException("address");
            }

            ValidatePort(port);

            EnsureOpen();
            return SocketOperation.StartConnect(this, address, port, cancellationToken);
        }

        public int Send(byte[] buffer)
        {
            return Send(buffer, 0, buffer == null ? 0 : buffer.Length);
        }

        public int Send(byte[] buffer, int offset, int count)
        {
            ValidateBuffer(buffer, offset, count);
            EnsureOpen();
            int sent = NativeNet.Send(_handle, buffer, offset, count);
            if (sent < 0)
            {
                throw new SocketException(NativeNet.LastError());
            }

            return sent;
        }

        public Task<int> SendAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ValidateBuffer(buffer, offset, count);
            EnsureOpen();
            return SocketOperation.StartTransfer(this, buffer, offset, count, 2, null, 0, cancellationToken);
        }

        public int Receive(byte[] buffer)
        {
            return Receive(buffer, 0, buffer == null ? 0 : buffer.Length);
        }

        public int Receive(byte[] buffer, int offset, int count)
        {
            ValidateBuffer(buffer, offset, count);
            EnsureOpen();
            int received = NativeNet.Receive(_handle, buffer, offset, count);
            if (received < 0)
            {
                throw new SocketException(NativeNet.LastError());
            }

            return received;
        }

        public Task<int> ReceiveAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ValidateBuffer(buffer, offset, count);
            EnsureOpen();
            return SocketOperation.StartTransfer(this, buffer, offset, count, 3, null, 0, cancellationToken);
        }

        public int SendTo(byte[] buffer, EndPoint remoteEP)
        {
            return SendTo(buffer, 0, buffer == null ? 0 : buffer.Length, remoteEP);
        }

        public int SendTo(byte[] buffer, int offset, int count, EndPoint remoteEP)
        {
            ValidateBuffer(buffer, offset, count);
            IPEndPoint endpoint = RequireEndPoint(remoteEP);
            EnsureOpen();
            int sent = NativeNet.SendTo(_handle, buffer, offset, count, (int)endpoint.Address.AddressFamily, endpoint.Address.GetAddressBytes(), endpoint.Port, ScopeOf(endpoint.Address));
            if (sent < 0)
            {
                throw new SocketException(NativeNet.LastError());
            }

            return sent;
        }

        public Task<int> SendToAsync(byte[] buffer, int offset, int count, EndPoint remoteEP, CancellationToken cancellationToken)
        {
            ValidateBuffer(buffer, offset, count);
            IPEndPoint endpoint = RequireEndPoint(remoteEP);
            EnsureOpen();
            return SocketOperation.StartTransfer(this, buffer, offset, count, 4, endpoint.Address, endpoint.Port, cancellationToken);
        }

        public int ReceiveFrom(byte[] buffer, ref EndPoint remoteEP)
        {
            ValidateBuffer(buffer, 0, buffer == null ? 0 : buffer.Length);
            EnsureOpen();
            int received = NativeNet.ReceiveFrom(_handle, buffer, 0, buffer.Length);
            if (received < 0)
            {
                throw new SocketException(NativeNet.LastError());
            }

            remoteEP = LastEndPoint();
            return received;
        }

        public void Shutdown(SocketShutdown how)
        {
            EnsureOpen();
            if (NativeNet.Shutdown(_handle, (int)how) != 0)
            {
                throw new SocketException(NativeNet.LastError());
            }
        }

        public void Close()
        {
            Dispose();
        }

        public void Dispose()
        {
            CloseHandle();
            _disposed = true;
        }

        internal long Handle => _handle;

        internal bool ReceiveBusy
        {
            get => _receiveBusy;
            set => _receiveBusy = value;
        }

        internal bool SendBusy
        {
            get => _sendBusy;
            set => _sendBusy = value;
        }

        internal void OnConnectComplete(IPAddress address, int port)
        {
            _remote = new IPEndPoint(address, port);
            RefreshLocal();
        }

        internal Socket WrapAccepted(long client)
        {
            Socket socket = new Socket(client, _family, _type, _protocol);
            socket._remote = LastEndPoint();
            socket.RefreshLocal();
            return socket;
        }

        internal static IPEndPoint LastEndPoint()
        {
            int family = NativeNet.LastFamily();
            int length = family == (int)AddressFamily.InterNetworkV6 ? 16 : 4;
            byte[] address = new byte[length];
            NativeNet.LastAddress(address);
            IPAddress ip = new IPAddress(address, NativeNet.LastScope());
            return new IPEndPoint(ip, NativeNet.LastPort());
        }

        private void RefreshLocal()
        {
            if (NativeNet.GetSockName(_handle) == 0)
            {
                _local = LastEndPoint();
            }
        }

        private void RefreshRemote()
        {
            if (NativeNet.GetPeerName(_handle) == 0)
            {
                _remote = LastEndPoint();
            }
        }

        private void CloseHandle()
        {
            if (_handle < 0)
            {
                return;
            }

            AsyncScheduler.EnterLock();
            try
            {
                if (_handle >= 0)
                {
                    NativeNet.Close(_handle);
                    _handle = -1;
                }
            }
            finally
            {
                AsyncScheduler.Unlock();
            }
        }

        internal void EnsureOpen()
        {
            if (_disposed || _handle < 0)
            {
                throw new ObjectDisposedException("Socket");
            }
        }

        private static IPEndPoint RequireEndPoint(EndPoint endpoint)
        {
            if (endpoint == null)
            {
                throw new ArgumentNullException("endpoint");
            }

            IPEndPoint ip = endpoint as IPEndPoint;
            if (ip == null)
            {
                throw new ArgumentException("The endpoint must be an IPEndPoint.");
            }

            return ip;
        }

        private static int ScopeOf(IPAddress address)
        {
            return address.AddressFamily == AddressFamily.InterNetworkV6 ? (int)address.ScopeId : 0;
        }

        internal static void ValidateBuffer(byte[] buffer, int offset, int count)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException("buffer");
            }

            if (offset < 0 || count < 0 || offset > buffer.Length || count > buffer.Length - offset)
            {
                throw new ArgumentOutOfRangeException("count");
            }
        }

        private static void ValidatePort(int port)
        {
            if (port < 0 || port > 65535)
            {
                throw new ArgumentOutOfRangeException("port");
            }
        }
    }
}
