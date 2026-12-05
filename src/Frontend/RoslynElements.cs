using ArcSharp.Binding;
using ArcSharp.Diagnostics;
using ArcSharp.Syntax;
using BoundKind = ArcSharp.Binding.TypeKind;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace ArcSharp.Frontend;

// The collections in corelib/Collections compare and hash their elements through
// ElementEquality. Each call is lowered for the closed element type, so the
// comparison is the one that type needs. A class with no override compares by
// reference, and a struct must declare its own Equals and GetHashCode.
//
// LINQ ordering uses ElementComparison in the same way. A built-in type has its
// natural order, and a class or struct must declare CompareTo(T).
sealed partial class RoslynLowering
{
    private readonly HashSet<string> _reportedElements = [];

    private static bool IsElementEquality(IMethodSymbol target) =>
        target.ContainingType.Name is "ElementEquality" or "ElementComparison"
        && target.ContainingNamespace.ToDisplayString() == "System.Collections.Generic";

    private BoundExpr LowerElementCall(IInvocationOperation call)
    {
        var element = MapType(call.TargetMethod.TypeArguments[0], call.Syntax.GetLocation());
        if (element == _error)
        {
            return ErrorExpr();
        }

        var first = LowerExpr(call.Arguments[0].Value);
        if (call.TargetMethod.Name == "Compare")
        {
            return ElementCompare(first, LowerExpr(call.Arguments[1].Value), element, call.Syntax);
        }

        if (call.TargetMethod.Name == "AreEqual")
        {
            return ElementEquals(first, LowerExpr(call.Arguments[1].Value), element, call.Syntax);
        }

        return ElementHash(first, element, call.Syntax);
    }

    // Negative, zero or positive, like IComparable<T>.CompareTo. A null string or
    // class sorts first, and a floating-point NaN sorts before every number.
    private BoundExpr ElementCompare(BoundExpr left, BoundExpr right, TypeSymbol type, SyntaxNode syntax)
    {
        if (type == _string)
        {
            return StringOperation(StringOp.Compare, _int, null, [left, right]);
        }

        if (type == _decimal)
        {
            return new BoundDecimalOp { Op = DecimalOp.Compare, Arguments = [left, right], Type = _int };
        }

        if (type == _bool)
        {
            var flag = new BoundPatternInput { Type = type };
            var other = new BoundPatternInput { Type = type };
            var order = Choose(ValueEquals(flag, other, type), Number(0), Choose(flag, Number(1), Number(-1)));
            return Capture(left, flag, Capture(right, other, order));
        }

        if (type.IsFloat)
        {
            return OrderValues(left, right, type, nanFirst: true);
        }

        if (type.IsInteger || type.Kind == BoundKind.Enum)
        {
            return OrderValues(left, right, type, nanFirst: false);
        }

        if (type == _object || !_sources.TryGetValue(type, out var source) || type.Kind is not (BoundKind.Class or BoundKind.Struct))
        {
            return MissingComparison(syntax, type);
        }

        var compare = ElementMethod(source, "CompareTo", method => method.Parameters.Length == 1
            && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type.OriginalDefinition, source.OriginalDefinition));
        if (compare == null)
        {
            return MissingComparison(syntax, type);
        }

        if (type.Kind == BoundKind.Struct)
        {
            return BindMemberCall(left, compare, [right]);
        }

