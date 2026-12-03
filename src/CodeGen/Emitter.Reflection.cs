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
        _mod.AppendLine("declare i8* @arc_reflect_type(%ArcReflection*, %TypeInfo*)");
        _mod.AppendLine("declare i8* @arc_reflect_get_type(i8*, %ArcReflection*, %TypeInfo*)");
        _mod.AppendLine("declare i8* @arc_reflect_type_name(i8*)");
        _mod.AppendLine("declare i8* @arc_reflect_base(i8*, %TypeInfo*)");
        _mod.AppendLine("declare i8* @arc_reflect_members(i8*, %TypeInfo*, i8*, i32)");
        _mod.AppendLine("declare i8* @arc_reflect_member_name(i8*)");
        _mod.AppendLine("declare i8* @arc_reflect_member_type(i8*, %TypeInfo*, i32)");
        _mod.AppendLine("declare i32 @arc_reflect_member_static(i8*)");
        _mod.AppendLine("declare void @arc_reflect_clear()");
        _mod.AppendLine("declare void @arc_weakref_deinit(i8*)");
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
            _mod.AppendLine($"{typeInfo} = private constant %TypeInfo {{ i8* {SiteOperand(type.Name)}, i64 32, " +
                "void (i8*)* @arc_weakref_deinit, i8** null, i64 0, i8** null, i64 0, i8* null, " +
                $"%ArcSlot* null, i64 0, void (i8*)* null, %ArcReflection* {descriptor} }}");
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
            var fields = new List<string>();
            var methods = new List<string>();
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
            _mod.AppendLine($"{descriptor} = private global %ArcReflection {{ i8* {SiteOperand(ReflectedName(type))}, " +
                $"%ArcReflection* {baseDescriptor}, {fieldTable}, {methodTable}, i8* null, %ArcReflection* null }}");
        }
    }

    private string ReflectionMember(string name, TypeSymbol owner, TypeSymbol type, bool isStatic) =>
        $"%ArcMember {{ i8* {SiteOperand(name)}, %ArcReflection* {ReflectionDescriptor(owner)}, " +
        $"%ArcReflection* {ReflectionDescriptor(type)}, i32 {(isStatic ? 1 : 0)} }}";

    private string EmitReflectionMembers(string name, List<string> members)
    {
        if (members.Count == 0)
        {
            return "%ArcMember* null, i64 0";
        }

        var arrayType = $"[{members.Count} x %ArcMember]";
        _mod.AppendLine($"{name} = private constant {arrayType} [ {string.Join(", ", members)} ]");
        return $"%ArcMember* getelementptr ({arrayType}, {arrayType}* {name}, i64 0, i64 0), i64 {members.Count}";
    }

    private string EmitReflection(BoundReflection reflection)
    {
        var types = _program.Reflection ?? throw new InvalidOperationException("missing reflection types");
        var typeInfo = $"%TypeInfo* @{types.Type.Name}__ti";
        if (reflection.Operation == ReflectionOp.TypeOf)
        {
            return Inst($"call i8* @arc_reflect_type(%ArcReflection* {ReflectionDescriptor(reflection.ReflectedType)}, {typeInfo})");
        }

        var receiver = reflection.Receiver ?? throw new InvalidOperationException("missing reflection receiver");
        var value = EmitR(receiver);
        TrackReferenceTemp(receiver, value);
        EmitNullCheck(receiver, value);
        var argument = $"i8* {value}";
        switch (reflection.Operation)
        {
            case ReflectionOp.GetType:
                return Inst($"call i8* @arc_reflect_get_type({argument}, %ArcReflection* {ReflectionDescriptor(types.String)}, {typeInfo})");
            case ReflectionOp.TypeName:
                return Inst($"call i8* @arc_reflect_type_name({argument})");
            case ReflectionOp.BaseType:
                return Inst($"call i8* @arc_reflect_base({argument}, {typeInfo})");
            case ReflectionOp.Fields:
            case ReflectionOp.Methods:
                var isMethod = reflection.Operation == ReflectionOp.Methods;
                var member = isMethod ? types.Method : types.Field;
                return Inst($"call i8* @arc_reflect_members({argument}, %TypeInfo* @{member.Name}__ti, " +
                    $"i8* {ArrayElementIdentity(member)}, i32 {(isMethod ? 1 : 0)})");
            case ReflectionOp.MemberName:
                return Inst($"call i8* @arc_reflect_member_name({argument})");
            case ReflectionOp.DeclaringType:
            case ReflectionOp.MemberType:
                var declaring = reflection.Operation == ReflectionOp.DeclaringType ? 1 : 0;
                return Inst($"call i8* @arc_reflect_member_type({argument}, {typeInfo}, i32 {declaring})");
            case ReflectionOp.IsStatic:
                var flag = Inst($"call i32 @arc_reflect_member_static({argument})");
                return Inst($"icmp ne i32 {flag}, 0");
            default:
                throw new InvalidOperationException("unknown reflection operation");
        }
    }
}
