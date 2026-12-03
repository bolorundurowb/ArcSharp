using System.Reflection;

namespace ReflectionSample;

class Base
{
    public int Inherited;
    public static int BaseStatic;

    public virtual int Read() => Inherited;
    public int OnlyBase() => 1;
}

class Derived : Base
{
    public static string Label = "label";
    private int _hidden;

    public override int Read() => _hidden;
    public static int Count(int value) => value;
    public static int Count(long value) => 2;
    public static T Echo<T>(T value) => value;
}

struct Value
{
    public int Data;
}

class Generic<T>
{
    public T Data;
}

class Program
{
    static int Main()
    {
        Base instance = new Derived();
        Type type = instance.GetType();
        if (type != typeof(Derived) || type.Name != "Derived" || type.BaseType != typeof(Base)
            || typeof(Base).BaseType != typeof(object) || typeof(object).BaseType != null)
        {
            return 1;
        }

        FieldInfo[] fields = type.GetFields();
        if (fields.Length != 2)
        {
            return 2;
        }

        bool label = false;
        bool inherited = false;
        foreach (FieldInfo field in fields)
        {
            MemberInfo member = field;
            if (member.Name == "Label")
            {
                label = field.IsStatic && field.FieldType == typeof(string) && member.DeclaringType == type;
            }
            if (member.Name == "Inherited")
            {
                inherited = !field.IsStatic && field.FieldType == typeof(int) && member.DeclaringType == typeof(Base);
            }
        }

        int reads = 0;
        int counts = 0;
        bool onlyBase = false;
        bool echo = false;
        int echoed = Derived.Echo(10);
        foreach (MethodInfo method in type.GetMethods())
        {
            if (method.Name == "Read" && !method.IsStatic && method.ReturnType == typeof(int)
                && method.DeclaringType == type)
            {
                reads++;
            }
            if (method.Name == "Count" && method.IsStatic && method.ReturnType == typeof(int))
            {
                counts++;
            }
            if (method.Name == "OnlyBase" && method.DeclaringType == typeof(Base))
            {
                onlyBase = true;
            }
            if (method.Name == "Echo" && method.IsStatic)
            {
                echo = true;
            }
        }

        if (!label || !inherited || reads != 1 || counts != 2 || !onlyBase || !echo || echoed != 10)
        {
            return 3;
        }

        Base[] array = new Derived[0];
        object boxed = new Value();
        object text = "text";
        object weak = new WeakReference<Derived>(new Derived());
        if (array.GetType() != typeof(Derived[]) || array.GetType().BaseType != typeof(Array)
            || boxed.GetType() != typeof(Value) || typeof(Value).BaseType != typeof(ValueType)
            || text.GetType() != typeof(string) || weak.GetType() != typeof(WeakReference<Derived>)
            || new object().GetType() != typeof(object) || typeof(int?).Name != "Nullable`1"
            || typeof(Generic<int>) == typeof(Generic<long>) || typeof(Generic<int>).Name != "Generic`1"
            || typeof(Generic<int>).GetFields()[0].FieldType != typeof(int))
        {
            return 4;
        }

        try
        {
            Base missing = null;
            missing.GetType();
            return 5;
        }
        catch (NullReferenceException)
        {
            Console.WriteLine("reflection PASS");
            return 0;
        }
    }
}
