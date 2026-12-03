using System.Collections.Immutable;
using ArcSharp.Binding;
using ArcSharp.Diagnostics;
using BoundKind = ArcSharp.Binding.TypeKind;
using RoslynKind = Microsoft.CodeAnalysis.TypeKind;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace ArcSharp.Frontend;

// A dynamic member access is bound here, at compile time, against the classes
// the program declares. The lowered form is a chain of type tests on the
// receiver, one arm for each class member the access can reach, and an arm that
// throws RuntimeBinderException when no class matches. The chain is built from
// ordinary bound nodes, so the emitter and the runtime do not know about it.
sealed partial class RoslynLowering
{
    private List<INamedTypeSymbol>? _dynamicClasses;

    private enum DynamicKind
    {
        Call,
        Read,
        Write
    }

    private enum DynamicConversion
    {
        Identity,
        Null,
        Reference,
        Numeric,
        Box,
        Cast,
        Unbox
    }

    private sealed class DynamicAccess
    {
        public required DynamicKind Kind;
        public required IOperation? Receiver;
        public required string Name;
        public required ImmutableArray<IOperation> Arguments;
        public required SyntaxNode Syntax;
    }

    // One arm of the chain: the class that is tested for, and the member it
    // reaches. Arguments holds how each argument reaches its parameter.
    private sealed class DynamicArm
    {
        public required INamedTypeSymbol Owner;
        public required ISymbol Member;
        public required DynamicConversion[] Arguments;
        public DynamicConversion Result;
        public bool CheckedResult;
    }

    private BoundExpr LowerDynamic(IOperation operation, IConversionOperation? conversion = null, bool discard = false)
    {
        if (!DescribeDynamic(operation, discard, out var access, out var problem))
        {
            return RejectDynamic(operation, problem);
        }

        foreach (var argument in access.Arguments)
        {
            if (argument.Type == null && argument.ConstantValue is not { HasValue: true, Value: null })
            {
                return RejectDynamic(operation, "this argument has no type that a dynamic call can bind to");
            }
        }

        ITypeSymbol? target = null;
        var explicitCast = false;
        if (!discard)
        {
            target = conversion == null || conversion.Type is IDynamicTypeSymbol ? _compilation.ObjectType : conversion.Type;
            explicitCast = conversion is { IsImplicit: false };
        }

        if (access.Receiver is not { Type: IDynamicTypeSymbol } dynamicReceiver)
        {
            return LowerBoundDynamicCall(operation, access, target, explicitCast, conversion);
        }

        var arms = new List<DynamicArm>();
        var matched = false;
        var onlyVoid = true;
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var context = EnclosingType(operation);
        foreach (var type in DynamicClasses())
        {
            var found = FindDynamicMember(type, access, context, out var ambiguous);
            if (ambiguous)
            {
                Report(access.Syntax, $"the call to '{access.Name}' is ambiguous in class '{type.Name}'", "ARC2017");
                return ErrorExpr();
            }

            if (found is not { } lookup || !seen.Add(lookup.Member))
            {
                continue;
            }

            matched = true;
            var arm = new DynamicArm
            {
                Owner = lookup.Member.ContainingType,
                Member = lookup.Member,
                Arguments = lookup.Arguments
            };
            var resultType = MemberType(lookup.Member);
            if (target != null && !TryConvertDynamicResult(resultType, target, explicitCast, arm))
            {
                onlyVoid &= resultType?.SpecialType == SpecialType.System_Void;
                continue;
            }

            arms.Add(arm);
        }

        if (arms.Count == 0)
        {
            Report(access.Syntax, matched
                ? UnusableResult(access.Name, target, onlyVoid)
                : $"no class declared in this program has an accessible member '{access.Name}' that takes these arguments",
                "ARC2017");
            return ErrorExpr();
        }

        return BuildDynamicChain(access, dynamicReceiver, arms.OrderByDescending(arm => Depth(arm.Owner)).ToList(), target, conversion);
    }

