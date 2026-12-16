using ArcSharp.Diagnostics;
using RoslynKind = Microsoft.CodeAnalysis.TypeKind;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace ArcSharp.Frontend;

sealed partial class RoslynLowering
{
    public void CopyRoslynDiagnostics()
    {
        foreach (var diagnostic in _compilation.GetDiagnostics())
        {
            if (diagnostic.Severity is Microsoft.CodeAnalysis.DiagnosticSeverity.Hidden or Microsoft.CodeAnalysis.DiagnosticSeverity.Info || diagnostic.IsSuppressed)
            {
                continue;
            }

            var severity = diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Warning
                ? ArcSharp.Diagnostics.DiagnosticSeverity.Warning
                : ArcSharp.Diagnostics.DiagnosticSeverity.Error;
            var message = diagnostic.GetMessage();
            if (diagnostic.Id is "CS0101" or "CS0102" or "CS0260" && _origins.Count > 0)
            {
                message += OtherDeclarations(diagnostic.Location);
            }

            Report(diagnostic.Location, message, diagnostic.Id, severity);
        }
    }

    private string OtherDeclarations(Location location)
    {
        if (location.SourceTree is not { } tree ||
            tree.GetRoot().FindToken(location.SourceSpan.Start).Parent is not MemberDeclarationSyntax declaration ||
            _compilation.GetSemanticModel(tree).GetDeclaredSymbol(declaration) is not INamedTypeSymbol type)
        {
            return "";
        }

        var others = type.ContainingSymbol is INamespaceOrTypeSymbol scope
            ? scope.GetTypeMembers(type.Name, type.Arity).SelectMany(t => t.Locations)
            : [];
        var owners = others.Where(l => l.IsInSource && !l.Equals(location))
            .Select(l => l.SourceTree).OfType<SyntaxTree>()
            .Select(other => _origins.TryGetValue(other, out var label)
                ? $"{other.FilePath} ({label})"
                : other.FilePath)
            .Distinct().ToArray();
        return owners.Length == 0 ? "" : $". Also declared in {string.Join(", ", owners)}";
    }

    public bool CheckLibraryNamespaces()
    {
        var valid = true;
        foreach (var tree in _origins.Keys)
        {
            var model = _compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                if (node is not (BaseTypeDeclarationSyntax or DelegateDeclarationSyntax) ||
                    model.GetDeclaredSymbol(node) is not INamedTypeSymbol type)
                {
                    continue;
                }

                // Inspect this declaration even when another part of the type belongs to the application.
                var ns = type.ContainingNamespace;
                while (ns.ContainingNamespace is { IsGlobalNamespace: false } parent)
                {
                    ns = parent;
                }

                if (ns.Name == "System")
                {
                    var identifier = node is BaseTypeDeclarationSyntax declaration
                        ? declaration.Identifier
                        : ((DelegateDeclarationSyntax)node).Identifier;
                    Report(identifier.GetLocation(),
                        $"library type '{type.ToDisplayString()}' uses a reserved namespace. Move it outside System and System.*",
                        "ARC2018");
                    valid = false;
                }
            }
        }

