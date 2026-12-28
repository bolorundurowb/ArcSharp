using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net
{
    public static class Dns
    {
        public static IPAddress[] GetHostAddresses(string hostNameOrAddress)
        {
            if (hostNameOrAddress == null)
            {
                throw new ArgumentNullException("hostNameOrAddress");
            }

            if (hostNameOrAddress.Length == 0)
            {
                throw new ArgumentException("The parameter is empty.");
            }

            if (IPAddress.TryParse(hostNameOrAddress, out IPAddress literal))
            {
                IPAddress[] one = new IPAddress[1];
                one[0] = literal;
                return one;
            }

            if (NativeNet.Startup() != 0)
            {
                throw new SocketException(NativeNet.LastError());
            }

            string text = NativeNet.Resolve(hostNameOrAddress);
            if (text == null)
            {
                throw new SocketException(NativeNet.LastError());
            }

            return ParseAddresses(text);
        }

        public static Task<IPAddress[]> GetHostAddressesAsync(string hostNameOrAddress)
        {
            return GetHostAddressesAsync(hostNameOrAddress, CancellationToken.None);
        }

        public static Task<IPAddress[]> GetHostAddressesAsync(string hostNameOrAddress, CancellationToken cancellationToken)
        {
            if (hostNameOrAddress == null)
            {
                throw new ArgumentNullException("hostNameOrAddress");
            }

            if (hostNameOrAddress.Length == 0)
            {
                throw new ArgumentException("The parameter is empty.");
            }

            Task<IPAddress[]> task = new Task<IPAddress[]>();
            if (cancellationToken.IsCancellationRequested)
            {
                task.SetException(new TaskCanceledException(cancellationToken));
                return task;
            }
            if (IPAddress.TryParse(hostNameOrAddress, out IPAddress literal))
            {
                IPAddress[] one = new IPAddress[1];
                one[0] = literal;
                task.SetResult(one);
                return task;
            }

            AsyncScheduler.EnterLock();
            AsyncScheduler.PollExternalUnlocked();
            try
            {
                if (!AsyncScheduler.FileSubmissionOpenUnlocked)
                {
                    throw new InvalidOperationException("The network scheduler is closed.");
                }

                if (cancellationToken.Source != null && cancellationToken.Source.Cancelled)
                {
                    AsyncScheduler.CompleteAndScheduleUnlocked(task, new TaskCanceledException(cancellationToken));
                }
                else
                {
                    long id = NativeNet.SubmitDns(hostNameOrAddress);
                    if (id == 0)
                    {
                        throw new SocketException((int)SocketError.NoBufferSpaceAvailable);
                    }

                    AsyncScheduler.RegisterNetUnlocked(new DnsOperation(task, id, cancellationToken));
                }
            }
            finally
            {
                AsyncScheduler.Unlock();
            }

            return task;
        }

        internal static IPAddress[] ParseAddresses(string text)
        {
            string[] parts = text.Split('\n');
            IPAddress[] addresses = new IPAddress[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                addresses[i] = IPAddress.Parse(parts[i]);
            }

            return addresses;
        }
    }

    internal sealed class DnsOperation : NetPendingOperation
    {
        private readonly Task<IPAddress[]> _task;
        private readonly long _id;
        private readonly CancellationToken _token;

        internal DnsOperation(Task<IPAddress[]> task, long id, CancellationToken token)
        {
            _task = task;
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

            string text = NativeNet.FinishText(_id);
            Exception exception = null;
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
                _task.SetResultValueUnlocked(Dns.ParseAddresses(text));
            }

            AsyncScheduler.CompleteAndScheduleUnlocked(_task, exception);
            return true;
        }

        internal static void Stop() => NativeNet.Stop();
    }
}
