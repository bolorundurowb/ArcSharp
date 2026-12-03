namespace System.Reflection;

public abstract class MemberInfo
{
    internal MemberInfo() { }

    public string Name => null;
    public Type DeclaringType => null;
}

public abstract class FieldInfo : MemberInfo
{
    internal FieldInfo() { }

    public Type FieldType => null;
    public bool IsStatic => false;
}

public abstract class MethodInfo : MemberInfo
{
    internal MethodInfo() { }

    public Type ReturnType => null;
    public bool IsStatic => false;
}

// Roslyn emits this attribute for types that declare an indexer.
public sealed class DefaultMemberAttribute : Attribute
{
    public DefaultMemberAttribute(string memberName)
    {
    }
}
