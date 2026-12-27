using ArcSharp.Binding;
using ArcSharp.Diagnostics;
using ArcSharp.Syntax;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using RoslynRefKind = Microsoft.CodeAnalysis.RefKind;

namespace ArcSharp.Frontend;

sealed partial class RoslynLowering
{
    private BoundExpr? LowerNumericCall(IInvocationOperation call)
    {
        var target = call.TargetMethod;
        var owner = target.ContainingType;
        if (owner.ToDisplayString() == "System.NativeMath"
            && call.Syntax.SyntaxTree.FilePath.StartsWith("corelib/", StringComparison.Ordinal))
        {
            return LowerNativeMathCall(call);
        }

        if (target.Name == "IsNaN" && target.Parameters.Length == 1 && call.Instance == null
            && owner.SpecialType is SpecialType.System_Single or SpecialType.System_Double)
        {
            var value = LowerExpr(call.Arguments[0].Value);
            return new BoundBinary
            {
                Op = OperatorKind.BangEquals,
                Kind = owner.SpecialType == SpecialType.System_Double ? BinKind.DoubleCmp : BinKind.FloatCmp,
                Type = _bool,
                Left = value,
                Right = value
            };
        }

        if (owner.SpecialType == SpecialType.System_Decimal && call.Instance == null)
        {
            return LowerDecimalMemberCall(call);
        }

        if (call.Instance != null)
        {
            return null;
        }

        if (target.Name == "Parse" && target.Parameters.Length == 1)
        {
            var helper = owner.SpecialType switch
            {
                SpecialType.System_SByte => "ParseSByte",
                SpecialType.System_Byte => "ParseByte",
                SpecialType.System_Int16 => "ParseInt16",
                SpecialType.System_UInt16 => "ParseUInt16",
                SpecialType.System_Int32 => "ParseInt32",
                SpecialType.System_UInt32 => "ParseUInt32",
                SpecialType.System_Int64 => "ParseInt64",
                SpecialType.System_UInt64 => "ParseUInt64",
                SpecialType.System_Boolean => "ParseBoolean",
                SpecialType.System_Single => "ParseSingle",
                SpecialType.System_Double => "ParseDouble",
                _ => null
            };
            if (helper != null)
            {
                return CallPrimitiveParse(helper, call);
            }
        }

        if (target.Name == "TryParse" && target.Parameters.Length == 2
            && owner.SpecialType is SpecialType.System_Boolean or SpecialType.System_Single or SpecialType.System_Double)
        {
            var helper = owner.SpecialType switch
            {
                SpecialType.System_Boolean => "TryParseBoolean",
                SpecialType.System_Single => "TryParseSingle",
                _ => "TryParseDouble"
            };
            return CallPrimitiveParse(helper, call);
        }

        return null;
    }

    private BoundExpr? LowerDecimalMemberCall(IInvocationOperation call)
    {
        var target = call.TargetMethod;
        if (target.Name == "Parse" && target.Parameters.Length == 1)
        {
            return CallPrimitiveParse("ParseDecimal", call);
        }

        if (target.Name == "TryParse" && target.Parameters.Length == 2)
        {
            return CallPrimitiveParse("TryParseDecimal", call);
        }

        if (target.Name is "Round" or "Truncate" or "Floor" or "Ceiling")
        {
            var arguments = new List<BoundExpr>();
            foreach (var argument in call.Arguments)
            {
                arguments.Add(LowerExpr(argument.Value));
            }

            var name = target.Name switch
            {
                "Truncate" => "Math_DecimalTruncate",
                "Floor" => "Math_DecimalFloor",
                "Ceiling" => "Math_DecimalCeiling",
                _ when arguments.Count == 1 => "Math_DecimalRound0",
                _ when arguments.Count == 2 && target.Parameters[1].Type.SpecialType == SpecialType.System_Int32
                    => "Math_DecimalRound1",
                _ when arguments.Count == 2 => "Math_DecimalRoundMode",
                _ => "Math_DecimalRound"
            };
            return new BoundNativeIoCall { Name = name, Arguments = arguments, Type = GetDecimalType() };
        }

        return null;
    }

    private BoundExpr LowerNativeMathCall(IInvocationOperation call)
    {
        var arguments = new List<BoundExpr>();
        foreach (var argument in call.Arguments)
        {
            if (argument.Parameter?.RefKind is RoslynRefKind.Out or RoslynRefKind.Ref)
            {
                var lvalue = LValue(argument.Value);
                arguments.Add(new BoundByRefArg { Lvalue = lvalue, Kind = ArcSharp.Syntax.RefKind.Out, Type = lvalue.Type });
            }
            else
            {
                arguments.Add(LowerExpr(argument.Value));
            }
        }

        return new BoundNativeIoCall
        {
            Name = "Math_" + call.TargetMethod.Name,
            Arguments = arguments,
            Type = MapType(call.TargetMethod.ReturnType)
        };
    }

    private BoundExpr CallPrimitiveParse(string name, IInvocationOperation call)
    {
        var helper = _compilation.GetTypeByMetadataName("System.PrimitiveParse")
            ?.GetMembers(name).OfType<IMethodSymbol>().FirstOrDefault();
        if (helper == null)
        {
            Report(call.Syntax, $"'{call.TargetMethod.ContainingType.Name}.{call.TargetMethod.Name}' is not supported",
                DiagnosticCatalog.UnsupportedConstructId);
            return ErrorExpr();
        }

        var method = MapMethod(helper, call.Syntax.GetLocation());
        if (method == null)
        {
            Report(call.Syntax, $"PrimitiveParse has no method '{name}'", "ARC2002");
            return ErrorExpr();
        }

        var arguments = new List<BoundExpr>();
        foreach (var argument in call.Arguments)
        {
            if (argument.Parameter?.RefKind is RoslynRefKind.Out or RoslynRefKind.Ref)
            {
                var lvalue = LValue(argument.Value);
                arguments.Add(new BoundByRefArg { Lvalue = lvalue, Kind = ArcSharp.Syntax.RefKind.Out, Type = lvalue.Type });
            }
            else
            {
                arguments.Add(LowerExpr(argument.Value));
            }
        }

        return BindMemberCall(null, method, arguments);
    }
}