    private static string UnusableResult(string name, ITypeSymbol? target, bool onlyVoid) => onlyVoid
        ? $"'{name}' returns no value, so its result cannot be used"
        : $"the result of '{name}' cannot convert to '{target?.ToDisplayString()}'";

    private bool DescribeDynamic(IOperation operation, bool discard, out DynamicAccess access, out string problem)
    {
        access = null!;
        problem = "";
        switch (operation)
        {
            case IDynamicInvocationOperation { Operation: IDynamicMemberReferenceOperation { TypeArguments.Length: > 0 } }:
                problem = "explicit type arguments on a dynamic call are not supported";
                return false;
            case IDynamicInvocationOperation { Operation: IDynamicMemberReferenceOperation member } call:
                if (call.Syntax is InvocationExpressionSyntax { ArgumentList.Arguments: var written }
                    && written.Any(argument => argument.NameColon != null || !argument.RefKindKeyword.IsKind(SyntaxKind.None)))
                {
                    problem = "named, ref, out and in arguments are not supported on a dynamic call";
                    return false;
                }

                // The receiver is null for a call by simple name, and a typed
                // value when only an argument is dynamic.
                access = new DynamicAccess
                {
                    Kind = DynamicKind.Call, Receiver = member.Instance, Name = member.MemberName,
                    Arguments = call.Arguments, Syntax = call.Syntax
                };
                return true;
            case IDynamicInvocationOperation:
                problem = "invoking a dynamic value is not supported";
                return false;
            case IDynamicMemberReferenceOperation { TypeArguments.Length: > 0 }:
                problem = "explicit type arguments on a dynamic member are not supported";
                return false;
            case IDynamicMemberReferenceOperation { Instance: { Type: IDynamicTypeSymbol } receiver } member:
                access = new DynamicAccess
                {
                    Kind = DynamicKind.Read, Receiver = receiver, Name = member.MemberName,
                    Arguments = [], Syntax = member.Syntax
                };
                return true;
            case ISimpleAssignmentOperation { Target: IDynamicMemberReferenceOperation { TypeArguments.Length: > 0 } }:
                problem = "explicit type arguments on a dynamic member are not supported";
                return false;
            case ISimpleAssignmentOperation
            {
                Target: IDynamicMemberReferenceOperation { Instance: { Type: IDynamicTypeSymbol } receiver } member
            } assignment when discard:
                access = new DynamicAccess
                {
                    Kind = DynamicKind.Write, Receiver = receiver, Name = member.MemberName,
                    Arguments = [assignment.Value], Syntax = assignment.Syntax
                };
                return true;
            case ISimpleAssignmentOperation { Target: IDynamicMemberReferenceOperation { Instance.Type: IDynamicTypeSymbol } }:
                problem = "the value of a dynamic assignment is not supported; use the assignment as a statement";
                return false;
            default:
                problem = "this dynamic operation is not supported";
                return false;
        }
    }

    private BoundExpr RejectDynamic(IOperation operation, string problem)
    {
        Report(operation.Syntax, problem, DiagnosticCatalog.UnsupportedConstructId);
        return ErrorExpr();
    }

    private BoundExpr BuildDynamicChain(DynamicAccess access, IOperation receiverOperation, List<DynamicArm> arms,
        ITypeSymbol? target, IConversionOperation? conversion)
    {
        var location = access.Syntax.GetLocation();
        var receiver = LowerExpr(receiverOperation);
        var receiverInput = new BoundPatternInput { Type = receiver.Type };
        var values = new List<BoundExpr?>();
        var inputs = new List<BoundPatternInput?>();
        foreach (var argument in access.Arguments)
        {
            // A null literal has no value to hold. Each arm makes its own.
            var isNull = argument.Type == null;
            var value = isNull ? null : LowerExpr(argument);
            values.Add(value);
            inputs.Add(value == null ? null : new BoundPatternInput { Type = value.Type });
        }

        var resultType = target == null ? _int : MapType(target, location);
        var failure = DynamicFailure(access.Syntax, resultType);
        if (failure == null)
        {
            return ErrorExpr();
        }

        var chain = failure;
        for (var i = arms.Count - 1; i >= 0; i--)
        {
            var branch = DynamicArmValue(access, arms[i], receiverInput, inputs, resultType, target == null, conversion);
            if (branch == null)
            {
                return ErrorExpr();
            }

            var owner = MapType(arms[i].Owner, location);
            chain = new BoundChoice
            {
                Condition = new BoundIs { Operand = receiverInput, TestType = owner, Type = _bool },
                WhenTrue = branch,
                WhenFalse = chain,
                Type = resultType
            };
        }

        for (var i = values.Count - 1; i >= 0; i--)
        {
            if (values[i] is { } value)
            {
                chain = Capture(value, inputs[i]!, chain);
            }
        }

        return Capture(receiver, receiverInput, chain);
    }

