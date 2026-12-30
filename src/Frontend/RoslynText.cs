using ArcSharp.Binding;
using ArcSharp.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace ArcSharp.Frontend;

sealed partial class RoslynLowering
{
    private BoundExpr? LowerTextCall(IInvocationOperation call)
    {
        var target = call.TargetMethod;
        var owner = target.ContainingType;
        if (owner.ToDisplayString() == "System.Text.NativeText"
            && call.Syntax.SyntaxTree.FilePath.StartsWith("corelib/", StringComparison.Ordinal))
        {
            var op = target.Name switch
            {
                "CheckedLength" => StringOp.CheckedLength,
                "CopyToChars" => StringOp.CopyToChars,
                "FromChars" => StringOp.FromChars,
                _ => throw new InvalidOperationException($"Unknown NativeText call {target.Name}")
            };
            return StringOperation(op, MapType(target.ReturnType), null,
                call.Arguments.Select(argument => LowerExpr(argument.Value)).ToList());
        }

        if (owner.SpecialType == SpecialType.System_Char && call.Instance == null)
        {
            return LowerCharCall(call);
        }

        if (owner.SpecialType != SpecialType.System_String)
        {
            return null;
        }

        var helper = StringHelperName(target);
        return helper == null ? null : CallCorelibHelper("System.StringOps", helper, call, includeReceiver: call.Instance != null);
    }

    private BoundExpr? LowerCharCall(IInvocationOperation call)
    {
        var name = call.TargetMethod.Name;
        if (name is not ("IsLetter" or "IsDigit" or "IsNumber" or "IsWhiteSpace" or "IsUpper" or "IsLower"
            or "IsPunctuation" or "IsControl" or "IsLetterOrDigit" or "IsSeparator" or "IsSymbol"
            or "ToUpperInvariant" or "ToLowerInvariant"))
        {
            return null;
        }

        return CallCorelibHelper("System.CharOps", name, call, includeReceiver: false);
    }

    private static string? StringHelperName(IMethodSymbol method)
    {
        var parameters = method.Parameters;
        return method.Name switch
        {
            "Split" when parameters.Length == 1 && parameters[0].Type.SpecialType == SpecialType.System_Char
                => "SplitChar",
            "Split" when parameters.Length == 2 && parameters[0].Type.SpecialType == SpecialType.System_Char
                => "SplitCharOptions",
            "Split" when parameters.Length == 1 && IsCharArray(parameters[0].Type)
                => "SplitChars",
            "Split" when parameters.Length == 2 && IsCharArray(parameters[0].Type)
                => "SplitChars",
            "Split" when parameters.Length == 1 && parameters[0].Type.SpecialType == SpecialType.System_String
                => "SplitString",
            "Split" when parameters.Length == 2 && parameters[0].Type.SpecialType == SpecialType.System_String
                => "SplitString",
            "Split" when parameters.Length == 2 && IsStringArray(parameters[0].Type)
                => "SplitStrings",
            "Join" when parameters.Length == 2 => "JoinArray",
            "Join" when parameters.Length == 4 => "JoinArray",
            "Trim" when parameters.Length == 0 => null,
            "Trim" when parameters.Length == 1 => "TrimChars",
            "TrimStart" when parameters.Length == 0 => "TrimStart",
            "TrimStart" => "TrimStartChars",
            "TrimEnd" when parameters.Length == 0 => "TrimEnd",
            "TrimEnd" => "TrimEndChars",
            "ToUpperInvariant" => "ToUpperInvariant",
            "ToLowerInvariant" => "ToLowerInvariant",
            "PadLeft" when parameters.Length == 1 => "PadLeft",
            "PadLeft" => "PadLeftChar",
            "PadRight" when parameters.Length == 1 => "PadRight",
            "PadRight" => "PadRightChar",
            "Insert" => "Insert",
            "Remove" when parameters.Length == 1 => "Remove",
            "Remove" => "RemoveCount",
            "LastIndexOf" when parameters.Length == 1 && parameters[0].Type.SpecialType == SpecialType.System_Char
                => "LastIndexOfChar",
            "LastIndexOf" when parameters.Length == 1 => "LastIndexOfString",
            "ToCharArray" when parameters.Length == 0 => "ToCharArray",
            "ToCharArray" => "ToCharArray",
            _ => null
        };
    }

