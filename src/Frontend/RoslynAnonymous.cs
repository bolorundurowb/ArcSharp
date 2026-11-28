using ArcSharp.Binding;
using ArcSharp.Diagnostics;
using ArcSharp.Lexing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace ArcSharp.Frontend;

// Anonymous types come from `new { ... }` and from the transparent identifiers
// that Roslyn uses to carry range variables between query clauses. An anonymous
// type is a class with read-only properties. Roslyn declares its constructor
// without a body, and it declares no Equals, GetHashCode or ToString at all, so
// those are written here as bound trees, the same way record members are.
sealed partial class RoslynLowering
{
    private static bool IsAnonymousClass(ITypeSymbol? type) =>
        type is INamedTypeSymbol { IsAnonymousType: true, TypeKind: Microsoft.CodeAnalysis.TypeKind.Class };

    // One instantiation of a generic method can reach the same anonymous type
    // symbol with a different type argument, and the type would be mapped only
    // once, so a type that mentions a type parameter is refused.
    private bool MentionsTypeParameter(INamedTypeSymbol anonymous, Location? location)
    {
        foreach (var property in anonymous.GetMembers().OfType<IPropertySymbol>())
        {
            if (MentionsTypeParameter(property.Type))
            {
                Report(location, "an anonymous type that uses a type parameter is not supported", DiagnosticCatalog.UnsupportedConstructId);
                return true;
            }
        }

        return false;
    }

    private static bool MentionsTypeParameter(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => true,
        IArrayTypeSymbol array => MentionsTypeParameter(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.Any(MentionsTypeParameter),
        _ => false
    };

    private BoundExpr LowerAnonymousCreation(IAnonymousObjectCreationOperation creation)
    {
        var type = MapType(creation.Type, creation.Syntax.GetLocation());
        var constructor = type.Methods.Find(method => method.IsConstructor);
        if (type == _error || constructor == null)
        {
            return ErrorExpr();
        }

        var values = new List<BoundExpr>();
        foreach (var initialiser in creation.Initializers)
        {
            if (initialiser is not ISimpleAssignmentOperation assignment)
            {
                return UnsupportedExpr(initialiser);
            }

            values.Add(LowerExpr(assignment.Value));
        }

        // The object can outlive the statement that built it, so its values
        // keep their own ARC ownership.
        return new BoundNewObject
        {
            Type = type, Ctor = constructor, Arguments = values, Site = Site(creation.Syntax), CapturesArguments = true
        };
    }

    // The constructor stores each argument in the property of the same name.
    private void LowerAnonymousConstructor(MethodSymbol method, BoundBlock block)
    {
        var type = method.Owner;
        foreach (var parameter in method.Parameters)
        {
            if (type.Properties.Find(candidate => candidate.Name == parameter.Name)?.BackingField is not { } backing)
            {
                continue;
            }

            block.Statements.Add(new BoundExprStmt
            {
                Expression = new BoundAssign
                {
                    Target = Field(new BoundThis { Type = type }, backing),
                    Value = new BoundParam { Symbol = parameter, Type = parameter.Type },
                    Type = backing.Type
                }
            });
        }
    }

    private MethodSymbol? AnonymousMethod(TypeSymbol type, string name) =>
        type.Methods.Find(method => method.Name == name && method.IsOverride);

    // The hash method of a record or an anonymous type, whose members are compared by value.
    private MethodSymbol? ValueClassHashMethod(TypeSymbol type, INamedTypeSymbol source)
    {
        if (IsRecordClass(source))
        {
            return RecordHashMethod(source);
        }

        return IsAnonymousClass(source) ? AnonymousMethod(type, "GetHashCode") : null;
    }

    // Roslyn lists no Equals, GetHashCode or ToString on an anonymous type, so
    // each is added here as an override with a generated body. The bodies read
    // the backing fields, which are known before the layout is done.
    private void AddAnonymousMembers(TypeSymbol type, INamedTypeSymbol symbol, List<FieldSymbol> fields, List<MethodSymbol> methods)
    {
        var other = new ParamSymbol { Name = "other", Type = _object, Index = 0 };
        var equals = Synthesise(type, "Equals", _bool, [other], methods);
        var hash = Synthesise(type, "GetHashCode", _int, [], methods);
        var text = Synthesise(type, "ToString", _string, [], methods);
        var self = new BoundThis { Type = type };

        AddBody(equals, AnonymousEquals(self, other, fields));
        AddBody(hash, FoldHash(Number(17), self, fields));
        AddBody(text, AnonymousText(type, self, symbol));
    }

    private static MethodSymbol Synthesise(TypeSymbol owner, string name, TypeSymbol returnType,
        List<ParamSymbol> parameters, List<MethodSymbol> methods)
    {
        var method = new MethodSymbol
        {
            Name = name,
            Owner = owner,
            ReturnType = returnType,
            IsPublic = true,
            IsOverride = true,
            DeclarationLine = owner.DeclarationLine,
            Parameters = parameters
        };
        methods.Add(method);
        return method;
    }

    private void AddBody(MethodSymbol method, BoundExpr value) =>
        _readyBodies.Add(new BoundMethodBody
        {
            Method = method,
            Body = new BoundBlock { Statements = [new BoundReturn { Value = value }] },
            AllLocals = []
        });

    private BoundExpr AnonymousEquals(BoundThis self, ParamSymbol other, List<FieldSymbol> fields)
    {
        var type = self.Type;
        var typed = new BoundPatternInput { Type = type };
        var result = RefCompare(typed, NullLiteral(), TokenKind.BangEquals);
        foreach (var field in fields)
        {
            var nested = _sources.TryGetValue(field.Type, out var source) && IsAnonymousClass(source)
                ? AnonymousMethod(field.Type, "Equals")
                : null;
            var same = nested == null
                ? ValueEquals(Field(self, field), Field(typed, field), field.Type)
                : EqualsThroughMethod(Field(self, field), Field(typed, field), field.Type, nested);
            result = And(result, same);
        }

        var cast = new BoundAs { Operand = new BoundParam { Symbol = other, Type = other.Type }, TestType = type, Type = type };
        return Capture(cast, typed, result);
    }

    // The text form is `{ Name = Ada, Age = 36 }`, as in .NET.
    private BoundExpr AnonymousText(TypeSymbol type, BoundThis self, INamedTypeSymbol symbol)
    {
        BoundExpr text = TextLiteral("{ ", type);
        var first = true;
        foreach (var property in symbol.GetMembers().OfType<IPropertySymbol>())
        {
            if (type.Properties.Find(candidate => candidate.Name == property.Name)?.BackingField is not { } backing)
            {
                continue;
            }

            text = Concatenate(text, TextLiteral((first ? "" : ", ") + property.Name + " = ", type));
            text = Concatenate(text, TextOf(Field(self, backing), property.Type, type));
            first = false;
        }

        return Concatenate(text, TextLiteral(" }", type));
    }
}