    private BoundExpr? DynamicFailure(SyntaxNode syntax, TypeSymbol resultType)
    {
        var symbol = _compilation.GetTypeByMetadataName("Microsoft.CSharp.RuntimeBinder.RuntimeBinderException");
        var type = symbol == null ? null : MapType(symbol, syntax.GetLocation());
        var constructor = type?.Methods.Find(method => method.IsConstructor && method.Parameters.Count == 0);
        if (type == null || constructor == null)
        {
            Report(syntax, "the RuntimeBinderException class was not found", "ARC2001");
            return null;
        }

        return new BoundSwitchFailure
        {
            Type = resultType,
            Exception = new BoundNewObject { Type = type, Ctor = constructor, Site = Site(syntax) }
        };
    }

    private BoundExpr? DynamicArmValue(DynamicAccess access, DynamicArm arm, BoundPatternInput receiverInput,
        List<BoundPatternInput?> inputs, TypeSymbol resultType, bool discard, IConversionOperation? conversion)
    {
        var location = access.Syntax.GetLocation();
        var owner = MapType(arm.Owner, location);
        var receiver = new BoundConversion { Operand = receiverInput, Type = owner };
        BoundExpr value;
        switch (arm.Member)
        {
            case IMethodSymbol method:
            {
                var mapped = MapMethod(method, location);
                if (mapped == null)
                {
                    Report(access.Syntax, $"'{arm.Owner.Name}' has no method '{method.Name}'", "ARC2002");
                    return null;
                }

                var arguments = new List<BoundExpr>();
                for (var i = 0; i < inputs.Count; i++)
                {
                    arguments.Add(DynamicArgument(arm.Arguments[i], inputs[i], MapType(method.Parameters[i].Type, location)));
                }

                value = BindMemberCall(receiver, mapped, arguments);
                break;
            }
            case IFieldSymbol field:
            {
                var mapped = MapField(field, location);
                if (mapped == null)
                {
                    Report(access.Syntax, $"unknown field '{field.Name}'", "ARC2002");
                    return null;
                }

                BoundExpr read = new BoundFieldAccess { Receiver = receiver, Field = mapped, Type = mapped.Type };
                value = access.Kind == DynamicKind.Write
                    ? new BoundAssign
                    {
                        Target = read, Type = mapped.Type,
                        Value = DynamicArgument(arm.Arguments[0], inputs[0], mapped.Type)
                    }
                    : read;
                break;
            }
            case IPropertySymbol property:
            {
                var accessor = access.Kind == DynamicKind.Write ? property.SetMethod : property.GetMethod;
                var mapped = accessor == null ? null : MapMethod(accessor, location);
                if (mapped == null)
                {
                    Report(access.Syntax, $"'{property.Name}' has no accessor for this use", "ARC2002");
                    return null;
                }

                if (access.Kind == DynamicKind.Write)
                {
                    var assigned = BindMemberCall(receiver, mapped,
                        [DynamicArgument(arm.Arguments[0], inputs[0], mapped.Parameters[^1].Type)]);
                    assigned.Type = mapped.Parameters[^1].Type;
                    assigned.ReturnsAssignedValue = true;
                    value = assigned;
                }
                else
                {
                    value = BindMemberCall(receiver, mapped, []);
                }

                break;
            }
            default:
                return null;
        }

        if (discard)
        {
            // A statement discards the result, whatever its type, so every arm
            // yields the same placeholder value.
            return new BoundSequence { Effects = [value], Value = Number(0), Type = _int };
        }

        return ConvertDynamicResult(value, resultType, arm, access.Syntax, conversion?.IsChecked ?? false);
    }

