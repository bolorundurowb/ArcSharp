namespace System.Runtime.InteropServices;

// Roslyn uses this metadata type as the required modifier on an unmanaged constraint.
public enum UnmanagedType
{
}

public sealed class InAttribute : Attribute
{
}

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class UnmanagedCallersOnlyAttribute : Attribute
{
    public Type[] CallConvs;
    public string EntryPoint;
}
