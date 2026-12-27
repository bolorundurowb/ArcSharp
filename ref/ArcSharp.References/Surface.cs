// The only library the Roslyn frontend binds against. Method bodies exist so
// the C# compiler can emit the assembly; ArcSharp never executes them.
//
// Predefined type names (Object, String, Void, the numeric structs, Array,
// ValueType) must stay in namespace System. Roslyn looks them up by those
// names. String.Concat and Object.ToString also let Roslyn bind concatenation
// before ArcSharp lowers it.
//
// Every type a program names through `using System` is in namespace System,
// including Console. System.Console.WriteLine and a using System directive
// both bind. There is no global Console.

namespace System.IO
{
    public abstract class TextReader
    {
        public virtual string ReadLine() => null;
    }

    public abstract class TextWriter
    {
        public virtual void Write(string value) { }
        public virtual void WriteLine(string value) { }
        public virtual void WriteLine() { }
    }
}

namespace System
{
    public class Object
    {
        public Object()
        {
        }

        public Type GetType() => null;

        // Roslyn lowers string concatenation of a non-string through this
        // method. A direct call is not a supported library feature.
        public virtual string ToString()
        {
            return null;
        }

        // Roslyn binds the equality members that a record synthesises as
        // overrides of these two. A direct call is not a supported library
        // feature.
        public virtual bool Equals(object other)
        {
            return false;
        }

        public virtual int GetHashCode()
        {
            return 0;
        }

        // The C# compiler binds a '~T()' declaration as an override of this
        // method. It is not callable from user code, and ArcSharp never
        // dispatches through it: the generated teardown runs the finalisers.
#pragma warning disable CS0465
        protected virtual void Finalize()
        {
        }
#pragma warning restore CS0465
    }

    public abstract class ValueType
    {
    }

    public struct Nullable<T> where T : struct
    {
        public Nullable(T value)
        {
        }

        public bool HasValue => false;

        public T Value => default;

        public T GetValueOrDefault() => default;

        public T GetValueOrDefault(T defaultValue) => defaultValue;
    }

    // The C# compiler cannot emit this assembly without Attribute and
    // AttributeUsageAttribute. AttributeTargets is an enum, so System.Enum
    // has to exist as well. Enum declarations are not a supported language
    // feature; the Roslyn lowering has to reject them.
    public abstract class Enum : ValueType
    {
    }

    // Roslyn needs these predefined types to bind source delegates.
    public struct IntPtr
    {
    }

    // Every delegate type derives from MulticastDelegate. The compiler lowers a
    // delegate declaration itself. Roslyn names Combine and Remove when it emits
    // '+=' and '-=', so they exist here, but a program that calls them directly
    // is rejected, because the compiler lowers the operators on its own.
    public abstract class Delegate
    {
        public static Delegate Combine(Delegate a, Delegate b)
        {
            return a;
        }

        public static Delegate Remove(Delegate source, Delegate value)
        {
            return source;
        }
    }

    public abstract class MulticastDelegate : Delegate
    {
    }

    public abstract class Attribute
    {
    }

    public enum AttributeTargets
    {
        Assembly = 0x0001,
        Module = 0x0002,
        Class = 0x0004,
        Struct = 0x0008,
        Enum = 0x0010,
        Constructor = 0x0020,
        Method = 0x0040,
        Property = 0x0080,
        Field = 0x0100,
        Event = 0x0200,
        Interface = 0x0400,
        Parameter = 0x0800,
        Delegate = 0x1000,
        ReturnValue = 0x2000,
        GenericParameter = 0x4000,
        All = Assembly | Module | Class | Struct | Enum | Constructor
            | Method | Property | Field | Event | Interface | Parameter
            | Delegate | ReturnValue | GenericParameter
    }

    // Roslyn attaches this attribute to the compiler-generated parameter array metadata.
    public sealed class ParamArrayAttribute : Attribute
    {
    }

    public sealed class AttributeUsageAttribute : Attribute
    {
        public AttributeUsageAttribute(AttributeTargets validOn)
        {
            Inherited = true;
        }

