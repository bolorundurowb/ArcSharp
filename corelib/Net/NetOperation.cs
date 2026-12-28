using System.Threading;

namespace System.Net
{
    internal abstract class NetPendingOperation
    {
        internal abstract CancellationToken Token { get; }

        internal abstract void Cancel();

        internal abstract bool TryComplete();
    }
}