        var first = new BoundPatternInput { Type = type };
        var second = new BoundPatternInput { Type = type };
        var comparison = Choose(RefCompare(first, NullLiteral(), OperatorKind.EqualsEquals),
            Choose(RefCompare(second, NullLiteral(), OperatorKind.EqualsEquals), Number(0), Number(-1)),
            Choose(RefCompare(second, NullLiteral(), OperatorKind.EqualsEquals), Number(1),
                BindMemberCall(first, compare, [second])));
        return Capture(left, first, Capture(right, second, comparison));
    }

    private BoundExpr OrderValues(BoundExpr left, BoundExpr right, TypeSymbol type, bool nanFirst)
    {
        var representation = type.EnumUnderlyingType ?? type;
        var (kind, unsigned) = representation switch
        {
            _ when representation == _double => (BinKind.DoubleCmp, false),
            _ when representation == _float => (BinKind.FloatCmp, false),
            _ when representation == _long || representation == _ulong => (BinKind.LongCmp, representation.IsUnsignedInteger),
            _ => (BinKind.IntCmp, representation.IsUnsignedInteger)
        };
        var first = new BoundPatternInput { Type = type };
        var second = new BoundPatternInput { Type = type };

        BoundExpr Test(OperatorKind op, BoundExpr a, BoundExpr b) => new BoundBinary
        {
            Type = _bool, Op = op, Kind = kind, IsUnsigned = unsigned, Left = a, Right = b
        };

        BoundExpr order = Choose(Test(OperatorKind.Less, first, second), Number(-1),
            Choose(Test(OperatorKind.Greater, first, second), Number(1), Number(0)));
        if (nanFirst)
        {
            // Neither operand is less or greater only when one is NaN or both are equal.
            var firstIsNan = Test(OperatorKind.BangEquals, first, first);
            var secondIsNan = Test(OperatorKind.BangEquals, second, second);
            order = Choose(Test(OperatorKind.Less, first, second), Number(-1),
                Choose(Test(OperatorKind.Greater, first, second), Number(1),
                    Choose(Test(OperatorKind.EqualsEquals, first, second), Number(0),
                        Choose(firstIsNan, Choose(secondIsNan, Number(0), Number(-1)), Number(1)))));
        }

        return Capture(left, first, Capture(right, second, order));
    }

    // An array has no interface table, so a conversion to IEnumerable<T> wraps it
    // in ArraySequence<T>. A null array stays null.
    private BoundExpr ArrayAsSequence(BoundExpr array, IArrayTypeSymbol arrayType, TypeSymbol target, SyntaxNode syntax)
    {
        var definition = _compilation.GetTypeByMetadataName("System.Collections.Generic.ArraySequence`1");
        if (definition == null)
        {
            return ReportElement(syntax, "an array cannot be converted to an interface here");
        }

        var wrapper = MapType(definition.Construct(arrayType.ElementType), syntax.GetLocation());
        var constructor = wrapper.Methods.Find(method => method.IsConstructor);
        if (wrapper == _error || constructor == null || !ImplementsInterface(wrapper, target))
        {
            return ReportElement(syntax, $"an array cannot be converted to '{target.Name}': only IEnumerable<T> is supported");
        }

        var input = new BoundPatternInput { Type = array.Type };
        var created = new BoundConversion
        {
            Type = target,
            Operand = new BoundNewObject { Type = wrapper, Ctor = constructor, Arguments = [input], Site = Site(syntax) }
        };
        var missing = new BoundLiteral { Type = target, LitKind = LiteralKind.Null };
        return Capture(array, input, Choose(RefCompare(input, NullLiteral(), OperatorKind.EqualsEquals), missing, created));
    }

    private static BoundExpr Choose(BoundExpr condition, BoundExpr whenTrue, BoundExpr whenFalse) =>
        new BoundChoice { Condition = condition, WhenTrue = whenTrue, WhenFalse = whenFalse, Type = whenTrue.Type };

    private BoundExpr MissingComparison(SyntaxNode syntax, TypeSymbol type) =>
        ReportElement(syntax, $"ordering element type '{type.Name}' is not supported: declare CompareTo({type.Name}) and implement IComparable<{type.Name}>");

    private BoundExpr ElementEquals(BoundExpr left, BoundExpr right, TypeSymbol type, SyntaxNode syntax)
    {
        if (type == _string)
        {
            return new BoundBinary { Type = _bool, Op = OperatorKind.EqualsEquals, Kind = BinKind.StrEq, Left = left, Right = right };
        }

        if (type.IsFloat || type == _decimal || type.IsDelegate)
        {
            return UnsupportedElement(syntax, type);
        }

        if (type == _bool || type.IsInteger || type.Kind == BoundKind.Enum)
        {
            return ValueEquals(left, right, type);
        }

        if (type.Kind is BoundKind.Array or BoundKind.Interface)
        {
            return RefCompare(left, right, OperatorKind.EqualsEquals);
        }

        if (type == _object || !_sources.TryGetValue(type, out var source))
        {
            return UnsupportedElement(syntax, type);
        }

        if (type.Kind == BoundKind.Class && IsRecordClass(source))
        {
            return ValueEquals(left, right, type);
        }

        var equals = ElementMethod(source, "Equals", method => method.Parameters.Length == 1
            && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type.OriginalDefinition, source.OriginalDefinition));

        if (type.Kind == BoundKind.Struct)
        {
            return equals == null
                ? MissingElementMethod(syntax, type, $"Equals({type.Name})")
                : BindMemberCall(left, equals, [right]);
        }

        if (type.Kind != BoundKind.Class)
        {
            return UnsupportedElement(syntax, type);
        }

        equals ??= IsAnonymousClass(source)
            ? AnonymousMethod(type, "Equals")
            : ElementMethod(source, "Equals", method => method.IsOverride && method.Parameters.Length == 1
                && method.Parameters[0].Type.SpecialType == SpecialType.System_Object);
        if (equals == null)
        {
            return RefCompare(left, right, OperatorKind.EqualsEquals);
        }

        return EqualsThroughMethod(left, right, type, equals);
    }

    // A null left operand equals only a null right operand, as EqualityComparer<T>.Default does.
    private BoundExpr EqualsThroughMethod(BoundExpr left, BoundExpr right, TypeSymbol type, MethodSymbol equals)
    {
        var leftInput = new BoundPatternInput { Type = type };
        var rightInput = new BoundPatternInput { Type = type };
        var argument = equals.Parameters[0].Type == _object
            ? (BoundExpr)new BoundConversion { Operand = rightInput, Type = _object }
            : rightInput;
        var comparison = new BoundChoice
        {
            Condition = RefCompare(leftInput, NullLiteral(), OperatorKind.EqualsEquals),
            WhenTrue = RefCompare(rightInput, NullLiteral(), OperatorKind.EqualsEquals),
            WhenFalse = BindMemberCall(leftInput, equals, [argument]),
            Type = _bool
        };
        return Capture(left, leftInput, Capture(right, rightInput, comparison));
    }

    private BoundExpr ElementHash(BoundExpr value, TypeSymbol type, SyntaxNode syntax)
    {
        if (type == _string)
        {
            // The runtime hashes a null string to zero, so the hash needs no null check here.
            return StringOperation(StringOp.Hash, _int, null, [value]);
        }

        if (type.IsFloat || type == _decimal || type.IsDelegate)
        {
            return UnsupportedElement(syntax, type);
        }

        if (type == _long || type == _ulong)
        {
            return LongHash(value, type);
        }

        if (type == _bool || type.IsInteger || type.Kind == BoundKind.Enum)
        {
            return HashOf(value, type) ?? UnsupportedElement(syntax, type);
        }

        if (type.Kind is BoundKind.Array or BoundKind.Interface)
        {
            return NullSafeHash(value, type, input => new BoundIdentityHash { Operand = input, Type = _int });
        }

        if (type == _object || !_sources.TryGetValue(type, out var source))
        {
            return UnsupportedElement(syntax, type);
        }

        var hash = IsAnonymousClass(source)
            ? AnonymousMethod(type, "GetHashCode")
            : ElementMethod(source, "GetHashCode", method => method.IsOverride && method.Parameters.Length == 0);

        if (type.Kind == BoundKind.Struct)
        {
            return hash == null
                ? MissingElementMethod(syntax, type, "GetHashCode()")
                : BindMemberCall(value, hash, []);
        }

        if (type.Kind != BoundKind.Class)
        {
            return UnsupportedElement(syntax, type);
        }

        if (IsRecordClass(source))
        {
            return HashOf(value, type) ?? UnsupportedElement(syntax, type);
        }

        return NullSafeHash(value, type, input => hash == null
            ? new BoundIdentityHash { Operand = input, Type = _int }
            : BindMemberCall(input, hash, []));
    }

    // The fold keeps the high half of a 64-bit value, so keys that differ only
    // above bit 31 do not share a bucket. The value is captured once.
    private BoundExpr LongHash(BoundExpr value, TypeSymbol type)
    {
        var input = new BoundPatternInput { Type = type };
        var shifted = new BoundBinary
        {
            Type = type, Op = OperatorKind.RightShift, Kind = BinKind.LongArith, IsUnsigned = type.IsUnsignedInteger,
            Left = input, Right = Number(32)
        };
        var folded = new BoundBinary { Type = type, Op = OperatorKind.Caret, Kind = BinKind.LongArith, Left = input, Right = shifted };
        return Capture(value, input, NumericConversion(folded, _int));
    }

    // Hashes a nullable reference as zero, the same value a null element gets.
    private BoundExpr NullSafeHash(BoundExpr value, TypeSymbol type, Func<BoundExpr, BoundExpr> hashOfInput)
    {
        var input = new BoundPatternInput { Type = type };
        return Capture(value, input, new BoundChoice
        {
            Condition = RefCompare(input, NullLiteral(), OperatorKind.EqualsEquals),
            WhenTrue = Number(0),
            WhenFalse = hashOfInput(input),
            Type = _int
        });
    }

    // The matching method that the type or a class it derives from declares.
    // Object's and ValueType's own members are not searched, so a missing
    // override yields null.
    private MethodSymbol? ElementMethod(INamedTypeSymbol source, string name, Func<IMethodSymbol, bool> match)
    {
        for (var current = source; current != null
            && current.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType);
            current = current.BaseType)
        {
            var found = current.GetMembers(name).OfType<IMethodSymbol>().FirstOrDefault(match);
            if (found != null)
            {
                return MapMethod(found, source.Locations.FirstOrDefault());
            }
        }

        return null;
    }

    private BoundExpr UnsupportedElement(SyntaxNode syntax, TypeSymbol type) =>
        ReportElement(syntax, $"collection element type '{type.Name}' is not supported");

    private BoundExpr MissingElementMethod(SyntaxNode syntax, TypeSymbol type, string signature) =>
        ReportElement(syntax, $"struct element type '{type.Name}' must declare {signature} to be used in a collection");

    // The same message from every instantiation of a collection method is reported once.
    private BoundExpr ReportElement(SyntaxNode syntax, string message)
    {
        if (_reportedElements.Add(message))
        {
            Report(syntax, message, DiagnosticCatalog.UnsupportedConstructId);
        }

        return ErrorExpr();
    }
}