        public bool AllowMultiple { get; set; }

        public bool Inherited { get; set; }
    }

    public struct Void
    {
    }

    public struct Boolean
    {
        public override string ToString() => null;
        public static bool TryParse(string s, out bool result) { result = false; return false; }
        public static bool Parse(string s) => false;
    }

    public struct Char
    {
        public override string ToString() => null;
        public static bool IsLetter(char c) => default;
        public static bool IsDigit(char c) => default;
        public static bool IsNumber(char c) => default;
        public static bool IsWhiteSpace(char c) => default;
        public static bool IsUpper(char c) => default;
        public static bool IsLower(char c) => default;
        public static bool IsPunctuation(char c) => default;
        public static bool IsControl(char c) => default;
        public static bool IsLetterOrDigit(char c) => default;
        public static bool IsSeparator(char c) => default;
        public static bool IsSymbol(char c) => default;
        public static char ToUpperInvariant(char c) => default;
        public static char ToLowerInvariant(char c) => default;
    }

    public struct SByte
    {
        public const sbyte MinValue = -128;
        public const sbyte MaxValue = 127;
        public override string ToString() => null;
        public string ToString(string format) => null;
        public static bool TryParse(string s, out sbyte result) { result = 0; return false; }
        public static sbyte Parse(string s) => 0;
    }

    public struct Byte
    {
        public const byte MinValue = 0;
        public const byte MaxValue = 255;
        public override string ToString() => null;
        public string ToString(string format) => null;
        public static bool TryParse(string s, out byte result) { result = 0; return false; }
        public static byte Parse(string s) => 0;
    }

    public struct Int16
    {
        public const short MinValue = -32768;
        public const short MaxValue = 32767;
        public override string ToString() => null;
        public string ToString(string format) => null;
        public static bool TryParse(string s, out short result) { result = 0; return false; }
        public static short Parse(string s) => 0;
    }

    public struct UInt16
    {
        public const ushort MinValue = 0;
        public const ushort MaxValue = 65535;
        public override string ToString() => null;
        public string ToString(string format) => null;
        public static bool TryParse(string s, out ushort result) { result = 0; return false; }
        public static ushort Parse(string s) => 0;
    }

    public struct Int32
    {
        public const int MinValue = -2147483648;
        public const int MaxValue = 2147483647;
        public override string ToString() => null;
        public string ToString(string format) => null;
        public static bool TryParse(string s, out int result) { result = 0; return false; }
        public static int Parse(string s) => 0;
    }

    public struct UInt32
    {
        public const uint MinValue = 0;
        public const uint MaxValue = 4294967295;
        public override string ToString() => null;
        public string ToString(string format) => null;
        public static bool TryParse(string s, out uint result) { result = 0; return false; }
        public static uint Parse(string s) => 0;
    }

    public struct Int64
    {
        public const long MinValue = -9223372036854775808;
        public const long MaxValue = 9223372036854775807;
        public override string ToString() => null;
        public string ToString(string format) => null;
        public static bool TryParse(string s, out long result) { result = 0; return false; }
        public static long Parse(string s) => 0;
    }

    public struct UInt64
    {
        public const ulong MinValue = 0;
        public const ulong MaxValue = 18446744073709551615;
        public override string ToString() => null;
        public string ToString(string format) => null;
        public static bool TryParse(string s, out ulong result) { result = 0; return false; }
        public static ulong Parse(string s) => 0;
    }

    // Roslyn requires this predefined type when it emits a list pattern.
    public struct UIntPtr
    {
    }

    public struct Single
    {
        public override string ToString() => null;
        public string ToString(string format) => null;
        public static bool IsNaN(float f) => f != 0.0f && !(f < 0.0f) && !(f > 0.0f);
        public static bool TryParse(string s, out float result) { result = 0; return false; }
        public static float Parse(string s) => 0;
    }

