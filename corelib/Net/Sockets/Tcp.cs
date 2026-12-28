using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Sockets
{
    public class TcpListener
    {
        private readonly IPEndPoint _endpoint;
        private Socket _server;
        private bool _active;

        public TcpListener(IPAddress localaddr, int port)
        {
            if (localaddr == null)
            {
                throw new ArgumentNullException("localaddr");
            }

            _endpoint = new IPEndPoint(localaddr, port);
        }

        public TcpListener(IPEndPoint localEP)
        {
            if (localEP == null)
            {
                throw new ArgumentNullException("localEP");
            }

            _endpoint = localEP;
        }

        public EndPoint LocalEndpoint => _server == null ? _endpoint : _server.LocalEndPoint;

        public void Start()
        {
            Start(16);
        }

        public void Start(int backlog)
        {
            if (_active)
            {
                return;
            }

            _server = new Socket(_endpoint.Address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            _server.Bind(_endpoint);
            _server.Listen(backlog);
            _active = true;
        }

        public Socket AcceptSocket()
        {
            EnsureActive();
            return _server.Accept();
        }

        public TcpClient AcceptTcpClient()
        {
            return new TcpClient(AcceptSocket());
        }

        public Task<Socket> AcceptSocketAsync()
        {
            return AcceptSocketAsync(CancellationToken.None);
        }

        public Task<Socket> AcceptSocketAsync(CancellationToken cancellationToken)
        {
            EnsureActive();
            return _server.AcceptAsync(cancellationToken);
        }

        public Task<TcpClient> AcceptTcpClientAsync()
        {
            return AcceptTcpClientAsync(CancellationToken.None);
        }

        public async Task<TcpClient> AcceptTcpClientAsync(CancellationToken cancellationToken)
        {
            Socket socket = await AcceptSocketAsync(cancellationToken);
            return new TcpClient(socket);
        }

        public void Stop()
        {
            _active = false;
            if (_server != null)
            {
                _server.Dispose();
                _server = null;
            }
        }

        private void EnsureActive()
        {
            if (!_active || _server == null)
            {
                throw new InvalidOperationException("The listener has not been started.");
            }
        }
    }

    public class TcpClient : IDisposable
    {
        private Socket _socket;
        private NetworkStream _stream;
        private bool _disposed;

        public TcpClient()
        {
        }

        public TcpClient(AddressFamily family)
        {
            _socket = new Socket(family, SocketType.Stream, ProtocolType.Tcp);
        }

        internal TcpClient(Socket socket)
        {
            _socket = socket;
        }

        public Socket Client
        {
            get
            {
                EnsureSocket();
                return _socket;
            }
            set => _socket = value;
        }

        public bool Connected => _socket != null && _socket.Connected;

        public void Connect(string hostname, int port)
        {
            IPAddress[] addresses = Dns.GetHostAddresses(hostname);
            Connect(addresses[0], port);
        }

        public void Connect(IPAddress address, int port)
        {
            EnsureSocket(address.AddressFamily);
            _socket.Connect(address, port);
        }

        public void Connect(IPEndPoint remoteEP)
        {
            Connect(remoteEP.Address, remoteEP.Port);
        }

        public Task ConnectAsync(string hostname, int port)
        {
            return ConnectAsync(hostname, port, CancellationToken.None);
        }

        public async Task ConnectAsync(string hostname, int port, CancellationToken cancellationToken)
        {
            IPAddress[] addresses = await Dns.GetHostAddressesAsync(hostname, cancellationToken);
            await ConnectAsync(addresses[0], port, cancellationToken);
        }

        public Task ConnectAsync(IPAddress address, int port)
        {
            return ConnectAsync(address, port, CancellationToken.None);
        }

        public Task ConnectAsync(IPAddress address, int port, CancellationToken cancellationToken)
        {
            EnsureSocket(address.AddressFamily);
            return _socket.ConnectAsync(address, port, cancellationToken);
        }

        public NetworkStream GetStream()
        {
            if (_socket == null || !_socket.Connected)
            {
                throw new InvalidOperationException("The TcpClient is not connected.");
            }

            if (_stream == null)
            {
                _stream = new NetworkStream(_socket, false);
            }

            return _stream;
        }

        public void Close()
        {
            Dispose();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_stream != null)
            {
                _stream.Dispose();
                _stream = null;
            }

            if (_socket != null)
            {
                _socket.Dispose();
                _socket = null;
            }
        }

        private void EnsureSocket()
        {
            if (_socket == null)
            {
                _socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            }
        }

        private void EnsureSocket(AddressFamily family)
        {
            if (_socket == null)
            {
                _socket = new Socket(family, SocketType.Stream, ProtocolType.Tcp);
            }
        }
    }
}
