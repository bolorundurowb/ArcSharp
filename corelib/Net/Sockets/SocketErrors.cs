namespace System.Net.Sockets
{
    public enum AddressFamily
    {
        Unspecified = 0,
        Unix = 1,
        InterNetwork = 2,
        InterNetworkV6 = 23
    }

    public enum SocketType
    {
        Stream = 1,
        Dgram = 2,
        Raw = 3
    }

    public enum ProtocolType
    {
        IP = 0,
        IPv6 = 41,
        Tcp = 6,
        Udp = 17
    }

    public enum SocketShutdown
    {
        Receive = 0,
        Send = 1,
        Both = 2
    }

    public enum SocketError
    {
        Success = 0,
        SocketError = -1,
        Interrupted = 10004,
        AccessDenied = 10013,
        Fault = 10014,
        InvalidArgument = 10022,
        TooManyOpenSockets = 10024,
        WouldBlock = 10035,
        InProgress = 10036,
        AlreadyInProgress = 10037,
        NotSocket = 10038,
        DestinationAddressRequired = 10039,
        MessageSize = 10040,
        ProtocolType = 10041,
        ProtocolOption = 10042,
        ProtocolNotSupported = 10043,
        SocketNotSupported = 10044,
        OperationNotSupported = 10045,
        ProtocolFamilyNotSupported = 10046,
        AddressFamilyNotSupported = 10047,
        AddressAlreadyInUse = 10048,
        AddressNotAvailable = 10049,
        NetworkDown = 10050,
        NetworkUnreachable = 10051,
        NetworkReset = 10052,
        ConnectionAborted = 10053,
        ConnectionReset = 10054,
        NoBufferSpaceAvailable = 10055,
        IsConnected = 10056,
        NotConnected = 10057,
        Shutdown = 10058,
        TimedOut = 10060,
        ConnectionRefused = 10061,
        HostDown = 10064,
        HostUnreachable = 10065,
        ProcessLimit = 10067,
        SystemNotReady = 10091,
        VersionNotSupported = 10092,
        NotInitialized = 10093,
        Disconnecting = 10101,
        HostNotFound = 11001,
        TryAgain = 11002,
        NoRecovery = 11003,
        NoData = 11004
    }

    public class SocketException : System.SystemException
    {
        public SocketException()
            : this(NativeError())
        {
        }

        public SocketException(int errorCode)
            : base(MessageFor(errorCode))
        {
            ErrorCode = errorCode;
        }

        public int ErrorCode { get; }

        public SocketError SocketErrorCode => (SocketError)ErrorCode;

        private static int NativeError()
        {
            int error = System.Net.NativeNet.LastError();
            return error == 0 ? (int)SocketError.SocketError : error;
        }

        private static string MessageFor(int errorCode)
        {
            if (errorCode == (int)SocketError.ConnectionRefused)
            {
                return "No connection could be made because the target machine actively refused it.";
            }

            if (errorCode == (int)SocketError.HostNotFound)
            {
                return "No such host is known.";
            }

            if (errorCode == (int)SocketError.TimedOut)
            {
                return "A connection attempt failed because the connected party did not properly respond after a period of time.";
            }

            if (errorCode == (int)SocketError.AddressAlreadyInUse)
            {
                return "Only one usage of each socket address is normally permitted.";
            }

            return "An error occurred while accessing the socket.";
        }
    }
}