    private BoundExpr DynamicArgument(DynamicConversion how, BoundExpr? value, TypeSymbol parameter) => how switch
    {
        DynamicConversion.Null => DefaultValue(parameter),
        DynamicConversion.Identity => value!,
        DynamicConversion.Unbox => new BoundUnbox { Operand = value!, BoxedValue = StructBox(parameter), Type = parameter },
        DynamicConversion.Cast => new BoundConversion { Operand = value!, Type = parameter, CastCheck = true },
        _ => new BoundConversion { Operand = value!, Type = parameter }
    };

    // Only the argument expressions are dynamic here, so the receiver and the
    // method group are known to the compiler. The call binds to the one method
    // of the group that every argument can reach, with each dynamic argument
    // cast to its parameter. When several methods apply, the run-time type of
    // an argument would have to choose between them, and the call is rejected.
    private BoundExpr LowerBoundDynamicCall(IOperation operation, DynamicAccess access, ITypeSymbol? target,
        bool explicitCast, IConversionOperation? conversion)
    {
        if (access.Kind != DynamicKind.Call)
        {
            return RejectDynamic(operation, "this dynamic operation is not supported");
        }

        var location = access.Syntax.GetLocation();
        var model = _compilation.GetSemanticModel(access.Syntax.SyntaxTree);
        var within = (ISymbol?)EnclosingType(operation) ?? _compilation.Assembly;
        var applicable = new List<(IMethodSymbol Method, DynamicConversion[] Arguments)>();
        // Roslyn reports a group of one in Symbol, and a larger group in CandidateSymbols.
        var info = model.GetSymbolInfo(access.Syntax);
        var group = info.Symbol != null ? [info.Symbol] : info.CandidateSymbols;
        foreach (var candidate in group.OfType<IMethodSymbol>())
        {
            if (candidate is { MethodKind: MethodKind.Ordinary, IsGenericMethod: false, ReturnsByRef: false, ReturnsByRefReadonly: false }
                && IsDeclaredInProgram(candidate)
                && candidate.Parameters.Length == access.Arguments.Length
                && candidate.Parameters.All(parameter => parameter.RefKind == RefKind.None)
                && _compilation.IsSymbolAccessibleWithin(candidate, within, access.Receiver?.Type)
                && TryPassArguments(candidate.Parameters.Select(parameter => parameter.Type), access.Arguments, out var conversions))
            {
                applicable.Add((candidate, conversions));
            }
        }

        if (applicable.Count > 1)
        {
            applicable = applicable.Where(candidate => candidate.Arguments.All(how => how == DynamicConversion.Identity)).ToList();
            if (applicable.Count != 1)
            {
                Report(access.Syntax, $"the call to '{access.Name}' has several candidate methods, and a dynamic argument cannot choose between them at compile time", "ARC2017");
                return ErrorExpr();
            }
        }

        if (applicable.Count == 0)
        {
            Report(access.Syntax, $"no method '{access.Name}' declared in this program accepts these arguments", "ARC2017");
            return ErrorExpr();
        }

        var (method, chosen) = applicable[0];
        var arm = new DynamicArm { Owner = method.ContainingType, Member = method, Arguments = chosen };
        if (target != null && !TryConvertDynamicResult(method.ReturnType, target, explicitCast, arm))
        {
            Report(access.Syntax, UnusableResult(access.Name, target, method.ReturnType.SpecialType == SpecialType.System_Void),
                "ARC2017");
            return ErrorExpr();
        }

        var mapped = MapMethod(method, location);
        if (mapped == null)
        {
            Report(access.Syntax, $"'{method.ContainingType.Name}' has no method '{method.Name}'", "ARC2002");
            return ErrorExpr();
        }

        BoundExpr? receiver = null;
        if (!mapped.IsStatic)
        {
            receiver = access.Receiver == null ? SourceReceiver() : LowerExpr(access.Receiver);
        }

        var arguments = new List<BoundExpr>();
        for (var i = 0; i < access.Arguments.Length; i++)
        {
            var value = chosen[i] == DynamicConversion.Null ? null : LowerExpr(access.Arguments[i]);
            arguments.Add(DynamicArgument(chosen[i], value, MapType(method.Parameters[i].Type, location)));
        }

        var call = BindMemberCall(receiver, mapped, arguments);
        return target == null
            ? call
            : ConvertDynamicResult(call, MapType(target, location), arm, access.Syntax, conversion?.IsChecked ?? false);
    }

