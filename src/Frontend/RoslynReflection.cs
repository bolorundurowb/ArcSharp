using ArcSharp.Binding;
using ArcSharp.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using BoundKind = ArcSharp.Binding.TypeKind;

namespace ArcSharp.Frontend;

sealed partial class RoslynLowering
{
    private readonly TypeSymbol _reflectionType = ReflectionClass("System.Type", "Type", 32);
    private readonly TypeSymbol _memberInfo = ReflectionClass("System.Reflection.MemberInfo", "MemberInfo", 24);
    private readonly TypeSymbol _fieldInfo = ReflectionClass("System.Reflection.FieldInfo", "FieldInfo", 32);
    private readonly TypeSymbol _methodInfo = ReflectionClass("System.Reflection.MethodInfo", "MethodInfo", 32);
    private readonly Dictionary<string, TypeSymbol> _reflectionBases = new()
    {
        ["Array"] = ReflectionClass("System.Array", "Array", 24),
        ["ValueType"] = ReflectionClass("System.ValueType", "ValueType", 24),
        ["Enum"] = ReflectionClass("System.Enum", "Enum", 24),
        ["Delegate"] = ReflectionClass("System.Delegate", "Delegate", 24),
        ["MulticastDelegate"] = ReflectionClass("System.MulticastDelegate", "MulticastDelegate", 24)
    };
    private bool _usesReflection;
    private bool _usesObjectAllocation;

    private static TypeSymbol ReflectionClass(string name, string shortName, int size) => new()
    {
        Name = name, ReflectionName = shortName, Kind = BoundKind.Class, HeapSize = size,
        LayoutDone = true, IsAbstract = true
    };

    private TypeSymbol? ReflectionLibraryType(INamedTypeSymbol symbol)
    {
        var type = symbol.Name switch
        {
            "Type" => _reflectionType,
            "MemberInfo" => _memberInfo,
            "FieldInfo" => _fieldInfo,
            "MethodInfo" => _methodInfo,
            _ => null
        };
        return type != null
            && SymbolEqualityComparer.Default.Equals(symbol, _compilation.GetTypeByMetadataName(type.Name))
            && !SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, _compilation.Assembly)
            ? type : null;
    }

    private BoundExpr LowerTypeOf(ITypeOfOperation operation)
    {
        var operand = operation.TypeOperand;
        if (operand is INamedTypeSymbol { IsUnboundGenericType: true })
        {
            Report(operation.Syntax, "typeof on an open generic type is not supported", DiagnosticCatalog.UnsupportedConstructId);
            return ErrorExpr();
        }

        var type = SymbolEqualityComparer.Default.Equals(operand.ContainingAssembly, _compilation.Assembly)
            || !_reflectionBases.TryGetValue(operand.Name, out var frameworkType)
            || operand.ToDisplayString() != frameworkType.Name
            ? MapType(operand, operation.Syntax.GetLocation())
            : frameworkType;
        _usesReflection = true;
        return new BoundReflection { Operation = ReflectionOp.TypeOf, Type = _reflectionType, ReflectedType = type };
    }

    private BoundExpr? LowerReflectionCall(IInvocationOperation call)
    {
        var target = call.TargetMethod;
        if (target is { Name: "GetType", ContainingType.SpecialType: SpecialType.System_Object })
        {
            var receiver = call.Instance == null ? SourceReceiver() : LowerExpr(call.Instance);
            if (receiver.Type.Kind == BoundKind.Struct && receiver.Type.NullableElementType == null
                && receiver.Type != _decimal)
            {
                receiver = BoxValue(receiver, call.Syntax);
            }

            if (!receiver.Type.IsReferenceType)
            {
                return UnsupportedExpr(call);
            }

            _usesReflection = true;
            return new BoundReflection { Operation = ReflectionOp.GetType, Type = _reflectionType, Receiver = receiver };
        }

        if (ReflectionLibraryType(target.ContainingType) != _reflectionType)
        {
            return null;
        }

        var operation = target.Name switch
        {
            "GetFields" => ReflectionOp.Fields,
            "GetMethods" => ReflectionOp.Methods,
            _ => (ReflectionOp?)null
        };
        return operation is { } op ? ReflectMember(op, target.ReturnType, call.Instance, call) : UnsupportedExpr(call);
    }

    private BoundExpr? LowerReflectionProperty(IPropertyReferenceOperation access)
    {
        var property = access.Property;
        var owner = ReflectionLibraryType(property.ContainingType);
        if (owner == null)
        {
            return null;
        }

        var operation = property.Name switch
        {
            "Name" => owner == _reflectionType ? ReflectionOp.TypeName : ReflectionOp.MemberName,
            "BaseType" => ReflectionOp.BaseType,
            "DeclaringType" => ReflectionOp.DeclaringType,
            "FieldType" or "ReturnType" => ReflectionOp.MemberType,
            "IsStatic" => ReflectionOp.IsStatic,
            _ => (ReflectionOp?)null
        };
        return operation is { } op ? ReflectMember(op, property.Type, access.Instance, access) : UnsupportedExpr(access);
    }

    private BoundExpr ReflectMember(ReflectionOp operation, ITypeSymbol result, IOperation? receiver, IOperation use)
    {
        _usesReflection = true;
        return new BoundReflection
        {
            Operation = operation,
            Type = MapType(result, use.Syntax.GetLocation()),
            Receiver = receiver == null ? SourceReceiver() : LowerExpr(receiver)
        };
    }
}
