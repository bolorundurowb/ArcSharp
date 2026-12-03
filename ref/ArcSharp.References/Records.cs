// Roslyn needs IEquatable<T> and Type to bind records. ArcSharp generates
// record equality itself and exposes Type through the reflection intrinsics.
namespace System
{
    public interface IEquatable<T>
    {
        bool Equals(T other);
    }

    public abstract class Type
    {
        internal Type() { }

        public string Name => null;
        public Type BaseType => null;
        public Reflection.FieldInfo[] GetFields() => null;
        public Reflection.MethodInfo[] GetMethods() => null;

        // Required when Roslyn emits typeof against this reference assembly.
        public static Type GetTypeFromHandle(RuntimeTypeHandle handle) => null;
    }

    public struct RuntimeTypeHandle
    {
    }
}

namespace System.Runtime.CompilerServices
{
    // An `init` accessor carries this type as a required modifier.
    public static class IsExternalInit
    {
    }
}