    private BoundExpr ConvertDynamicResult(BoundExpr value, TypeSymbol to, DynamicArm arm, SyntaxNode syntax, bool isChecked)
    {
        if (value.Type == to)
        {
            return value;
        }

        return arm.Result switch
        {
            DynamicConversion.Box => new BoundConversion { Operand = BoxValue(value, syntax), Type = to },
            DynamicConversion.Reference => new BoundConversion
            {
                Operand = value, Type = to, CastCheck = arm.CheckedResult && to.Kind == BoundKind.Class && to != _object
            },
            DynamicConversion.Numeric => new BoundConversion { Operand = value, Type = to, IsChecked = isChecked },
            _ => value
        };
    }

    // Finds the member that a call on an instance of 'type' reaches, starting
    // at the class and moving to its bases, as C# member lookup does. A level
    // that offers an applicable member ends the search. Overrides are found at
    // their own class, and the call stays virtual.
    private (ISymbol Member, DynamicConversion[] Arguments)? FindDynamicMember(INamedTypeSymbol type, DynamicAccess access,
        INamedTypeSymbol? context, out bool ambiguous)
    {
        ambiguous = false;
        var within = (ISymbol?)context ?? _compilation.Assembly;
        for (var level = type; level != null && level.SpecialType != SpecialType.System_Object; level = level.BaseType)
        {
            var applicable = new List<(ISymbol Member, DynamicConversion[] Arguments)>();
            foreach (var member in level.GetMembers(access.Name))
            {
                if (!member.IsStatic && IsDeclaredInProgram(member) && _compilation.IsSymbolAccessibleWithin(member, within, type)
                    && AcceptsDynamicAccess(member, access, within, type, out var conversions))
                {
                    applicable.Add((member, conversions));
                }
            }

            if (applicable.Count == 1)
            {
                return applicable[0];
            }

            if (applicable.Count > 1)
            {
                var exact = applicable.Where(candidate => candidate.Arguments.All(how => how == DynamicConversion.Identity)).ToList();
                if (exact.Count == 1)
                {
                    return exact[0];
                }

                ambiguous = true;
                return null;
            }
        }

        return null;
    }

    private bool AcceptsDynamicAccess(ISymbol member, DynamicAccess access, ISymbol within, INamedTypeSymbol through,
        out DynamicConversion[] conversions)
    {
        conversions = [];
        switch (access.Kind, member)
        {
            case (DynamicKind.Call, IMethodSymbol
            {
                MethodKind: MethodKind.Ordinary, IsGenericMethod: false, ReturnsByRef: false, ReturnsByRefReadonly: false
            } method) when method.Parameters.Length == access.Arguments.Length
                && method.Parameters.All(parameter => parameter.RefKind == RefKind.None):
                return TryPassArguments(method.Parameters.Select(parameter => parameter.Type), access.Arguments, out conversions);
            case (DynamicKind.Read, IFieldSymbol { IsConst: false, RefKind: RefKind.None, IsFixedSizeBuffer: false }):
                return true;
            case (DynamicKind.Read, IPropertySymbol { IsIndexer: false, ReturnsByRef: false, ReturnsByRefReadonly: false, GetMethod: { } getter }):
                return _compilation.IsSymbolAccessibleWithin(getter, within, through);
            case (DynamicKind.Write, IFieldSymbol { IsConst: false, IsReadOnly: false, RefKind: RefKind.None, IsFixedSizeBuffer: false } field):
                return TryPassArguments([field.Type], access.Arguments, out conversions);
            case (DynamicKind.Write, IPropertySymbol
            {
                IsIndexer: false, ReturnsByRef: false, ReturnsByRefReadonly: false, SetMethod: { IsInitOnly: false } setter
            } property):
                return _compilation.IsSymbolAccessibleWithin(setter, within, through)
                    && TryPassArguments([property.Type], access.Arguments, out conversions);
            default:
                return false;
        }
    }

