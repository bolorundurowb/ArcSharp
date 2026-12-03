using ArcSharp.Binding;
using ArcSharp.Lexing;
using ArcSharp.Syntax;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace ArcSharp.Frontend;

sealed partial class RoslynLowering
{
    private sealed record ScopedPointer(LocalSymbol Storage, TypeSymbol Element, IMethodSymbol Method, bool IsArray);

    private readonly Dictionary<ILocalSymbol, ScopedPointer> _scopedPointers = new(SymbolEqualityComparer.Default);

    private BoundStmt LowerStackPointer(IVariableDeclaratorOperation operation)
    {
        if (CurrentAsync != null || _currentMethod == _iterator?.Step
            || operation.Syntax is not VariableDeclaratorSyntax variable
            || PointerShape.Source(variable, _compilation.GetSemanticModel(variable.SyntaxTree)) != PointerSource.Stack
            || operation.Initializer?.Value is not IAddressOfOperation address)
        {
            return UnsupportedStmt(operation);
        }

        var target = LowerExpr(address.Reference);
        return target is BoundLocal { Symbol.ManagedOwner: null } or BoundParam { ByRef: false }
            ? DeclarePointer(operation.Symbol, target, isArray: false)
            : UnsupportedStmt(operation);
    }

    private BoundStmt LowerFixed(IOperation operation, FixedStatementSyntax statement)
    {
        if (CurrentAsync != null || _currentMethod == _iterator?.Step)
        {
            return UnsupportedStmt(operation);
        }

        // Roslyn 4.8 exposes the fixed statement as an operation without a public
        // interface. Its declarators and body still bind through the semantic model.
        var model = _compilation.GetSemanticModel(statement.SyntaxTree);
        var declarations = new List<BoundLocalDecl>();
        var symbols = new List<ILocalSymbol>();
        foreach (var variable in statement.Declaration.Variables)
        {
            var source = PointerShape.Source(variable, model);
            if (source == null || model.GetDeclaredSymbol(variable) is not ILocalSymbol symbol
                || variable.Initializer?.Value is not { } expression)
            {
                return UnsupportedStmt(operation);
            }

            BoundLocalDecl declaration;
            if (source == PointerSource.FixedAddress && expression is PrefixUnaryExpressionSyntax prefix
                && model.GetOperation(prefix.Operand) is { } operand)
            {
                var target = LowerExpr(operand);
                if (target is not (BoundIndex or BoundFieldAccess))
                {
                    return UnsupportedStmt(operation);
                }

                RequirePointerBounds(target);
                declaration = DeclarePointer(symbol, target, isArray: false);
            }
            else if (source == PointerSource.FixedArray && model.GetOperation(expression) is { } arrayOperation)
            {
                var array = LowerExpr(arrayOperation);
                if (array.Type.ElementType == null)
                {
                    return UnsupportedStmt(operation);
                }

                declaration = DeclarePointer(symbol, array, isArray: true);
            }
            else
            {
                return UnsupportedStmt(operation);
            }

            declarations.Add(declaration);
            symbols.Add(symbol);
        }

        if (model.GetOperation(statement.Statement) is not { } bodyOperation)
        {
            return UnsupportedStmt(operation);
        }

        var body = new BoundBlock { Statements = [LowerStmt(bodyOperation)] };
        for (var i = declarations.Count - 1; i >= 0; i--)
        {
            var declaration = declarations[i];
            var owner = declaration.Symbol.ManagedOwner ?? declaration.Symbol;
            body = new BoundBlock { Statements = [declaration, ReleaseScopedLocal(owner, body)] };
            _scopedPointers.Remove(symbols[i]);
        }

        return body;
    }

    private static void RequirePointerBounds(BoundExpr address)
    {
        while (address is BoundFieldAccess { Receiver: { Type.Kind: ArcSharp.Binding.TypeKind.Struct } receiver })
        {
            address = receiver;
        }

        if (address is BoundIndex index)
        {
            index.RequiresBoundsCheck = true;
        }
    }

    private BoundLocalDecl DeclarePointer(ILocalSymbol symbol, BoundExpr target, bool isArray)
    {
        var storage = new LocalSymbol { Id = _localId++, Name = symbol.Name, Type = target.Type };
        _methodLocals.Add(storage);
        if (!isArray)
        {
            var owner = new LocalSymbol { Id = _localId++, Name = "#pointer_owner", Type = _object };
            storage.ManagedOwner = owner;
            _methodLocals.Add(owner);
        }

        _scopedPointers.Add(symbol, new ScopedPointer(storage, isArray ? target.Type.ElementType! : target.Type,
            (IMethodSymbol)symbol.ContainingSymbol, isArray));
        return new BoundLocalDecl { Symbol = storage, Initializer = target };
    }

    private BoundExpr LowerPointerAccess(IOperation operation, ExpressionSyntax address)
    {
        address = PointerShape.WithoutParentheses(address);
        if (address is BinaryExpressionSyntax arithmetic
            && (arithmetic.IsKind(SyntaxKind.AddExpression) || arithmetic.IsKind(SyntaxKind.SubtractExpression)))
        {
            return LowerPointerTarget(operation, arithmetic.Left, arithmetic.Right, arithmetic.IsKind(SyntaxKind.SubtractExpression));
        }

        return LowerPointerTarget(operation, address, null);
    }

    private BoundExpr LowerPointerElement(IOperation operation, ElementAccessExpressionSyntax element) =>
        element.ArgumentList.Arguments is [var index]
            ? LowerPointerTarget(operation, element.Expression, index.Expression)
            : UnsupportedExpr(operation);

    private BoundExpr LowerPointerTarget(IOperation operation, ExpressionSyntax receiver,
        ExpressionSyntax? offset, bool subtract = false)
    {
        var model = _compilation.GetSemanticModel(receiver.SyntaxTree);
        if (PointerShape.UsesManagedAddress(operation)
            || model.GetSymbolInfo(PointerShape.WithoutParentheses(receiver)).Symbol is not ILocalSymbol symbol
            || !_scopedPointers.TryGetValue(symbol, out var pointer)
            || !SymbolEqualityComparer.Default.Equals(model.GetEnclosingSymbol(receiver.SpanStart), pointer.Method))
        {
            return UnsupportedExpr(operation);
        }

        var storage = new BoundLocal { Symbol = pointer.Storage, Type = pointer.Storage.Type };
        if (!pointer.IsArray)
        {
            return offset == null ? storage : UnsupportedExpr(operation);
        }

        BoundExpr index = new BoundLiteral { Type = _int, LitKind = LiteralKind.Int };
        if (offset != null)
        {
            if (!PointerShape.IsOffset(offset, model) || model.GetOperation(offset) is not { } displacement)
            {
                return UnsupportedExpr(operation);
            }

            index = LowerExpr(displacement);
            if (subtract)
            {
                index = new BoundBinary
                {
                    Kind = BinKind.LongArith,
                    Op = TokenKind.Minus,
                    Type = _long,
                    Left = new BoundLiteral { Type = _long, LitKind = LiteralKind.Long },
                    Right = new BoundConversion { Type = _long, Operand = index }
                };
            }
        }

        return new BoundIndex
        {
            Receiver = storage, Index = index, Type = pointer.Element, RequiresBoundsCheck = true
        };
    }

    private bool IsPointerAccess(ElementAccessExpressionSyntax expression) =>
        _compilation.GetSemanticModel(expression.SyntaxTree).GetTypeInfo(expression.Expression).Type is IPointerTypeSymbol;
}
