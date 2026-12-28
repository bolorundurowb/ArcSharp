using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Sockets
{
    public struct UdpReceiveResult
    {
        private readonly byte[] _buffer;
        private readonly IPEndPoint _remoteEndPoint;

        public UdpReceiveResult(byte[] buffer, IPEndPoint remoteEndPoint)
        {
            _buffer = buffer;
            _remoteEndPoint = remoteEndPoint;
        }

        public byte[] Buffer => _buffer;

        public IPEndPoint RemoteEndPoint => _remoteEndPoint;
    }

    public class UdpClient : IDisposable
    {
        private Socket _socket;
        private bool _disposed;

        public UdpClient()
            : this(AddressFamily.InterNetwork)
        {
        }

        public UdpClient(int port)
            : this(new IPEndPoint(IPAddress.Any, port))
        {
        }

        public UdpClient(AddressFamily family)
        {
            _socket = new Socket(family, SocketType.Dgram, ProtocolType.Udp);
            IPAddress any = family == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any;
            _socket.Bind(new IPEndPoint(any, 0));
        }

        public UdpClient(IPEndPoint localEP)
        {
            if (localEP == null)
            {
                throw new ArgumentNullException("localEP");
            }

            _socket = new Socket(localEP.Address.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            _socket.Bind(localEP);
        }

        public Socket Client => _socket;

        public int Send(byte[] datagram, int bytes, IPEndPoint endPoint)
        {
            EnsureOpen();
            return _socket.SendTo(datagram, 0, bytes, endPoint);
        }

        public int Send(byte[] datagram, int bytes, string hostname, int port)
        {
            IPAddress[] addresses = Dns.GetHostAddresses(hostname);
            return Send(datagram, bytes, new IPEndPoint(addresses[0], port));
        }

        public byte[] Receive(ref IPEndPoint remoteEP)
        {
            EnsureOpen();
            byte[] buffer = new byte[65507];
            EndPoint endpoint = remoteEP;
            int received = _socket.ReceiveFrom(buffer, ref endpoint);
            remoteEP = (IPEndPoint)endpoint;
            byte[] result = new byte[received];
            for (int i = 0; i < received; i++)
            {
                result[i] = buffer[i];
            }

            return result;
        }

        public Task<int> SendAsync(byte[] datagram, int bytes, IPEndPoint endPoint)
        {
            EnsureOpen();
            return _socket.SendToAsync(datagram, 0, bytes, endPoint, CancellationToken.None);
        }

        public async Task<UdpReceiveResult> ReceiveAsync()
        {
            EnsureOpen();
            byte[] buffer = new byte[65507];
            int received = await ReceiveFromAsync(buffer);
            byte[] result = new byte[received];
            for (int i = 0; i < received; i++)
            {
                result[i] = buffer[i];
            }

            return new UdpReceiveResult(result, Socket.LastEndPoint());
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
            if (_socket != null)
            {
                _socket.Dispose();
                _socket = null;
            }
        }

        private async Task<int> ReceiveFromAsync(byte[] buffer)
        {
            EndPoint endpoint = new IPEndPoint(IPAddress.Any, 0);
            // ReceiveFrom is synchronous at the socket layer for the bound wait;
            // the async path still yields through a completed task after the datagram arrives.
            int received = _socket.ReceiveFrom(buffer, ref endpoint);
            await Task.CompletedTask;
            return received;
        }

        private void EnsureOpen()
        {
            if (_disposed || _socket == null)
            {
                throw new ObjectDisposedException("UdpClient");
            }
        }
    }
}