    private bool TryPassArguments(IEnumerable<ITypeSymbol> parameters, ImmutableArray<IOperation> arguments, out DynamicConversion[] conversions)
    {
        conversions = new DynamicConversion[arguments.Length];
        var index = 0;
        foreach (var parameter in parameters)
        {
            if (!TryPassArgument(arguments[index].Type, parameter, out conversions[index]))
            {
                return false;
            }

            index++;
        }

        return true;
    }

    // An argument reaches a parameter unchanged, through a reference upcast, or
    // through a built-in numeric widening. Anything else needs a conversion this
    // binder does not model, so the member does not apply.
    private bool TryPassArgument(ITypeSymbol? argument, ITypeSymbol parameter, out DynamicConversion how)
    {
        how = DynamicConversion.Identity;
        var to = parameter is IDynamicTypeSymbol ? _compilation.ObjectType : parameter;
        if (argument is IDynamicTypeSymbol)
        {
            // The object that arrives is checked against the parameter's class.
            // Strings, arrays, interfaces and primitives are not held by a dynamic.
            if (to.SpecialType == SpecialType.System_Object)
            {
                return true;
            }

            if (to is { TypeKind: RoslynKind.Class, SpecialType: SpecialType.None })
            {
                how = DynamicConversion.Cast;
                return true;
            }

            if (to is { TypeKind: RoslynKind.Struct, SpecialType: SpecialType.None }
                && to.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T)
            {
                how = DynamicConversion.Unbox;
                return true;
            }

            return false;
        }

        if (argument == null)
        {
            how = DynamicConversion.Null;
            return to.IsReferenceType;
        }

        if (SymbolEqualityComparer.Default.Equals(argument, to))
        {
            return true;
        }

        var conversion = _compilation.ClassifyConversion(argument, to);
        if (conversion is not { Exists: true, IsImplicit: true })
        {
            return false;
        }

        if (conversion.IsReference)
        {
            how = DynamicConversion.Reference;
            return true;
        }

        if (conversion.IsNumeric && IsPlainNumber(argument) && IsPlainNumber(to))
        {
            how = DynamicConversion.Numeric;
            return true;
        }

        return conversion.IsIdentity;
    }

    private bool TryConvertDynamicResult(ITypeSymbol? from, ITypeSymbol to, bool isExplicit, DynamicArm arm)
    {
        if (from == null || from.SpecialType == SpecialType.System_Void)
        {
            return false;
        }

        if (SymbolEqualityComparer.Default.Equals(from, to))
        {
            arm.Result = DynamicConversion.Identity;
            return true;
        }

        var conversion = _compilation.ClassifyConversion(from, to);
        if (!conversion.Exists || !(conversion.IsImplicit || isExplicit))
        {
            return false;
        }

        if (conversion.IsIdentity)
        {
            arm.Result = DynamicConversion.Identity;
            return true;
        }

        if (conversion.IsReference)
        {
            arm.Result = DynamicConversion.Reference;
            arm.CheckedResult = !conversion.IsImplicit;
            return true;
        }

        if (conversion.IsNumeric && IsPlainNumber(from) && IsPlainNumber(to))
        {
            arm.Result = DynamicConversion.Numeric;
            return true;
        }

        if (conversion.IsBoxing && conversion.IsImplicit && to.SpecialType == SpecialType.System_Object
            && from is { TypeKind: RoslynKind.Struct, SpecialType: SpecialType.None }
            && from.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T)
        {
            arm.Result = DynamicConversion.Box;
            return true;
        }

        return false;
    }