        return valid;
    }

    public void ReportUnsupportedSyntax()
    {
        foreach (var tree in _compilation.SyntaxTrees)
        {
            var model = _compilation.GetSemanticModel(tree);
            new SyntaxRules(this, model).Visit(tree.GetRoot());
        }
    }

    public void ReportLifetimeRules()
    {
        foreach (var tree in _compilation.SyntaxTrees)
        {
            var model = _compilation.GetSemanticModel(tree);
            new LifetimeRules(this, model).Visit(tree.GetRoot());
        }
    }

    // A finaliser runs while the object's strong count is zero, so a store of
    // 'this' that outlives the finaliser would resurrect it. Only a store the
    // compiler can see is rejected here; a store hidden behind a call is
    // caught by the runtime check that aborts when the count is above zero.
    public void ReportFinaliserRules()
    {
        foreach (var tree in _compilation.SyntaxTrees)
        {
            var model = _compilation.GetSemanticModel(tree);
            foreach (var destructor in tree.GetRoot().DescendantNodes().OfType<DestructorDeclarationSyntax>())
            {
                if (model.GetOperation(destructor) is { } body)
                {
                    ReportResurrection(body);
                }
            }
        }
    }

    private void ReportResurrection(IOperation body)
    {
        var aliases = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
        bool changed;
        do
        {
            changed = false;
            foreach (var operation in body.DescendantsAndSelf())
            {
                switch (operation)
                {
                    case IVariableDeclaratorOperation { Initializer: { } initialiser } declarator
                        when IsThisDerived(initialiser.Value, aliases):
                        changed |= aliases.Add(declarator.Symbol);
                        break;
                    case ISimpleAssignmentOperation { Target: ILocalReferenceOperation local } assignment
                        when IsThisDerived(assignment.Value, aliases):
                        changed |= aliases.Add(local.Local);
                        break;
                }
            }
        }
        while (changed);

        foreach (var operation in body.DescendantsAndSelf())
        {
            if (operation is ISimpleAssignmentOperation
                {
                    Target: IFieldReferenceOperation or IPropertyReferenceOperation or IArrayElementReferenceOperation
                } assignment
                && IsThisDerived(assignment.Value, aliases))
            {
                Report(assignment.Syntax,
                    "a finaliser must not store 'this' in a field, property, or array element: an object cannot be resurrected",
                    "ARC2016");
            }
        }
    }

    // 'this', a conversion of it, or a local that was assigned one of those.
    private static bool IsThisDerived(IOperation value, HashSet<ILocalSymbol> aliases)
    {
        while (value is IConversionOperation conversion)
        {
            value = conversion.Operand;
        }

        return value switch
        {
            IInstanceReferenceOperation => true,
            ILocalReferenceOperation local => aliases.Contains(local.Local),
            _ => false
        };
    }

    private sealed class SyntaxRules : CSharpSyntaxWalker
    {
        private readonly RoslynLowering _lowering;
        private readonly SemanticModel _model;

        public SyntaxRules(RoslynLowering lowering, SemanticModel model)
        {
            _lowering = lowering;
            _model = model;
        }

        public override void Visit(SyntaxNode? node)
        {
            if (node == null)
            {
                return;
            }

            switch (node.Kind())
            {
                case SyntaxKind.ForEachVariableStatement:
                    Reject(node, "deconstructing 'foreach' is not supported");
                    break;
                case SyntaxKind.ThrowExpression:
                    Reject(node, "throw expressions are not supported: use a 'throw' statement");
                    break;
                case SyntaxKind.CatchFilterClause:
                    Reject(node, "exception filters are not supported");
                    break;
                case SyntaxKind.LockStatement:
                    Reject(node, "'lock' is not supported");
                    break;
                case SyntaxKind.AnonymousMethodExpression:
                    Reject(node, "anonymous methods are not supported");
                    break;
                case SyntaxKind.LocalFunctionStatement when node is LocalFunctionStatementSyntax function
                    && (function.Modifiers.Any(SyntaxKind.AsyncKeyword) || function.Modifiers.Any(SyntaxKind.ExternKeyword)):
                    Reject(node, "async and extern local functions are not supported");
                    break;
                case SyntaxKind.ArrowExpressionClause when node.Parent is not
                    (MethodDeclarationSyntax or ConstructorDeclarationSyntax or OperatorDeclarationSyntax
                        or ConversionOperatorDeclarationSyntax or PropertyDeclarationSyntax or IndexerDeclarationSyntax
                        or AccessorDeclarationSyntax or LocalFunctionStatementSyntax):
                    Reject(node, "this expression-bodied member is not supported");
                    break;
                case SyntaxKind.RecordStructDeclaration:
                    Reject(node, "record structs are not supported: declare a record class");
                    break;
                case SyntaxKind.RecordDeclaration when node is RecordDeclarationSyntax { TypeParameterList: not null }:
                    Reject(node, "generic records are not supported");
                    break;
            }

            base.Visit(node);
        }

        public override void VisitEventDeclaration(EventDeclarationSyntax node)
        {
            Reject(node, UnsupportedEvent);
            base.VisitEventDeclaration(node);
        }

        public override void VisitEventFieldDeclaration(EventFieldDeclarationSyntax node)
        {
            if (node.Declaration.Variables.Any(variable =>
                _model.GetDeclaredSymbol(variable) is IEventSymbol symbol && !HasEventStorage(symbol)))
            {
                Reject(node, UnsupportedEvent);
            }

            base.VisitEventFieldDeclaration(node);
        }

        public override void VisitMethodDeclaration(MethodDeclarationSyntax node)
        {
            if (node.ReturnType is RefTypeSyntax)
            {
                if (_model.GetDeclaredSymbol(node) is not IMethodSymbol method || !CanReturnManagedReference(method))
                {
                    Reject(node, "this member cannot return a managed reference");
                }
                else
                {
                    foreach (var expression in node.DescendantNodes(child =>
                            child is not (LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax))
                        .OfType<RefExpressionSyntax>()
                        .Where(expression => expression.Parent is ReturnStatementSyntax
                            || expression.Parent == node.ExpressionBody))
                    {
                        var target = expression.Expression;
                        while (target is ParenthesizedExpressionSyntax parenthesised)
                        {
                            target = parenthesised.Expression;
                        }

                        if (!IsManagedAddress(_model.GetOperation(target)))
                        {
                            Reject(expression, "this ref return requires an unsupported managed address");
                        }
                    }
                }
            }

            base.VisitMethodDeclaration(node);
        }

        public override void VisitStructDeclaration(StructDeclarationSyntax node)
        {
            if (_model.GetDeclaredSymbol(node) is INamedTypeSymbol symbol && ContainsItself(symbol))
            {
                _lowering.Report(node, $"struct '{symbol.Name}' contains itself", DiagnosticCatalog.UnsupportedConstructId);
            }

            base.VisitStructDeclaration(node);
        }

        public override void VisitLocalDeclarationStatement(LocalDeclarationStatementSyntax node)
        {
            if (node.Declaration.Type is RefTypeSyntax
                && (node.Parent is not BlockSyntax
                    || _model.GetOperation(node) is not IVariableDeclarationGroupOperation group
                    || ManagedAlias(group) == null))
            {
                Reject(node, "this ref local requires an unsupported managed address");
            }

            base.VisitLocalDeclarationStatement(node);
        }

        public override void VisitAttribute(AttributeSyntax node)
        {
            var isAsyncBuilder = node.SyntaxTree.FilePath == "corelib/Tasks.cs" && node.Name.ToString() == "AsyncMethodBuilder";
            var isUnmanagedExport = _model.GetTypeInfo(node).Type is INamedTypeSymbol { Name: "UnmanagedCallersOnlyAttribute" } attrType
                && attrType.ContainingNamespace.ToDisplayString() == "System.Runtime.InteropServices";
            if (!isAsyncBuilder && !isUnmanagedExport)
            {
                Reject(node, "attributes are not supported");
            }

            base.VisitAttribute(node);
        }

        public override void VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
        {
            if (_model.GetTypeInfo(node).Type is INamedTypeSymbol { IsAbstract: true, TypeKind: RoslynKind.Class })
            {
                _lowering.Report(node, $"cannot instantiate abstract class '{node.Type}'", "ARC2012");
            }

            base.VisitObjectCreationExpression(node);
        }

        public override void VisitUsingStatement(UsingStatementSyntax node)
        {
            var type = ResourceType(node);
            if (node.AwaitKeyword.RawKind == 0 && type != null && type.TypeKind != RoslynKind.Error && !HasDispose(type))
            {
                _lowering.Report(node, $"type '{type.Name}' used in 'using' has no parameterless 'void Dispose()' method", "ARC2011");
            }

            base.VisitUsingStatement(node);
        }

        private ITypeSymbol? ResourceType(UsingStatementSyntax node)
        {
            if (node.Expression != null)
            {
                return _model.GetTypeInfo(node.Expression).Type;
            }

            var variable = node.Declaration?.Variables.FirstOrDefault();
            return variable == null ? null : (_model.GetDeclaredSymbol(variable) as ILocalSymbol)?.Type;
        }

        private static bool HasDispose(ITypeSymbol type)
        {
            if (type.TypeKind == RoslynKind.Interface)
            {
                return type.GetMembers("Dispose").OfType<IMethodSymbol>()
                    .Concat(type.AllInterfaces.SelectMany(parent => parent.GetMembers("Dispose").OfType<IMethodSymbol>()))
                    .Any(method => method.Parameters.Length == 0 && method.ReturnsVoid);
            }

            for (var current = type; current != null; current = current.BaseType)
            {
                if (current.GetMembers("Dispose").OfType<IMethodSymbol>().Any(method =>
                        method.Parameters.Length == 0 && method.ReturnsVoid && !method.IsStatic))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsItself(INamedTypeSymbol symbol)
        {
            var seen = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
            return FieldContains(symbol, symbol, seen);
        }

        private static bool FieldContains(INamedTypeSymbol self, ITypeSymbol type, HashSet<ITypeSymbol> seen)
        {
            if (!seen.Add(type))
            {
                return false;
            }

            foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
            {
                if (field.IsStatic || field.RefKind != Microsoft.CodeAnalysis.RefKind.None)
                {
                    continue;
                }

                if (SymbolEqualityComparer.Default.Equals(field.Type, self))
                {
                    return true;
                }

                if (field.Type is INamedTypeSymbol { TypeKind: RoslynKind.Struct } nested && FieldContains(self, nested, seen))
                {
                    return true;
                }
            }

            return false;
        }

        private void Reject(SyntaxNode node, string message) =>
            _lowering.Report(node, message, DiagnosticCatalog.UnsupportedConstructId);
    }

    private sealed class LifetimeRules : CSharpSyntaxWalker
    {
        private readonly RoslynLowering _lowering;
        private readonly SemanticModel _model;

        public LifetimeRules(RoslynLowering lowering, SemanticModel model)
        {
            _lowering = lowering;
            _model = model;
        }

        public override void VisitArgument(ArgumentSyntax node)
        {
            var kind = node.RefKindKeyword.Kind();
            if (kind is SyntaxKind.RefKeyword or SyntaxKind.OutKeyword
                && IsReadOnlyIn(node.Expression))
            {
                _lowering.Report(node, ReadOnlyMessage(node.Expression), "ARC2015");
            }

            base.VisitArgument(node);
        }

        public override void VisitAssignmentExpression(AssignmentExpressionSyntax node)
        {
            if (IsReadOnlyIn(node.Left))
            {
                _lowering.Report(node, ReadOnlyMessage(node.Left), "ARC2015");
            }

            base.VisitAssignmentExpression(node);
        }

        public override void VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            if (node.Expression is MemberAccessExpressionSyntax access
                && ReceiverIsStruct(access.Expression)
                && IsReadOnlyIn(access.Expression))
            {
                _lowering.Report(node, ReadOnlyMessage(access.Expression), "ARC2015");
            }

            base.VisitInvocationExpression(node);
        }

        private bool IsReadOnlyIn(ExpressionSyntax expression)
        {
            expression = Unwrap(expression);
            if (expression is IdentifierNameSyntax or ThisExpressionSyntax)
            {
                return _model.GetSymbolInfo(expression).Symbol is IParameterSymbol { RefKind: RefKind.In };
            }

            if (expression is MemberAccessExpressionSyntax access && ReceiverIsStruct(access.Expression))
            {
                return IsReadOnlyIn(access.Expression);
            }

            if (expression is ElementAccessExpressionSyntax element && ReceiverIsStruct(element.Expression))
            {
                return IsReadOnlyIn(element.Expression);
            }

            return false;
        }

        private bool ReceiverIsStruct(ExpressionSyntax expression)
        {
            var type = _model.GetTypeInfo(Unwrap(expression)).Type;
            return type is { TypeKind: RoslynKind.Struct };
        }

        private string ReadOnlyMessage(ExpressionSyntax expression)
        {
            var name = "value";
            var current = Unwrap(expression);
            while (current is MemberAccessExpressionSyntax access)
            {
                current = Unwrap(access.Expression);
            }

            while (current is ElementAccessExpressionSyntax element)
            {
                current = Unwrap(element.Expression);
            }

            if (_model.GetSymbolInfo(current).Symbol is IParameterSymbol parameter)
            {
                name = parameter.Name;
            }

            return $"'in' parameter '{name}' is read-only";
        }

        private static ExpressionSyntax Unwrap(ExpressionSyntax expression)
        {
            while (expression is ParenthesizedExpressionSyntax parenthesized)
            {
                expression = parenthesized.Expression;
            }

            return expression;
        }
    }
}
