using LLVMSharp.Interop;
using ArcSharp.Binding;

namespace ArcSharp.CodeGen;

public sealed partial class Emitter
{
    private readonly Dictionary<TypeSymbol, string> _reflectionDescriptors = [];
    private readonly List<TypeSymbol> _reflectionOrder = [];
    private readonly Dictionary<TypeSymbol, TypeSymbol> _reflectionArrays = [];
    private readonly HashSet<TypeSymbol> _reflectionWeakTypes = [];

    private void EmitReflectionDeclarations()
    {
        Declare("arc_reflect_type", "ptr", "ptr", "ptr");
        Declare("arc_reflect_get_type", "ptr", "ptr", "ptr", "ptr");
        Declare("arc_reflect_type_name", "ptr", "ptr");
        Declare("arc_reflect_base", "ptr", "ptr", "ptr");
        Declare("arc_reflect_members", "ptr", "ptr", "ptr", "ptr", "i32");
        Declare("arc_reflect_member_name", "ptr", "ptr");
        Declare("arc_reflect_member_type", "ptr", "ptr", "ptr", "i32");
        Declare("arc_reflect_member_static", "i32", "ptr");
        Declare("arc_reflect_clear", "void");
        Declare("arc_weakref_deinit", "void", "ptr");
    }

    private string ReflectionWeakTypeInfo(TypeSymbol type)
    {
        if (_program.Reflection == null)
        {
            return "null";
        }

        var descriptor = ReflectionDescriptor(type);
        var typeInfo = descriptor + ".weak";
        if (_reflectionWeakTypes.Add(type))
        {
            DefineRecord(typeInfo, "%TypeInfo", true, true, SiteOperand(type.Name), "32",
                "@arc_weakref_deinit", "null", "0", "null", "0", "null", "null", "0", "null", descriptor);
        }

        return typeInfo;
    }

    private string ReflectionDescriptor(TypeSymbol? type)
    {
        if (_program.Reflection == null || type == null)
        {
            return "null";
        }

        type = type.BoxedType ?? type;
        if (type.Kind == TypeKind.Array)
        {
            return ReflectionArrayDescriptor(type.ElementType!);
        }

        return RegisterReflectionDescriptor(type);
    }

    private string ReflectionArrayDescriptor(TypeSymbol element)
    {
        if (!_reflectionArrays.TryGetValue(element, out var array))
        {
            array = new TypeSymbol { Name = element.Name + "[]", Kind = TypeKind.Array, ElementType = element };
            _reflectionArrays.Add(element, array);
        }

        return RegisterReflectionDescriptor(array);
    }

    private string RegisterReflectionDescriptor(TypeSymbol type)
    {
        if (!_reflectionDescriptors.TryGetValue(type, out var descriptor))
        {
            descriptor = $"@arc.reflection.{_reflectionOrder.Count}";
            _reflectionDescriptors.Add(type, descriptor);
            Global(descriptor, Type("%ArcReflection"));
            _reflectionOrder.Add(type);
        }

        return descriptor;
    }

    private static string ReflectedName(TypeSymbol type) => type.Kind == TypeKind.Array
        ? ReflectedName(type.ElementType!) + "[]"
        : type.ReflectionName ?? type.Name;

    private static TypeSymbol? ReflectedBase(TypeSymbol type, ReflectionTypes reflection)
    {
        if (type.BaseType != null)
        {
            return type.BaseType;
        }

        return type.Kind switch
        {
            TypeKind.Interface => null,
            TypeKind.Array => reflection.FrameworkBases["Array"],
            TypeKind.Enum => reflection.FrameworkBases["Enum"],
            TypeKind.Struct or TypeKind.Primitive or TypeKind.Void => reflection.FrameworkBases["ValueType"],
            _ when type.IsDelegate => reflection.FrameworkBases["MulticastDelegate"],
            _ => type == reflection.Object ? null : reflection.Object
        };
    }

