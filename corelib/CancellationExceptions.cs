using System.Threading;

namespace System
{
    public class OperationCanceledException : SystemException
    {
        public CancellationToken CancellationToken { get; }

        public OperationCanceledException() : this("The operation was canceled.", CancellationToken.None)
        {
        }

        public OperationCanceledException(string message) : this(message, CancellationToken.None)
        {
        }

        public OperationCanceledException(CancellationToken token) : this("The operation was canceled.", token)
        {
        }

        public OperationCanceledException(string message, CancellationToken token) : base(message)
        {
            CancellationToken = token;
        }
    }
}

namespace System.Threading.Tasks
{
    public class TaskCanceledException : OperationCanceledException
    {
        public TaskCanceledException() : base("A task was canceled.")
        {
        }

        public TaskCanceledException(string message) : base(message)
        {
        }

        internal TaskCanceledException(CancellationToken token) : base("A task was canceled.", token)
        {
        }
    }
}
