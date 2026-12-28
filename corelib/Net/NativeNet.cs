namespace System.Net
{
    internal static class NativeNet
    {
        internal static int Startup() => 0;

        internal static int LastError() => 0;

        internal static string Resolve(string host) => null;

        internal static long Socket(int family, int type, int protocol) => -1;

        internal static int Close(long handle) => 0;

        internal static int Bind(long handle, int family, byte[] address, int port, int scope) => -1;

        internal static int Listen(long handle, int backlog) => -1;

        internal static int Shutdown(long handle, int how) => -1;

        internal static int Connect(long handle, int family, byte[] address, int port, int scope) => -1;

        internal static long Accept(long handle) => -1;

        internal static int Send(long handle, byte[] buffer, int offset, int count) => -1;

        internal static int Receive(long handle, byte[] buffer, int offset, int count) => -1;

        internal static int SendTo(long handle, byte[] buffer, int offset, int count, int family, byte[] address, int port, int scope) => -1;

        internal static int ReceiveFrom(long handle, byte[] buffer, int offset, int count) => -1;

        internal static int GetSockName(long handle) => -1;

        internal static int GetPeerName(long handle) => -1;

        internal static int LastFamily() => 0;

        internal static int LastPort() => 0;

        internal static int LastScope() => 0;

        internal static void LastAddress(byte[] address) {}

        internal static long Submit(long handle, int kind, byte[] buffer, int offset, int count, int family, byte[] address, int port, int scope) => 0;

        internal static long SubmitDns(string host) => 0;

        internal static void Cancel(long id) {}

        internal static int Status(long id) => -2;

        internal static int Finish(long id, byte[] buffer, int offset) => 0;

        internal static string FinishText(long id) => null;

        internal static long FinishHandle(long id) => -1;

        internal static void Stop() {}

        internal static long TlsCreate(long socket, string host) => 0;

        internal static void TlsDestroy(long id) {}
    }
}
