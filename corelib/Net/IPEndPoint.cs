using System.Net.Sockets;

namespace System.Net
{
    public abstract class EndPoint
    {
        public abstract AddressFamily AddressFamily { get; }
    }

    public class IPEndPoint : EndPoint
    {
        public const int MinPort = 0;
        public const int MaxPort = 65535;

        private IPAddress _address;
        private int _port;

        public IPEndPoint(long address, int port)
            : this(new IPAddress(address), port)
        {
        }

        public IPEndPoint(IPAddress address, int port)
        {
            if (address == null)
            {
                throw new ArgumentNullException("address");
            }

            if (port < MinPort || port > MaxPort)
            {
                throw new ArgumentOutOfRangeException("port");
            }

            _address = address;
            _port = port;
        }

        public override AddressFamily AddressFamily => _address.AddressFamily;

        public IPAddress Address
        {
            get => _address;
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException("value");
                }

                _address = value;
            }
        }

        public int Port
        {
            get => _port;
            set
            {
                if (value < MinPort || value > MaxPort)
                {
                    throw new ArgumentOutOfRangeException("value");
                }

                _port = value;
            }
        }

        public override string ToString()
        {
            if (_address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                return "[" + _address + "]:" + _port;
            }

            return _address + ":" + _port;
        }

        public override bool Equals(object comparand)
        {
            IPEndPoint other = comparand as IPEndPoint;
            return other != null && other._port == _port && other._address.Equals(_address);
        }

        public override int GetHashCode() => _address.GetHashCode() + _port;
    }
}