    private void EmitReflectionMetadata()
    {
        if (_program.Reflection is not { } reflection)
        {
            return;
        }

        // Member signatures and base links can register descriptors that were
        // never used as operands of typeof or as heap allocation types.
        for (var index = 0; index < _reflectionOrder.Count; index++)
        {
            var type = _reflectionOrder[index];
            var descriptor = _reflectionDescriptors[type];
            var fields = new List<LLVMValueRef>();
            var methods = new List<LLVMValueRef>();
            var slots = new HashSet<int>();

            for (var owner = type; owner != null; owner = owner.BaseType)
            {
                foreach (var field in owner.InstanceFields.Concat(owner.StaticFields))
                {
                    if (field.Owner == owner && field.IsPublic && (!field.IsStatic || owner == type))
                    {
                        fields.Add(ReflectionMember(field.Name, owner, field.Type, field.IsStatic));
                    }
                }

                foreach (var method in owner.Methods)
                {
                    if (method.IsPublic && !method.IsConstructor && !method.IsFinaliser
                        && (!method.IsStatic || owner == type)
                        && (method.VtableSlot < 0 || slots.Add(method.VtableSlot)))
                    {
                        methods.Add(ReflectionMember(method.ReflectionName ?? method.Name, owner, method.ReturnType, method.IsStatic));
                    }
                }
            }

            var baseDescriptor = ReflectionDescriptor(ReflectedBase(type, reflection));
            var fieldTable = EmitReflectionMembers(descriptor + ".fields", fields);
            var methodTable = EmitReflectionMembers(descriptor + ".methods", methods);
            DefineRecord(descriptor, "%ArcReflection", true, false, SiteOperand(ReflectedName(type)),
                baseDescriptor, fieldTable, $"{fields.Count}", methodTable, $"{methods.Count}", "null", "null");
        }
    }

    private LLVMValueRef ReflectionMember(string name, TypeSymbol owner, TypeSymbol type, bool isStatic) =>
        RecordConstant("%ArcMember", SiteOperand(name), ReflectionDescriptor(owner), ReflectionDescriptor(type), isStatic ? "1" : "0");

    private string EmitReflectionMembers(string name, List<LLVMValueRef> members) =>
        EmitConstantTable(name, "%ArcMember", members);

    private string EmitReflection(BoundReflection reflection)
    {
        var types = _program.Reflection ?? throw new InvalidOperationException("missing reflection types");
        var typeInfo = $"@{types.Type.Name}__ti";
        if (reflection.Operation == ReflectionOp.TypeOf)
        {
            return Call("arc_reflect_type", [new("ptr", ReflectionDescriptor(reflection.ReflectedType)), new("ptr", typeInfo)]);
        }

        var receiver = reflection.Receiver ?? throw new InvalidOperationException("missing reflection receiver");
        var value = EmitR(receiver);
        TrackReferenceTemp(receiver, value);
        EmitNullCheck(receiver, value);
        var argument = new Argument("ptr", value);
        switch (reflection.Operation)
        {
            case ReflectionOp.GetType:
                return Call("arc_reflect_get_type", [argument, new("ptr", ReflectionDescriptor(types.String)), new("ptr", typeInfo)]);
            case ReflectionOp.TypeName:
                return Call("arc_reflect_type_name", [argument]);
            case ReflectionOp.BaseType:
                return Call("arc_reflect_base", [argument, new("ptr", typeInfo)]);
            case ReflectionOp.Fields:
            case ReflectionOp.Methods:
                var isMethod = reflection.Operation == ReflectionOp.Methods;
                var member = isMethod ? types.Method : types.Field;
                return Call("arc_reflect_members", [argument, new("ptr", $"@{member.Name}__ti"), new("ptr", ArrayElementIdentity(member)), new("i32", $"{(isMethod ? 1 : 0)}")]);
            case ReflectionOp.MemberName:
                return Call("arc_reflect_member_name", [argument]);
            case ReflectionOp.DeclaringType:
            case ReflectionOp.MemberType:
                var declaring = reflection.Operation == ReflectionOp.DeclaringType ? 1 : 0;
                return Call("arc_reflect_member_type", [argument, new("ptr", typeInfo), new("i32", $"{declaring}")]);
            case ReflectionOp.IsStatic:
                var flag = Call("arc_reflect_member_static", [argument]);
                return Compare(LLVMIntPredicate.LLVMIntNE, "i32", flag, "0");
            default:
                throw new InvalidOperationException("unknown reflection operation");
        }
    }
}