    public struct Double
    {
        public override string ToString() => null;
        public string ToString(string format) => null;
        public static bool IsNaN(double d) => d != 0.0 && !(d < 0.0) && !(d > 0.0);
        public static bool TryParse(string s, out double result) { result = 0; return false; }
        public static double Parse(string s) => 0;
    }

    public enum StringComparison
    {
        Ordinal = 4,
        OrdinalIgnoreCase = 5
    }

    public enum StringSplitOptions
    {
        None = 0,
        RemoveEmptyEntries = 1,
        TrimEntries = 2
    }

    public sealed class String
    {
        private String()
        {
        }

        public int Length
        {
            get { return 0; }
        }

        public char this[int index] => default;
        public override string ToString() => this;
        public bool Equals(string value) => default;
        public bool Equals(string value, StringComparison comparisonType) => default;
        public static bool Equals(string a, string b) => default;
        public static bool Equals(string a, string b, StringComparison comparisonType) => default;
        public static int CompareOrdinal(string strA, string strB) => default;
        public static int Compare(string strA, string strB, StringComparison comparisonType) => default;
        public string Substring(int startIndex) => null;
        public string Substring(int startIndex, int length) => null;
        public bool Contains(string value) => default;
        public bool Contains(string value, StringComparison comparisonType) => default;
        public bool Contains(char value) => default;
        public int IndexOf(string value) => default;
        public int IndexOf(string value, StringComparison comparisonType) => default;
        public int IndexOf(string value, int startIndex, StringComparison comparisonType) => default;
        public int IndexOf(char value) => default;
        public bool StartsWith(string value) => default;
        public bool StartsWith(string value, StringComparison comparisonType) => default;
        public bool EndsWith(string value) => default;
        public bool EndsWith(string value, StringComparison comparisonType) => default;
        public static bool IsNullOrEmpty(string value) => default;
        public static bool IsNullOrWhiteSpace(string value) => default;
        public string Trim() => null;
        public string Trim(params char[] trimChars) => null;
        public string TrimStart() => null;
        public string TrimStart(params char[] trimChars) => null;
        public string TrimEnd() => null;
        public string TrimEnd(params char[] trimChars) => null;
        public string ToUpperInvariant() => null;
        public string ToLowerInvariant() => null;
        public string PadLeft(int totalWidth) => null;
        public string PadLeft(int totalWidth, char paddingChar) => null;
        public string PadRight(int totalWidth) => null;
        public string PadRight(int totalWidth, char paddingChar) => null;
        public string Insert(int startIndex, string value) => null;
        public string Remove(int startIndex) => null;
        public string Remove(int startIndex, int count) => null;
        public int LastIndexOf(char value) => default;
        public int LastIndexOf(string value) => default;
        public char[] ToCharArray() => null;
        public char[] ToCharArray(int startIndex, int length) => null;
        public string[] Split(char separator) => null;
        public string[] Split(char separator, StringSplitOptions options) => null;
        public string[] Split(params char[] separator) => null;
        public string[] Split(char[] separator, StringSplitOptions options) => null;
        public string[] Split(string separator) => null;
        public string[] Split(string separator, StringSplitOptions options) => null;
        public string[] Split(string[] separator, StringSplitOptions options) => null;
        public static string Join(string separator, params string[] value) => null;
        public static string Join(string separator, string[] value, int startIndex, int count) => null;
        public string Replace(char oldChar, char newChar) => null;
        public string Replace(string oldValue, string newValue) => null;
        public static string Format(string format, params object[] args) => null;

        public static string Concat(string str0, string str1)
        {
            return null;
        }

        public static string Concat(string str0, string str1, string str2)
        {
            return null;
        }

        public static string Concat(string str0, string str1, string str2, string str3)
        {
            return null;
        }

        public static string Concat(object arg0, object arg1)
        {
            return null;
        }

        public static string Concat(object arg0, object arg1, object arg2)
        {
            return null;
        }

        public static string Concat(object arg0, object arg1, object arg2, object arg3)
        {
            return null;
        }

        public static string Concat(string str0, object arg1)
        {
            return null;
        }