    // Library members, such as Console.WriteLine, are lowered by name rather than
    // as ordinary calls, so a dynamic access cannot bind to them.
    private bool IsDeclaredInProgram(ISymbol member) =>
        SymbolEqualityComparer.Default.Equals(member.ContainingAssembly, _compilation.Assembly);

    private static bool IsPlainNumber(ITypeSymbol type) => type.SpecialType is SpecialType.System_SByte or SpecialType.System_Byte
        or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32
        or SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Char
        or SpecialType.System_Single or SpecialType.System_Double;

    private static ITypeSymbol? MemberType(ISymbol member) => member switch
    {
        IMethodSymbol method => method.ReturnType,
        IFieldSymbol field => field.Type,
        IPropertySymbol property => property.Type,
        _ => null
    };

    private static int Depth(INamedTypeSymbol type)
    {
        var depth = 0;
        for (var level = type.BaseType; level != null; level = level.BaseType)
        {
            depth++;
        }

        return depth;
    }

    private INamedTypeSymbol? EnclosingType(IOperation operation)
    {
        var model = _compilation.GetSemanticModel(operation.Syntax.SyntaxTree);
        var symbol = model.GetEnclosingSymbol(operation.Syntax.SpanStart);
        return symbol as INamedTypeSymbol ?? symbol?.ContainingType;
    }

    // The classes a dynamic value can hold: the concrete, non-generic classes the
    // program declares. Library classes are left out, because their members are
    // often lowered by name and cannot be called through an ordinary call node.
    private IEnumerable<INamedTypeSymbol> DynamicClasses()
    {
        if (_dynamicClasses != null)
        {
            return _dynamicClasses;
        }

        _dynamicClasses = [];
        Collect(_compilation.Assembly.GlobalNamespace);
        return _dynamicClasses;

        void Collect(INamespaceOrTypeSymbol container)
        {
            foreach (var member in container.GetMembers())
            {
                if (member is INamespaceSymbol nested)
                {
                    Collect(nested);
                }
                else if (member is INamedTypeSymbol type)
                {
                    if (IsDynamicClass(type))
                    {
                        _dynamicClasses.Add(type);
                    }

                    Collect(type);
                }
            }
        }
    }

    private static bool IsDynamicClass(INamedTypeSymbol type)
    {
        if (type is not { TypeKind: RoslynKind.Class, IsAbstract: false, IsStatic: false, IsAnonymousType: false })
        {
            return false;
        }

        for (var level = type; level != null; level = level.ContainingType)
        {
            if (level.IsGenericType)
            {
                return false;
            }
        }

        return type.Locations.Any(location => location.SourceTree is { } tree
            && !tree.FilePath.StartsWith("corelib/", StringComparison.Ordinal));
    }

    // True when an operator, a compound assignment or an await has a dynamic
    // operand. Roslyn binds it at run time, and the compiler does not.
    private static bool UsesDynamicOperand(IOperation operation) =>
        operation.Type is IDynamicTypeSymbol || operation.ChildOperations.Any(child => child.Type is IDynamicTypeSymbol);

    // A dynamic value converts to a class or a struct that the object holds. The
    // class cast is checked and raises InvalidCastException, as an explicit cast does.
    private BoundExpr LowerFromDynamic(IConversionOperation conversion)
    {
        var value = LowerExpr(conversion.Operand);
        var type = MapType(conversion.Type, conversion.Syntax.GetLocation());
        if (type == _error || value.Type == _error)
        {
            return value;
        }

        if (type.Kind == BoundKind.Class)
        {
            return new BoundConversion { Operand = value, Type = type, CastCheck = type != _object };
        }

        if (type is { Kind: BoundKind.Struct, NullableElementType: null } && type != _decimal)
        {
            return new BoundUnbox { Operand = value, BoxedValue = StructBox(type), Type = type };
        }

        return RejectDynamic(conversion, "a dynamic value converts only to object, a class or a struct; use a typed local");
    }

    private BoundExpr LowerEffect(IOperation operation) =>
        operation is IDynamicInvocationOperation or ISimpleAssignmentOperation { Target: IDynamicMemberReferenceOperation }
            ? LowerDynamic(operation, discard: true)
            : LowerExpr(operation);
}
