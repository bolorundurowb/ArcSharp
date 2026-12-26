using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO;

internal sealed class FileOperation
{
    internal readonly CancellationToken Token;
    private readonly FileStream _stream;
    private readonly Task<int> _task;
    private readonly byte[] _buffer;
    private readonly int _offset;
    private readonly long _id;

    internal FileOperation(FileStream stream, Task<int> task, byte[] buffer, int offset, long id, CancellationToken token)
    {
        _stream = stream;
        _task = task;
        _buffer = buffer;
        _offset = offset;
        _id = id;
        Token = token;
    }

    internal void Cancel() => NativeIO.Cancel(_id);

    internal bool TryComplete()
    {
        int error = NativeIO.Status(_id);
        if (error == -2)
        {
            return false;
        }
        int result = NativeIO.Finish(_id, _buffer, _offset);
        _stream.OnOperationCompleteUnlocked();
        Exception exception = null;
        if (error == -1)
        {
            exception = new TaskCanceledException(Token);
        }
        else if (error != 0)
        {
            exception = _stream.FileError(error);
        }
        else
        {
            _task.SetResultValueUnlocked(result);
        }
        AsyncScheduler.CompleteAndScheduleUnlocked(_task, exception);
        return true;
    }

    internal static void Stop() => NativeIO.Stop();
}
