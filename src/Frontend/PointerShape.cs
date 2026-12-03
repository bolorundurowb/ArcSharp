using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace ArcSharp.Frontend;

internal enum PointerSource { Stack, FixedAddress, FixedArray }

internal static class PointerShape
{
    internal static PointerSource? Source(VariableDeclaratorSyntax variable, SemanticModel model)
    {
        if (model.GetDeclaredSymbol(variable) is not ILocalSymbol { Type: IPointerTypeSymbol pointer } symbol
            || symbol.ContainingSymbol is not IMethodSymbol { IsAsync: false }
            || !IsPointerElement(pointer.PointedAtType)
            || variable.Initializer?.Value is not { } expression)
        {
            return null;
        }

        if (variable.Parent?.Parent is FixedStatementSyntax)
        {
            if (expression is PrefixUnaryExpressionSyntax prefix && prefix.IsKind(SyntaxKind.AddressOfExpression)
                && model.GetOperation(prefix.Operand) is IFieldReferenceOperation { Field.IsFixedSizeBuffer: false }
                    or IArrayElementReferenceOperation { ArrayReference.Type: IArrayTypeSymbol { IsSZArray: true } })
            {
                return PointerSource.FixedAddress;
            }

            return model.GetOperation(expression) is { Type: IArrayTypeSymbol { IsSZArray: true } array }
                && SymbolEqualityComparer.Default.Equals(array.ElementType, pointer.PointedAtType)
                ? PointerSource.FixedArray
                : null;
        }

        if (variable.Parent?.Parent is not LocalDeclarationStatementSyntax { Parent: BlockSyntax }
            || model.GetOperation(expression) is not IAddressOfOperation address)
        {
            return null;
        }

        return address.Reference switch
        {
            IParameterReferenceOperation { Parameter.RefKind: RefKind.None } => PointerSource.Stack,
            ILocalReferenceOperation { Local.RefKind: RefKind.None } local
                when model.AnalyzeDataFlow(expression)?.DefinitelyAssignedOnEntry.Any(
                    assigned => SymbolEqualityComparer.Default.Equals(assigned, local.Local)) == true => PointerSource.Stack,
            _ => null
        };
    }

    internal static bool IsSupportedUse(IdentifierNameSyntax identifier, ILocalSymbol local, SemanticModel model)
    {
        if (local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not VariableDeclaratorSyntax variable
            || !SymbolEqualityComparer.Default.Equals(local.ContainingSymbol, model.GetEnclosingSymbol(identifier.SpanStart))
            || Source(variable, model) is not { } source)
        {
            return false;
        }

        var receiver = OutermostParentheses(identifier);
        ExpressionSyntax access;
        switch (receiver.Parent)
        {
            case PrefixUnaryExpressionSyntax dereference when dereference.IsKind(SyntaxKind.PointerIndirectionExpression):
                access = dereference;
                break;
            case ElementAccessExpressionSyntax element when element.Expression == receiver
                && source == PointerSource.FixedArray && element.ArgumentList.Arguments.Count == 1
                && IsOffset(element.ArgumentList.Arguments[0].Expression, model):
                access = element;
                break;
            case BinaryExpressionSyntax arithmetic when arithmetic.Left == receiver
                && source == PointerSource.FixedArray
                && (arithmetic.IsKind(SyntaxKind.AddExpression) || arithmetic.IsKind(SyntaxKind.SubtractExpression))
                && IsOffset(arithmetic.Right, model)
                && OutermostParentheses(arithmetic).Parent is PrefixUnaryExpressionSyntax offsetDereference
                && offsetDereference.IsKind(SyntaxKind.PointerIndirectionExpression):
                access = offsetDereference;
                break;
            default:
                return false;
        }

        return model.GetOperation(access) is not { } operation || !UsesManagedAddress(operation);
    }

    private static ExpressionSyntax OutermostParentheses(ExpressionSyntax expression)
    {
        while (expression.Parent is ParenthesizedExpressionSyntax parentheses)
        {
            expression = parentheses;
        }

        return expression;
    }

    internal static bool IsOffset(ExpressionSyntax expression, SemanticModel model) =>
        model.GetTypeInfo(expression).Type?.SpecialType == SpecialType.System_Int32;

    internal static ExpressionSyntax WithoutParentheses(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parentheses)
        {
            expression = parentheses.Expression;
        }

        return expression;
    }

    internal static bool UsesManagedAddress(IOperation operation)
    {
        var syntax = operation.Syntax;
        while (syntax.Parent is ParenthesizedExpressionSyntax parentheses)
        {
            syntax = parentheses;
        }

        return syntax.Parent is RefExpressionSyntax
            || syntax.Parent is ArgumentSyntax argument && argument.RefKindKeyword.RawKind != 0
            || operation.Parent is IArgumentOperation
            {
                Parameter.RefKind: not RefKind.None,
                InConversion.IsIdentity: true
            };
    }

    internal static bool IsPointerElement(ITypeSymbol type) => type.SpecialType is
        SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16
        or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64
        or SpecialType.System_Single or SpecialType.System_Double;
}
