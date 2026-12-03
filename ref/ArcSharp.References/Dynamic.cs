namespace System.Runtime.CompilerServices;

// Roslyn marks a member that uses dynamic with this attribute, and refuses to
// bind such a member when it is missing. The second constructor is for a
// dynamic that is nested inside another type, such as List<dynamic>.
public sealed class DynamicAttribute : Attribute
{
    public DynamicAttribute()
    {
    }

    public DynamicAttribute(bool[] transformFlags)
    {
    }
}