    private static bool IsCharArray(ITypeSymbol type) =>
        type is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Char };

    private static bool IsStringArray(ITypeSymbol type) =>
        type is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_String };

    private BoundExpr CallCorelibHelper(string typeName, string name, IInvocationOperation call, bool includeReceiver)
    {
        var helper = _compilation.GetTypeByMetadataName(typeName)
            ?.GetMembers(name).OfType<IMethodSymbol>().FirstOrDefault(method =>
                method.Parameters.Length == call.Arguments.Length + (includeReceiver ? 1 : 0));
        if (helper == null)
        {
            Report(call.Syntax, $"'{call.TargetMethod.ContainingType.Name}.{call.TargetMethod.Name}' is not supported",
                DiagnosticCatalog.UnsupportedConstructId);
            return ErrorExpr();
        }

        if (helper.IsGenericMethod)
        {
            helper = helper.Construct(call.TargetMethod.TypeArguments.ToArray());
        }

        var method = MapMethod(helper, call.Syntax.GetLocation());
        if (method == null)
        {
            Report(call.Syntax, $"{typeName} has no method '{name}'", "ARC2002");
            return ErrorExpr();
        }

        var arguments = new List<BoundExpr>();
        if (includeReceiver)
        {
            arguments.Add(call.Instance == null ? SourceReceiver() : LowerExpr(call.Instance));
        }

        for (var i = 0; i < call.Arguments.Length; i++)
        {
            var argument = call.Arguments[i];
            var parameter = helper.Parameters[i + (includeReceiver ? 1 : 0)];
            if (parameter.RefKind != Microsoft.CodeAnalysis.RefKind.None)
            {
                var lvalue = LValue(argument.Value);
                arguments.Add(new BoundByRefArg
                {
                    Lvalue = lvalue,
                    Kind = MapRef(parameter.RefKind),
                    Type = lvalue.Type
                });
                continue;
            }

            arguments.Add(argument is { ArgumentKind: ArgumentKind.ParamArray, Value: IArrayCreationOperation array }
                ? LowerArray(array, isParams: true)
                : LowerExpr(argument.Value));
        }

        return BindMemberCall(null, method, arguments);
    }

    private BoundExpr? LowerArrayCall(IInvocationOperation call)
    {
        if (call.TargetMethod.ContainingType.SpecialType != SpecialType.System_Array || call.Instance != null)
        {
            return null;
        }

        var name = call.TargetMethod.Name;
        if (name is not ("Empty" or "Copy" or "Clear" or "Reverse" or "IndexOf" or "Sort" or "Resize"))
        {
            return null;
        }

        if (name == "Sort" && call.Arguments.Length == 2)
        {
            name = "SortObject";
        }

        return CallCorelibHelper("System.ArrayOps", name, call, includeReceiver: false);
    }

    private BoundExpr? LowerLinqTypeOperator(IInvocationOperation call)
    {
        var target = call.TargetMethod;
        if (target.Name is not ("Cast" or "OfType")
            || target.ContainingType.Name != "Enumerable"
            || target.ContainingNamespace?.ToDisplayString() != "System.Linq"
            || target.TypeArguments.Length != 1)
        {
            return null;
        }

        var result = target.TypeArguments[0];
        if (result.TypeKind == Microsoft.CodeAnalysis.TypeKind.Class
            && result.SpecialType is not (SpecialType.System_String or SpecialType.System_Object))
        {
            return null;
        }

        Report(call.Syntax, $"'{target.Name}<{result.ToDisplayString()}>' requires a class element type",
            DiagnosticCatalog.UnsupportedConstructId);
        return ErrorExpr();
    }
}