        public static string Concat(object arg0, string str1)
        {
            return null;
        }

        public static string Concat(string[] values)
        {
            return null;
        }

        public static string Concat(object[] args)
        {
            return null;
        }
    }

    public static class Environment
    {
        public static string NewLine => null;
        public static int CurrentManagedThreadId => 0;
        public static string GetEnvironmentVariable(string variable) => null;
        public static string CurrentDirectory
        {
            get { return null; }
            set { }
        }
    }

    public abstract class Array
    {
        public int Length
        {
            get { return 0; }
        }

        public static T[] Empty<T>() => null;

        public static void Copy<T>(T[] sourceArray, T[] destinationArray, int length)
        {
        }

        public static void Copy<T>(T[] sourceArray, int sourceIndex, T[] destinationArray, int destinationIndex, int length)
        {
        }

        public static void Clear<T>(T[] array, int index, int length)
        {
        }

        public static void Reverse<T>(T[] array)
        {
        }

        public static void Reverse<T>(T[] array, int index, int length)
        {
        }

        public static int IndexOf<T>(T[] array, T value) => 0;

        public static int IndexOf<T>(T[] array, T value, int startIndex) => 0;

        public static void Sort<T>(T[] array)
        {
        }

        // System.Array is a metadata type, while IComparer<T> is compiled from
        // corelib source. An object parameter lets Array.Sort bind a comparer.
        public static void Sort<T>(T[] array, object comparer)
        {
        }

        public static void Resize<T>(ref T[] array, int newSize)
        {
        }
    }

    public sealed class WeakReference<T> where T : class
    {
        public WeakReference(T target)
        {
        }

        public bool TryGetTarget(out T target)
        {
            target = null;
            return false;
        }

        public void SetTarget(T target)
        {
        }
    }

    public interface IDisposable
    {
        void Dispose();
    }

    // The finalisation surface. ArcSharp finalises at the last strong release,
    // so Collect and WaitForPendingFinalizers have nothing to do and
    // ReRegisterForFinalize is rejected by the lowering. There is no
    // GC.KeepAlive, and no way to read a generation or a memory total.
    public static class GC
    {
        public static void SuppressFinalize(object obj)
        {
        }

        public static void ReRegisterForFinalize(object obj)
        {
        }

        public static void Collect()
        {
        }

        public static void WaitForPendingFinalizers()
        {
        }
    }

    public static class Console
    {
        public static IO.TextReader In => null;
        public static IO.TextWriter Out => null;
        public static IO.TextWriter Error => null;
        public static string ReadLine() => null;

        public static void Write(object value)
        {
        }

        public static void WriteLine(object value)
        {
        }

        public static void Write()
        {
        }

        public static void Write(string value)
        {
        }

        public static void Write(bool value)
        {
        }

        public static void Write(char value)
        {
        }

        public static void Write(byte value)
        {
        }

        public static void Write(sbyte value)
        {
        }

        public static void Write(short value)
        {
        }

        public static void Write(ushort value)
        {
        }

        public static void Write(int value)
        {
        }

        public static void Write(uint value)
        {
        }

        public static void Write(long value)
        {
        }

        public static void Write(ulong value)
        {
        }

        public static void Write(float value)
        {
        }

        public static void Write(double value)
        {
        }

        public static void WriteLine()
        {
        }

        public static void WriteLine(string value)
        {
        }

        public static void WriteLine(bool value)
        {
        }

        public static void WriteLine(char value)
        {
        }

        public static void WriteLine(byte value)
        {
        }

        public static void WriteLine(sbyte value)
        {
        }

        public static void WriteLine(short value)
        {
        }

        public static void WriteLine(ushort value)
        {
        }

        public static void WriteLine(int value)
        {
        }

        public static void WriteLine(uint value)
        {
        }

        public static void WriteLine(long value)
        {
        }

        public static void WriteLine(ulong value)
        {
        }

        public static void WriteLine(float value)
        {
        }

        public static void WriteLine(double value)
        {
        }
    }
}
