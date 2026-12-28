// The exception types every ArcSharp program can throw and catch. The compiler
// embeds this file and compiles it with the program, so these are ordinary
// classes: they have a layout, a vtable, and a type descriptor like any other.
//
// The runtime builds the exceptions that the language itself raises, such as an
// index out of range, without running a constructor. It stores the message in
// the first field, so 'Message' has to stay the first instance field of
// Exception. The emitter also hands the runtime the type descriptors of the
// classes marked below, so renaming one needs a change in
// Emitter.RuntimeExceptionTypes.
//
// TypeInitializationException exposes the cause of a failed type initializer.
// The base Exception carries the message without a strong self-reference.

namespace System
{
    public class Exception
    {
        public Exception()
        {
            Message = "Exception of type 'System.Exception' was thrown.";
        }

        public Exception(string message)
        {
            Message = message;
        }

        public string Message { get; }
    }

    public class SystemException : Exception
    {
        public SystemException() : base("System error.")
        {
        }

        public SystemException(string message) : base(message)
        {
        }
    }

    public sealed class TypeInitializationException : SystemException
    {
        public string TypeName { get; }

        public Exception InnerException { get; }

        public TypeInitializationException(string fullTypeName, Exception innerException)
            : base("The type initializer for '" + fullTypeName + "' threw an exception.")
        {
            TypeName = fullTypeName;
            InnerException = innerException;
        }
    }

    public class ArithmeticException : SystemException
    {
        public ArithmeticException() : base("Overflow or underflow in the arithmetic operation.")
        {
        }

        public ArithmeticException(string message) : base(message)
        {
        }
    }

    // Raised by the runtime.
    public class DivideByZeroException : ArithmeticException
    {
        public DivideByZeroException() : base("Attempted to divide by zero.")
        {
        }

        public DivideByZeroException(string message) : base(message)
        {
        }
    }

    // Raised by the runtime.
    public class OverflowException : ArithmeticException
    {
        public OverflowException() : base("Arithmetic operation resulted in an overflow.")
        {
        }

        public OverflowException(string message) : base(message)
        {
        }
    }

    // Raised by the runtime.
    public class IndexOutOfRangeException : SystemException
    {
        public IndexOutOfRangeException() : base("Index was outside the bounds of the array.")
        {
        }

        public IndexOutOfRangeException(string message) : base(message)
        {
        }
    }

    // Raised by the runtime.
    public class InvalidCastException : SystemException
    {
        public InvalidCastException() : base("Specified cast is not valid.")
        {
        }

        public InvalidCastException(string message) : base(message)
        {
        }
    }

    // Raised by the runtime.
    public class NullReferenceException : SystemException
    {
        public NullReferenceException() : base("Object reference not set to an instance of an object.")
        {
        }

        public NullReferenceException(string message) : base(message)
        {
        }
    }

    // Raised by the runtime.
    public class ArrayTypeMismatchException : SystemException
    {
        public ArrayTypeMismatchException() : base("Attempted to access an element as a type incompatible with the array.")
        {
        }

        public ArrayTypeMismatchException(string message) : base(message)
        {
        }
    }

    public class ArgumentException : SystemException
    {
        public ArgumentException() : base("Value does not fall within the expected range.")
        {
        }

        public ArgumentException(string message) : base(message)
        {
        }
    }

    public class ArgumentNullException : ArgumentException
    {
        public ArgumentNullException() : base("Value cannot be null.")
        {
        }

        public ArgumentNullException(string message) : base(message)
        {
        }
    }

    public class ArgumentOutOfRangeException : ArgumentException
    {
        public ArgumentOutOfRangeException() : base("Specified argument was out of the range of valid values.")
        {
        }

        public ArgumentOutOfRangeException(string message) : base(message)
        {
        }
    }

    public class FormatException : SystemException
    {
        public FormatException() : base("Input string was not in a correct format.")
        {
        }

        public FormatException(string message) : base(message)
        {
        }
    }

    public class InvalidOperationException : SystemException
    {
        public InvalidOperationException() : base("Operation is not valid due to the current state of the object.")
        {
        }

        public InvalidOperationException(string message) : base(message)
        {
        }
    }

    public class TimeoutException : SystemException
    {
        public TimeoutException() : base("The operation has timed out.")
        {
        }

        public TimeoutException(string message) : base(message)
        {
        }
    }

    public class NotSupportedException : SystemException
    {
        public NotSupportedException() : base("Specified method is not supported.")
        {
        }

        public NotSupportedException(string message) : base(message)
        {
        }
    }

    public class NotImplementedException : SystemException
    {
        public NotImplementedException() : base("The method or operation is not implemented.")
        {
        }

        public NotImplementedException(string message) : base(message)
        {
        }
    }

    public class SynchronizationLockException : SystemException
    {
        public SynchronizationLockException() : base("Object synchronization method was called from an unsynchronized block of code.")
        {
        }

        public SynchronizationLockException(string message) : base(message)
        {
        }
    }

    public class ObjectDisposedException : InvalidOperationException
    {
        public ObjectDisposedException(string objectName) : base("Cannot access a disposed object: " + objectName)
        {
        }

        public ObjectDisposedException(string objectName, string message) : base(message)
        {
        }
    }

    public class UnauthorizedAccessException : SystemException
    {
        public UnauthorizedAccessException() : base("Attempted to perform an unauthorized operation.")
        {
        }

        public UnauthorizedAccessException(string message) : base(message)
        {
        }
    }
}

namespace System.Security.Authentication
{
    public class AuthenticationException : System.SystemException
    {
        public AuthenticationException() : base("Authentication failed.")
        {
        }

        public AuthenticationException(string message) : base(message)
        {
        }
    }
}

namespace System.IO
{
    public class IOException : System.SystemException
    {
        public IOException() : base("I/O error occurred.")
        {
        }

        public IOException(string message) : base(message)
        {
        }
    }

    public class FileNotFoundException : IOException
    {
        public FileNotFoundException() : base("Unable to find the specified file.")
        {
        }

        public FileNotFoundException(string message) : base(message)
        {
        }
    }

    public class DirectoryNotFoundException : IOException
    {
        public DirectoryNotFoundException() : base("Attempted to access a path that is not on the disk.")
        {
        }

        public DirectoryNotFoundException(string message) : base(message)
        {
        }
    }
}

namespace System.Text
{
    public sealed class DecoderFallbackException : System.ArgumentException
    {
        public DecoderFallbackException() : base("Unable to translate bytes to Unicode.")
        {
        }

        public DecoderFallbackException(string message) : base(message)
        {
        }
    }

    public sealed class EncoderFallbackException : System.ArgumentException
    {
        public EncoderFallbackException() : base("Unable to translate Unicode character to bytes.")
        {
        }

        public EncoderFallbackException(string message) : base(message)
        {
        }
    }
}

namespace System.Text.Json
{
    public class JsonException : System.Exception
    {
        public JsonException() : base("The JSON value could not be read or written.")
        {
        }

        public JsonException(string message) : base(message)
        {
        }
    }
}

namespace System.Runtime.CompilerServices
{
    public sealed class SwitchExpressionException : System.InvalidOperationException
    {
        public SwitchExpressionException() : base("Non-exhaustive switch expression failed to match its input.")
        {
        }
    }
}

namespace Microsoft.CSharp.RuntimeBinder
{
    public class RuntimeBinderException : System.Exception
    {
        public RuntimeBinderException() : base("A dynamic operation could not be bound at run time.")
        {
        }

        public RuntimeBinderException(string message) : base(message)
        {
        }
    }
}
