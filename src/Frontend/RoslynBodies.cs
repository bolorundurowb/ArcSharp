using System.Collections.Immutable;
using ArcSharp.Binding;
using ArcSharp.Diagnostics;
using ArcSharp.Syntax;
using BinaryOperatorKind = Microsoft.CodeAnalysis.Operations.BinaryOperatorKind;
using BoundKind = ArcSharp.Binding.TypeKind;
using DiagnosticSeverity = ArcSharp.Diagnostics.DiagnosticSeverity;
using RefKind = ArcSharp.Syntax.RefKind;
using RoslynKind = Microsoft.CodeAnalysis.TypeKind;
using UnaryOperatorKind = Microsoft.CodeAnalysis.Operations.UnaryOperatorKind;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace ArcSharp.Frontend;

sealed partial class RoslynLowering
{
    private void LowerBody(PendingBody pending)
    {
        var method = pending.Method;
        var roslyn = pending.Roslyn.OriginalDefinition;
        _currentType = method.Owner;
        _currentMethod = method;
        _methodLocals = [];
        _locals.Clear();
        _scopedPointers.Clear();
        _captureCells.Clear();
        _localFunctions.Clear();
        _localFunctionCount = 0;
        _canCaptureReceiver = !method.IsStatic && !method.IsFinaliser && method.Owner.Kind != BoundKind.Struct;
        _localId = 0;
        var saved = new Dictionary<ITypeSymbol, TypeSymbol>(_substitution, SymbolEqualityComparer.Default);
        _substitution.Clear();
        var typeDefinition = roslyn.ContainingType.OriginalDefinition;
        for (var i = 0; i < typeDefinition.TypeParameters.Length && i < method.Owner.TypeArguments.Count; i++)
        {
            _substitution[typeDefinition.TypeParameters[i]] = method.Owner.TypeArguments[i];
        }

        for (var i = 0; i < roslyn.TypeParameters.Length && i < method.TypeArguments.Count; i++)
        {
            _substitution[roslyn.TypeParameters[i]] = method.TypeArguments[i];
        }

        var block = new BoundBlock();
        var syntax = roslyn.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
        var source = syntax == null ? null : DebugPosition(syntax);
        var iteratorBody = syntax != null && !roslyn.IsAsync
            && roslyn.MethodKind is MethodKind.Ordinary or MethodKind.PropertyGet && ContainsYield(syntax)
                ? IteratorBody(syntax) : null;
        if (syntax != null && (roslyn.IsAsync || iteratorBody != null))
        {
            if (roslyn.IsAsync)
            {
                LowerAsyncMethod(method, roslyn, syntax, block);
            }
            else
            {
                LowerIterator(method, roslyn, syntax, iteratorBody!, block);
            }
            _readyBodies.Add(new BoundMethodBody { Method = method, Body = block, AllLocals = _methodLocals, Source = source });
            _substitution.Clear();
            foreach (var pair in saved)
            {
                _substitution[pair.Key] = pair.Value;
            }

            return;
        }

        if (syntax != null)
        {
            PrepareCaptures(roslyn, syntax, block);
        }

        var synthesised = TryLowerRecordBody(method, roslyn, block);
        if (!synthesised && (roslyn.MethodKind == MethodKind.StaticConstructor
            || (method.IsConstructor && syntax is not ConstructorDeclarationSyntax { Initializer.ThisOrBaseKeyword.RawKind: (int)SyntaxKind.ThisKeyword })))
        {
            AppendFieldInitialisers(block, method);
        }

        if (!synthesised && method.IsConstructor && roslyn.IsImplicitlyDeclared)
        {
            AppendImplicitBaseConstructor(block, method);
        }

        if (syntax != null && !synthesised)
        {
            var model = _compilation.GetSemanticModel(syntax.SyntaxTree);
            var operation = model.GetOperation(syntax);
            switch (operation)
            {
                case IConstructorBodyOperation constructor:
                    var initialiser = LowerInitialiser(constructor.Initializer);
                    if (initialiser != null)
                    {
                        block.Statements.Add(new BoundExprStmt { Expression = initialiser });
                    }

                    AppendBlock(block, constructor.BlockBody ?? constructor.ExpressionBody);
                    break;
                case IMethodBodyOperation body:
                    AppendBlock(block, body.BlockBody ?? body.ExpressionBody);
                    break;
                case IBlockOperation blockOperation:
                    AppendBlock(block, blockOperation);
                    break;
                default:
                    if (roslyn.MethodKind is MethodKind.PropertyGet or MethodKind.PropertySet)
                    {
                        AppendAccessorBody(block, model, syntax);
                    }

                    break;
            }
        }

        _readyBodies.Add(new BoundMethodBody { Method = method, Body = block, AllLocals = _methodLocals, Source = source });
        _substitution.Clear();
        foreach (var pair in saved)
        {
            _substitution[pair.Key] = pair.Value;
        }
    }

    private void AppendImplicitBaseConstructor(BoundBlock block, MethodSymbol method)
    {
        if (method.Owner.BaseType is not { } baseType)
        {
            return;
        }

        var baseConstructor = baseType.Methods.Find(candidate => candidate.IsConstructor && candidate.Parameters.Count == 0);
        if (baseConstructor == null)
        {
            return;
        }

        block.Statements.Add(new BoundExprStmt
        {
            Expression = new BoundCall
            {
                Receiver = new BoundThis { Type = method.Owner },
                Method = baseConstructor,
                Arguments = [],
                Type = _void
            }
        });
    }

    private void AppendAccessorBody(BoundBlock block, SemanticModel model, SyntaxNode syntax)
    {
        var body = syntax switch
        {
            AccessorDeclarationSyntax accessor => (SyntaxNode?)accessor.Body ?? accessor.ExpressionBody,
            PropertyDeclarationSyntax property => property.ExpressionBody,
            IndexerDeclarationSyntax indexer => indexer.ExpressionBody,
            ArrowExpressionClauseSyntax arrow => arrow,
            _ => null
        };
        if (body != null && model.GetOperation(body) is IBlockOperation statements)
        {
            AppendBlock(block, statements);
            return;
        }

        if (body is ArrowExpressionClauseSyntax expression && model.GetOperation(expression.Expression) is { } operation)
        {
            while (operation.Parent is IConversionOperation conversion && conversion.IsImplicit)
            {
                operation = conversion;
            }

            var value = LowerExpr(operation);
            block.Statements.Add(_currentMethod.ReturnType == _void
                ? new BoundExprStmt { Expression = value }
                : new BoundReturn { Value = value });
            return;
        }

        Report(syntax, "could not lower the accessor body", "ARC2001");
    }

    private void AppendFieldInitialisers(BoundBlock block, MethodSymbol method)
    {
        if (!_fieldInitialisers.TryGetValue(method.Owner, out var initialisers))
        {
            return;
        }

        foreach (var (field, syntax) in initialisers)
        {
            if (field.IsStatic != method.IsStatic)
            {
                continue;
            }

            var model = _compilation.GetSemanticModel(syntax.SyntaxTree);
            var value = model.GetOperation(syntax) switch
            {
                IFieldInitializerOperation fieldInitialiser => fieldInitialiser.Value,
                IPropertyInitializerOperation propertyInitialiser => propertyInitialiser.Value,
                _ => null
            };
            if (value == null)
            {
                Report(syntax, $"could not lower initialiser for '{field.Name}'", "ARC2001");
                continue;
            }

            var target = new BoundFieldAccess
            {
                Field = field,
                Type = field.Type,
                Receiver = field.IsStatic ? null : new BoundThis { Type = method.Owner }
            };
            block.Statements.Add(new BoundExprStmt
            {
                Expression = new BoundAssign { Target = target, Value = LowerExpr(value), Type = field.Type }
            });
        }
    }

    private BoundExpr? LowerInitialiser(IOperation? initialiser)
    {
        if (initialiser is IExpressionStatementOperation statement)
        {
            initialiser = statement.Operation;
        }

        if (initialiser is not IInvocationOperation call)
        {
            return null;
        }

        var target = call.TargetMethod;
        if (target.ContainingType.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType
            || (target.IsImplicitlyDeclared && target.ContainingType.TypeKind == RoslynKind.Struct))
        {
            return null;
        }

        var mapped = MapMethod(target, call.Syntax.GetLocation());
        if (mapped == null)
        {
            Report(call.Syntax, $"no matching constructor on '{target.ContainingType.Name}'", "ARC2001");
            return null;
        }

        return new BoundCall
        {
            Receiver = new BoundThis { Type = _currentType },
            Method = mapped,
            Arguments = LowerArguments(call.Arguments, mapped),
            Type = _void
        };
    }

    private void AppendBlock(BoundBlock block, IBlockOperation? body)
    {
        if (body == null)
        {
            return;
        }

        AppendStatements(block, body.Operations);
    }

    private void AppendStatements(BoundBlock block, ImmutableArray<IOperation> operations, int first = 0)
    {
        for (var i = first; i < operations.Length; i++)
        {
            var operation = operations[i];
            if (operation is IUsingDeclarationOperation { IsAsynchronous: true } declaration && CurrentAsync != null)
            {
                block.Statements.Add(LowerAsyncResources(declaration.Syntax, declaration.DeclarationGroup, () =>
                {
                    var tail = new BoundBlock();
                    AppendStatements(tail, operations, i + 1);
                    return tail;
                }));
                return;
            }

            if (operation is IVariableDeclarationGroupOperation group
                && operation.Syntax is LocalDeclarationStatementSyntax { Parent: BlockSyntax }
                && ManagedAlias(group) is { } alias
                && CurrentAsync == null && _currentMethod != _iterator?.Step)
            {
                var target = LowerExpr(alias.Initializer!.Value);
                if (target is not (BoundIndex or BoundLocal or BoundParam or BoundFieldAccess
                    or BoundCall { Method.ReturnsManagedReference: true } or BoundChoice { IsRef: true }))
                {
                    block.Statements.Add(UnsupportedStmt(operation));
                    continue;
                }

                var local = Local(alias.Symbol);
                var owner = new LocalSymbol { Name = "#ref_owner", Type = _object, Id = _localId++ };
                local.ManagedOwner = owner;
                local.IsReadOnlyAlias = alias.Symbol.RefKind == Microsoft.CodeAnalysis.RefKind.RefReadOnly;
                _methodLocals.Add(owner);
                block.Statements.Add(new BoundLocalDecl { Symbol = local, Initializer = target });

                var tail = new BoundBlock();
                AppendStatements(tail, operations, i + 1);
                block.Statements.Add(ReleaseScopedLocal(owner, tail));
                return;
            }

            if (operation is IVariableDeclarationGroupOperation declarationGroup
                && operation.Syntax is LocalDeclarationStatementSyntax { Parent: BlockSyntax }
                && CurrentAsync == null && _currentMethod != _iterator?.Step)
            {
                var refLikeLocals = declarationGroup.Declarations.SelectMany(declaration => declaration.Declarators)
                    .Where(declarator => declarator.Symbol.Type.IsRefLikeType)
                    .Select(declarator => Local(declarator.Symbol))
                    .ToList();
                if (refLikeLocals.Count > 0)
                {
                    var tail = new BoundBlock { Statements = [LowerStmt(operation)] };
                    AppendStatements(tail, operations, i + 1);
                    for (var localIndex = refLikeLocals.Count - 1; localIndex >= 0; localIndex--)
                    {
                        tail = new BoundBlock { Statements = [ReleaseScopedLocal(refLikeLocals[localIndex], tail)] };
                    }

                    block.Statements.Add(tail);
                    return;
                }
            }

            block.Statements.Add(LowerStmt(operation));
        }
    }

    private static bool CanReturnManagedReference(IMethodSymbol method) =>
        (method.ReturnsByRef || method.ReturnsByRefReadonly)
        && !method.IsExtern && method.MethodKind is MethodKind.Ordinary or MethodKind.PropertyGet or MethodKind.LocalFunction;

    private static IVariableDeclaratorOperation? ManagedAlias(IVariableDeclarationGroupOperation group)
    {
        if (group.Declarations is [{ Declarators: [var alias] }]
            && alias.Symbol.RefKind is Microsoft.CodeAnalysis.RefKind.Ref
                or Microsoft.CodeAnalysis.RefKind.RefReadOnly
            && IsManagedAddress(alias.Initializer?.Value))
        {
            return alias;
        }

        return null;
    }

    private static bool IsManagedAddress(IOperation? operation) => operation switch
    {
        ILocalReferenceOperation or IParameterReferenceOperation or IFieldReferenceOperation => true,
        IArrayElementReferenceOperation { ArrayReference.Type: IArrayTypeSymbol { IsSZArray: true } } => true,
        IInvocationOperation call => CanReturnManagedReference(call.TargetMethod),
        IPropertyReferenceOperation { Property.GetMethod: { } getter } => CanReturnManagedReference(getter),
        IConditionalOperation { IsRef: true } choice =>
            IsManagedAddress(choice.WhenTrue) && IsManagedAddress(choice.WhenFalse),
        _ => false
    };

    private static SourcePosition DebugPosition(SyntaxNode syntax)
    {
        var span = syntax.GetLocation().GetLineSpan();
        return new SourcePosition(span.Path, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1);
    }

    private BoundStmt LowerStmt(IOperation operation)
    {
        var statement = CurrentAsync is { } context
            ? LowerAsyncStatement(context, operation, () => LowerStatement(operation))
            : LowerStatement(operation);
        statement.Source ??= DebugPosition(operation.Syntax);
        return statement;
    }

    private BoundStmt LowerAsyncStatement(AsyncContext context, IOperation operation, Func<BoundStmt> lower)
    {
        var previous = context.Statement;
        var prefix = new BoundBlock();
        var temporaries = new List<BoundLocal>();
        context.Statement = (operation, prefix, temporaries);
        var statement = lower();
        context.Statement = previous;
        if (prefix.Statements.Count == 0)
        {
            return statement;
        }

        prefix.Statements.Add(statement);
        return temporaries.Count == 0 ? prefix : ReleaseAsyncTemporaries(prefix, temporaries);
    }

    private BoundStmt LowerStatement(IOperation operation) => operation switch
    {
        { Syntax: FixedStatementSyntax statement } => LowerFixed(operation, statement),
        IBlockOperation block => LowerBlock(block),
        IVariableDeclarationGroupOperation group => LowerDeclarations(group),
        IExpressionStatementOperation { Operation: IDeconstructionAssignmentOperation deconstruction } =>
            new BoundExprStmt { Expression = LowerDeconstruction(deconstruction) },
        IExpressionStatementOperation { Operation: IConditionalAccessOperation access } =>
            LowerConditionalAccessStatement(access),
        IExpressionStatementOperation statement => new BoundExprStmt { Expression = LowerEffect(statement.Operation) },
        IConditionalOperation ifOperation => new BoundIf
        {
            Condition = LowerExpr(ifOperation.Condition),
            Then = LowerStmt(ifOperation.WhenTrue),
            Else = ifOperation.WhenFalse == null ? null : LowerStmt(ifOperation.WhenFalse)
        },
        IWhileLoopOperation loop => LowerWhile(loop),
        IForLoopOperation loop => LowerFor(loop),
        IForEachLoopOperation loop => LowerForEach(loop),
        ISwitchOperation selection => LowerSwitch(selection),
        IBranchOperation { BranchKind: BranchKind.Break or BranchKind.Continue } branch =>
            new BoundBranch { IsContinue = branch.BranchKind == BranchKind.Continue },
        ILocalFunctionOperation function => LowerLocalFunctionDeclaration(function),
        IUsingOperation usingOperation => LowerUsing(usingOperation),
        ILockOperation lockOperation => LowerLock(lockOperation),
        ITryOperation tryOperation => LowerTry(tryOperation),
        IThrowOperation thrown => new BoundThrow
        {
            Value = thrown.Exception == null ? CurrentAsync?.CaughtException : LowerExpr(thrown.Exception)
        },
        IReturnOperation { Kind: OperationKind.YieldReturn } yielded => LowerYieldReturn(yielded),
        IReturnOperation { Kind: OperationKind.YieldBreak } yielded => LowerYieldBreak(yielded),
        IReturnOperation returned => new BoundReturn
        {
            Value = returned.ReturnedValue == null ? null : LowerExpr(returned.ReturnedValue)
        },
        _ => UnsupportedStmt(operation)
    };

    private BoundStmt LowerTry(ITryOperation operation)
    {
        var bound = new BoundTry
        {
            Body = LowerBlock(operation.Body)
        };
        var context = CurrentAsync;
        var beforeCatches = context?.Suspensions.Count;
        foreach (var clause in operation.Catches)
        {
            // A clause without a type is reported as System.Object, and every
            // thrown value derives from Exception, so Exception catches all.
            var type = MapType(clause.ExceptionType, clause.Syntax.GetLocation());
            var catchesAll = type == _object || type.Name == "System.Exception";
            LocalSymbol? variable = null;
            if (clause.ExceptionDeclarationOrExpression is IVariableDeclaratorOperation declarator)
            {
                variable = Local(declarator.Symbol);
            }

            var handler = LowerCatchHandler(clause, type, variable, out var caught);
            bound.Catches.Add(new BoundCatch
            {
                ExceptionType = catchesAll ? null : type,
                Variable = caught,
                Body = handler
            });
        }

        bound.PreserveCatchLabels = beforeCatches != context?.Suspensions.Count;
        if (operation.Finally != null)
        {
            var beforeFinally = context?.Suspensions.Count;
            var cleanup = LowerBlock(operation.Finally);
            if (context != null && beforeFinally != context.Suspensions.Count)
            {
                return AsyncCleanup(context, bound.Catches.Count == 0 ? bound.Body : bound, cleanup);
            }

            bound.Finally = cleanup;
        }

        return bound;
    }

    private BoundBlock LowerBlock(IBlockOperation block)
    {
        var bound = new BoundBlock();
        AppendBlock(bound, block);
        return bound;
    }

    private BoundStmt LowerDeclarations(IVariableDeclarationGroupOperation group)
    {
        var block = new BoundBlock();
        foreach (var declaration in group.Declarations)
        {
            foreach (var declarator in declaration.Declarators)
            {
                if (!declarator.Symbol.IsConst)
                {
                    if (declarator.Symbol.Type is IPointerTypeSymbol)
                    {
                        block.Statements.Add(LowerStackPointer(declarator));
                    }
                    else if (CurrentAsync is { } context)
                    {
                        block.Statements.Add(LowerAsyncStatement(context, declarator, () => LowerDeclarator(declarator)));
                    }
                    else
                    {
                        block.Statements.Add(LowerDeclarator(declarator));
                    }
                }
            }
        }

        return block.Statements.Count == 1 ? block.Statements[0] : block;
    }

    private BoundLocalDecl LowerDeclarator(IVariableDeclaratorOperation declarator)
    {
        if (declarator.Symbol.RefKind != Microsoft.CodeAnalysis.RefKind.None)
        {
            Report(declarator.Syntax, "this ref local requires an unsupported managed address",
                DiagnosticCatalog.UnsupportedConstructId);
        }

        var initialiser = declarator.Initializer == null ? null : LowerExpr(declarator.Initializer.Value);
        if (_captureCells.TryGetValue(declarator.Symbol, out var cell))
        {
            return InitialiseCapture(cell, initialiser ?? DefaultValue(cell.Value.Type));
        }

        var local = Local(declarator.Symbol);
        return new BoundLocalDecl { Symbol = local, Initializer = initialiser };
    }

    private BoundStmt LowerWhile(IWhileLoopOperation loop)
    {
        var (condition, prelude) = LowerLoopExpression(loop.Condition);
        return new BoundWhile
        {
            Condition = condition ?? BoolLiteral(true),
            ConditionPrelude = prelude,
            Body = LowerStmt(loop.Body),
            ConditionIsTop = loop.ConditionIsTop
        };
    }

    private BoundStmt LowerFor(IForLoopOperation loop)
    {
        BoundStmt? init = null;
        if (loop.Before.Length == 1)
        {
            init = LowerStmt(loop.Before[0]);
        }
        else if (loop.Before.Length > 1)
        {
            var block = new BoundBlock();
            foreach (var operation in loop.Before)
            {
                block.Statements.Add(LowerStmt(operation));
            }

            init = block;
        }

        BoundExpr? update = null;
        BoundBlock? updatePrelude = null;
        if (loop.AtLoopBottom.Length == 1 && loop.AtLoopBottom[0] is IExpressionStatementOperation statement)
        {
            (update, updatePrelude) = LowerLoopExpression(statement.Operation);
        }
        else if (loop.AtLoopBottom.Length > 0)
        {
            Report(loop.Syntax, "this for-loop update is not supported", DiagnosticCatalog.UnsupportedConstructId);
        }

        var (condition, conditionPrelude) = LowerLoopExpression(loop.Condition);
        return new BoundFor
        {
            Init = init,
            Condition = condition,
            ConditionPrelude = conditionPrelude,
            Update = update,
            UpdatePrelude = updatePrelude,
            Body = LowerStmt(loop.Body)
        };
    }

    private BoundStmt LowerSwitch(ISwitchOperation operation)
    {
        var value = LowerExpr(operation.Value);
        var input = new BoundPatternInput { Type = value.Type };
        var result = new BoundSwitch { Value = value, Input = input };
        foreach (var arm in operation.Cases)
        {
            var section = new BoundSwitchSection { Body = new BoundBlock() };
            foreach (var clause in arm.Clauses)
            {
                switch (clause)
                {
                    case IDefaultCaseClauseOperation:
                        section.IsDefault = true;
                        break;
                    case ISingleValueCaseClauseOperation label:
                        section.Tests.Add(LowerPatternComparison(label, input, label.Value, OperatorKind.EqualsEquals));
                        break;
                    case IPatternCaseClauseOperation pattern:
                        section.Tests.Add(LowerGuardedPattern(pattern.Pattern, pattern.Guard, input));
                        break;
                    default:
                        return UnsupportedStmt(clause);
                }
            }

            section.Body.Statements.AddRange(arm.Body.Select(LowerStmt));
            result.Sections.Add(section);
        }

        return result;
    }

    private BoundStmt LowerForEach(IForEachLoopOperation loop)
    {
        if (loop.Collection is IConversionOperation { Operand.Type: IDynamicTypeSymbol } or { Type: IDynamicTypeSymbol })
        {
            Report(loop.Syntax, "foreach over a dynamic value is not supported; convert it to a typed local first", DiagnosticCatalog.UnsupportedConstructId);
            return new BoundBlock();
        }

        if (loop.Syntax is not ForEachStatementSyntax syntax
            || loop.IsAsynchronous
            || loop.LoopControlVariable is not IVariableDeclaratorOperation { Symbol.RefKind: Microsoft.CodeAnalysis.RefKind.None } variable)
        {
            return UnsupportedStmt(loop);
        }

        var model = _compilation.GetSemanticModel(syntax.SyntaxTree);
        if (model.GetTypeInfo(syntax.Expression).Type is not IArrayTypeSymbol { IsSZArray: true })
        {
            return LowerEnumeratorForEach(loop, variable, model.GetForEachStatementInfo(syntax));
        }

        var conversion = model.GetForEachStatementInfo(syntax).ElementConversion;
        if (conversion.IsUserDefined || conversion.IsBoxing || conversion.IsUnboxing)
        {
            return UnsupportedStmt(loop);
        }

        var collection = loop.Collection is IConversionOperation { IsImplicit: true } implicitConversion
            ? implicitConversion.Operand
            : loop.Collection;
        var receiver = LowerExpr(collection);
        if (receiver.Type.ElementType is not { } elementType)
        {
            return UnsupportedStmt(loop);
        }

        var array = new LocalSymbol { Name = "#foreach_array", Type = receiver.Type, Id = _localId++ };
        var index = new LocalSymbol { Name = "#foreach_index", Type = _int, Id = _localId++ };
        _methodLocals.Add(array);
        _methodLocals.Add(index);

        BoundLocal Read(LocalSymbol local) => new() { Symbol = local, Type = local.Type };
        BoundLiteral Number(int value) => new() { Type = _int, LitKind = LiteralKind.Int, IntValue = value };
        _captureCells.TryGetValue(variable.Symbol, out var cell);
        var iteration = cell?.Local ?? Local(variable.Symbol);
        var itemType = cell?.Value.Type ?? iteration.Type;
        BoundExpr item = new BoundIndex { Receiver = Read(array), Index = Read(index), Type = elementType };
        if (itemType != elementType)
        {
            item = new BoundConversion
            {
                Operand = item,
                Type = itemType,
                CastCheck = conversion is { IsReference: true, IsImplicit: false }
                    && itemType.Kind == BoundKind.Class && itemType != _object
            };
        }

        var body = new BoundBlock
        {
            Statements = [
                cell == null ? new BoundLocalDecl { Symbol = iteration, Initializer = item } : InitialiseCapture(cell, item),
                LowerStmt(loop.Body)
            ]
        };
        var lowered = new BoundFor
        {
            Init = new BoundLocalDecl { Symbol = index, Initializer = Number(0) },
            Condition = new BoundBinary
            {
                Op = OperatorKind.Less, Kind = BinKind.IntCmp, Left = Read(index), Type = _bool,
                Right = new BoundLength { Receiver = Read(array), Type = _int }
            },
            Body = iteration.Type.IsReferenceType || iteration.Type.Kind == BoundKind.Struct
                ? ReleaseScopedLocal(iteration, body)
                : body,
            Update = new BoundAssign
            {
                Target = Read(index), Type = _int,
                Value = new BoundBinary
                {
                    Op = OperatorKind.Plus, Kind = BinKind.IntArith, Left = Read(index), Right = Number(1), Type = _int
                }
            }
        };
        return new BoundBlock
        {
            Statements = [
                new BoundLocalDecl { Symbol = array, Initializer = receiver },
                ReleaseScopedLocal(array, new BoundBlock { Statements = [lowered] })
            ]
        };
    }

    private BoundStmt LowerEnumeratorForEach(IForEachLoopOperation loop, IVariableDeclaratorOperation variable,
        ForEachStatementInfo info)
    {
        var collection = loop.Collection is IConversionOperation { IsImplicit: true } conversion
            ? conversion.Operand : loop.Collection;
        if (info.GetEnumeratorMethod is not { IsStatic: false, ReturnType.IsReferenceType: true } factory
            || factory.Parameters.Length != 0 || collection.Type is not { IsReferenceType: true }
            || info.MoveNextMethod is not { } advance || info.CurrentProperty?.GetMethod is not { } current
            || !info.CurrentConversion.IsIdentity || info.ElementConversion.IsUserDefined
            || info.ElementConversion.IsBoxing || info.ElementConversion.IsUnboxing)
        {
            return UnsupportedStmt(loop);
        }

        var location = loop.Syntax.GetLocation();
        if (MapMethod(factory, location) is not { } getEnumerator
            || MapMethod(advance, location) is not { } moveNext
            || MapMethod(current, location) is not { } getCurrent)
        {
            return UnsupportedStmt(loop);
        }

        var receiver = LowerExpr(collection);
        var enumerator = new LocalSymbol { Name = "#foreach_enumerator", Type = getEnumerator.ReturnType, Id = _localId++ };
        _methodLocals.Add(enumerator);

        BoundLocal ReadEnumerator() => new() { Symbol = enumerator, Type = enumerator.Type };

        _captureCells.TryGetValue(variable.Symbol, out var cell);
        var iteration = cell?.Local ?? Local(variable.Symbol);
        var itemType = cell?.Value.Type ?? iteration.Type;
        BoundExpr item = BindMemberCall(ReadEnumerator(), getCurrent, []);
        if (item.Type != itemType)
        {
            item = new BoundConversion
            {
                Operand = item,
                Type = itemType,
                CastCheck = info.ElementConversion is { IsReference: true, IsImplicit: false } && itemType != _object
            };
        }

        var body = new BoundBlock
        {
            Statements = [
                cell == null ? new BoundLocalDecl { Symbol = iteration, Initializer = item } : InitialiseCapture(cell, item),
                LowerStmt(loop.Body)
            ]
        };
        var lowered = new BoundWhile
        {
            ConditionIsTop = true,
            Condition = BindMemberCall(ReadEnumerator(), moveNext, []),
            Body = iteration.Type.IsReferenceType || iteration.Type.Kind == BoundKind.Struct
                ? ReleaseScopedLocal(iteration, body) : body
        };
        var scope = new BoundBlock { Statements = [lowered] };
        if (info.DisposeMethod != null && _disposable.Methods.FirstOrDefault() is { } dispose)
        {
            // Test the runtime type because a subtype can implement IDisposable.
            scope = new BoundBlock
            {
                Statements = [new BoundTry
                {
                    Body = scope,
                    Finally = new BoundBlock
                    {
                        Statements = [new BoundIf
                        {
                            Condition = new BoundIs { Operand = ReadEnumerator(), TestType = _disposable, Type = _bool },
                            Then = new BoundExprStmt { Expression = BindMemberCall(
                                new BoundConversion { Operand = ReadEnumerator(), Type = _disposable }, dispose, []) }
                        }]
                    }
                }]
            };
        }

        return new BoundBlock
        {
            Statements = [
                new BoundLocalDecl { Symbol = enumerator, Initializer = BindMemberCall(receiver, getEnumerator, []) },
                ReleaseScopedLocal(enumerator, scope)
            ]
        };
    }

    private BoundTry ReleaseScopedLocal(LocalSymbol local, BoundBlock body) => new()
    {
        Body = body,
        Finally = new BoundBlock
        {
            Statements = [new BoundExprStmt
            {
                Expression = new BoundAssign
                {
                    Target = new BoundLocal { Symbol = local, Type = local.Type },
                    Value = DefaultValue(local.Type),
                    Type = local.Type
                }
            }]
        }
    };

    private BoundStmt LowerLock(ILockOperation operation)
    {
        var locked = LowerExpr(operation.LockedValue);
        var gate = new LocalSymbol { Name = "#lock" + _localId, Type = locked.Type, Id = _localId++ };
        _methodLocals.Add(gate);
        var monitor = MapNamed(_compilation.GetTypeByMetadataName("System.Threading.Monitor")!, null);
        var enter = FindMethod(monitor, "Enter", 1);
        var exit = FindMethod(monitor, "Exit", 1);
        if (enter == null || exit == null)
        {
            Report(operation.Syntax, "'lock' requires System.Threading.Monitor", DiagnosticCatalog.UnsupportedConstructId);
            return UnsupportedStmt(operation);
        }

        BoundExpr ReadGate() => new BoundLocal { Symbol = gate, Type = gate.Type };
        var lowered = LowerStmt(operation.Body);
        var tryBody = lowered as BoundBlock ?? new BoundBlock { Statements = [lowered] };
        var body = new BoundBlock();
        body.Statements.Add(new BoundLocalDecl { Symbol = gate, Initializer = locked });
        body.Statements.Add(new BoundExprStmt { Expression = BindMemberCall(null, enter, [ReadGate()]) });
        var cleanup = new BoundBlock();
        cleanup.Statements.Add(new BoundExprStmt { Expression = BindMemberCall(null, exit, [ReadGate()]) });
        body.Statements.Add(new BoundTry
        {
            Body = tryBody,
            Finally = cleanup
        });
        return body;
    }

    private BoundStmt LowerUsing(IUsingOperation operation)
    {
        if (operation.IsAsynchronous)
        {
            return LowerAsyncUsing(operation);
        }

        BoundExpr? init;
        LocalSymbol resource;
        var line = LineOf(operation.Syntax);
        if (operation.Resources is IVariableDeclarationGroupOperation group)
        {
            var declarator = group.Declarations.SelectMany(declaration => declaration.Declarators).FirstOrDefault();
            if (declarator == null)
            {
                return UnsupportedStmt(operation);
            }

            init = declarator.Initializer == null ? null : LowerExpr(declarator.Initializer.Value);
            resource = Local(declarator.Symbol);
        }
        else
        {
            init = LowerExpr(operation.Resources);
            resource = new LocalSymbol { Name = "#using" + _usingId++, Type = init.Type, Id = _localId++ };
            _methodLocals.Add(resource);
        }

        var dispose = ResolveDispose(resource.Type, operation.Syntax);
        return new BoundUsing
        {
            Resource = resource,
            ResourceInit = init,
            Body = LowerStmt(operation.Body),
            Dispose = dispose.Method,
            DisposeInterface = dispose.Interface,
            DisposeVirtual = dispose.Virtual,
            DisposeSelector = dispose.Selector
        };
    }

    private (MethodSymbol? Method, bool Interface, bool Virtual, int Selector) ResolveDispose(TypeSymbol type, SyntaxNode syntax)
    {
        if (type == _error || type == _null)
        {
            return (null, false, false, -1);
        }

        if (!type.IsReferenceType)
        {
            Report(syntax, $"type '{type}' used in 'using' must be a reference type", "ARC2011");
            return (null, false, false, -1);
        }

        if (type.Kind == BoundKind.Interface)
        {
            // IEnumerator<T> and similar interfaces inherit Dispose from IDisposable.
            var method = type.Methods.FirstOrDefault(candidate => candidate.Name == "Dispose" && candidate.Parameters.Count == 0)
                ?? DeclaredInterfaceClosure(type).SelectMany(parent => parent.Methods)
                    .FirstOrDefault(candidate => candidate.Name == "Dispose" && candidate.Parameters.Count == 0);
            if (method == null || !_selectors.TryGetValue(method, out var selector))
            {
                Report(syntax, $"interface '{type}' has no parameterless 'Dispose' method", "ARC2011");
                return (null, false, false, -1);
            }

            return (method, true, false, selector);
        }

        var dispose = FindMethod(type, "Dispose", 0);
        if (dispose == null || dispose.IsStatic || dispose.ReturnType.Kind != BoundKind.Void)
        {
            Report(syntax, $"type '{type}' used in 'using' has no parameterless 'void Dispose()' method", "ARC2011");
            return (null, false, false, -1);
        }

        return (dispose, false, dispose.IsVirtual || dispose.IsOverride, -1);
    }

    private BoundExpr LowerExpr(IOperation operation) => operation switch
    {
        { Type: IPointerTypeSymbol or IFunctionPointerTypeSymbol } => UnsupportedExpr(operation),
        { IsImplicit: false, Syntax: PrefixUnaryExpressionSyntax dereference }
            when dereference.IsKind(SyntaxKind.PointerIndirectionExpression) => LowerPointerAccess(operation, dereference.Operand),
        { IsImplicit: false, Syntax: ElementAccessExpressionSyntax element }
            when operation.Kind == OperationKind.None && IsPointerAccess(element) => LowerPointerElement(operation, element),
        { Syntax: StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax } =>
            LowerStackAllocation(operation),
        IDynamicInvocationOperation or IDynamicMemberReferenceOperation => LowerDynamic(operation),
        IDynamicIndexerAccessOperation => RejectDynamic(operation, "indexing a dynamic value is not supported"),
        IDynamicObjectCreationOperation =>
            RejectDynamic(operation, "creating an object with a dynamic argument is not supported"),
        ISimpleAssignmentOperation { Target: IDynamicMemberReferenceOperation } =>
            RejectDynamic(operation, "the value of a dynamic assignment is not supported; use the assignment as a statement"),
        IBinaryOperation or IUnaryOperation or ICompoundAssignmentOperation or IIncrementOrDecrementOperation
            or IAwaitOperation when UsesDynamicOperand(operation) =>
            RejectDynamic(operation, "an operator, compound assignment or await on a dynamic operand is not supported; use a typed local"),
        IAwaitOperation awaited => LowerAwait(awaited),
        ILiteralOperation literal => LowerLiteral(literal),
        ITypeOfOperation typeOf => LowerTypeOf(typeOf),
        ILocalReferenceOperation { Local.HasConstantValue: true } local =>
            LowerConstant(local.Local.ConstantValue, local.Type, local.Syntax),
        ILocalReferenceOperation local => LocalRef(local.Local),
        IParameterReferenceOperation parameter => ParameterRef(parameter.Parameter),
        IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ImplicitReceiver } => _initialiserTargets.Peek(),
        IInstanceReferenceOperation => SourceReceiver(),
        IFieldReferenceOperation field => LowerField(field),
        IEventReferenceOperation @event => LowerEventReference(@event),
        IEventAssignmentOperation assignment => LowerEventAssignment(assignment),
        IPropertyReferenceOperation property => LowerProperty(property),
        IInvocationOperation invocation => LowerInvocation(invocation),
        IInterpolatedStringOperation interpolated => LowerInterpolatedString(interpolated),
        IObjectCreationOperation creation => LowerCreation(creation),
        IWithOperation with => LowerWith(with),
        ITypeParameterObjectCreationOperation { Initializer: not null } creation => UnsupportedExpr(creation),
        ITypeParameterObjectCreationOperation creation => LowerTypeParameterCreation(creation.Type, creation.Syntax),
        IArrayCreationOperation array => LowerArray(array),
        IArrayElementReferenceOperation element => LowerElement(element),
        IBinaryOperation binary => LowerBinary(binary),
        IUnaryOperation unary => LowerUnary(unary),
        IConversionOperation conversion => LowerConversion(conversion),
        IIsTypeOperation { TypeOperand.TypeKind: RoslynKind.Enum } test => UnsupportedExpr(test),
        IIsTypeOperation test => LowerTypeTest(test),
        IIsPatternOperation pattern => LowerPatternTest(pattern),
        ICoalesceOperation coalesce => LowerCoalesce(coalesce),
        ISwitchExpressionOperation expression => LowerSwitchExpression(expression),
        IConditionalOperation { IsRef: true, WhenFalse: { } otherwise } choice => new BoundChoice
        {
            IsRef = true,
            Condition = LowerExpr(choice.Condition),
            WhenTrue = LowerExpr(choice.WhenTrue),
            WhenFalse = LowerExpr(otherwise),
            Type = MapType(choice.Type, choice.Syntax.GetLocation())
        },
        IConditionalOperation { WhenFalse: { } otherwise } choice => LowerChoice(choice, otherwise),
        ISimpleAssignmentOperation assignment => LowerAssignment(assignment),
        ICompoundAssignmentOperation assignment => LowerCompound(assignment),
        IIncrementOrDecrementOperation increment => LowerIncrement(increment),
        IDefaultValueOperation value => value.Type == null
            ? ErrorExpr()
            : DefaultValue(value.Type, value.Syntax.GetLocation()),
        IDeclarationExpressionOperation declaration => LowerExpr(declaration.Expression),
        IDelegateCreationOperation creation => LowerDelegateCreation(creation),
        IConditionalAccessOperation access => LowerConditionalAccess(access),
        IConditionalAccessInstanceOperation => _accessReceivers.Peek()(),
        // Roslyn translates a query into the chain of Select, Where, SelectMany,
        // OrderBy, GroupBy and Join calls that it means. Lowering that chain is
        // the whole job: the lambdas, and the transparent identifiers that
        // carry range variables between them, are ordinary operations.
        ITranslatedQueryOperation query => LowerExpr(query.Operation),
        IAnonymousObjectCreationOperation anonymous => LowerAnonymousCreation(anonymous),
        _ => UnsupportedExpr(operation)
    };

    private BoundExpr LowerStackAllocation(IOperation operation)
    {
        var model = _compilation.GetSemanticModel(operation.Syntax.SyntaxTree);
        if (model.GetTypeInfo(operation.Syntax).ConvertedType is not INamedTypeSymbol
                { Name: "Span" or "ReadOnlySpan", TypeArguments: [var element] } span
            || span.ContainingNamespace.ToDisplayString() != "System" || !element.IsUnmanagedType)
        {
            return UnsupportedExpr(operation);
        }

        var (size, initializer) = operation.Syntax switch
        {
            StackAllocArrayCreationExpressionSyntax { Type: ArrayTypeSyntax array } explicitAllocation =>
                (array.RankSpecifiers[0].Sizes[0], explicitAllocation.Initializer),
            ImplicitStackAllocArrayCreationExpressionSyntax implicitAllocation =>
                ((ExpressionSyntax?)null, implicitAllocation.Initializer),
            _ => ((ExpressionSyntax?)null, (InitializerExpressionSyntax?)null)
        };
        var arrayType = _compilation.CreateArrayTypeSymbol(element);
        var boundArray = new BoundNewArray
        {
            Type = MapType(arrayType, operation.Syntax.GetLocation()),
            ElementType = MapType(element, operation.Syntax.GetLocation()),
            Size = size is not (null or OmittedArraySizeExpressionSyntax) && model.GetOperation(size) is { } count
                ? LowerExpr(count)
                : Number(initializer?.Expressions.Count ?? 0),
            Site = Site(operation.Syntax),
            IsStackAllocated = true
        };
        if (initializer != null)
        {
            foreach (var item in initializer.Expressions)
            {
                if (model.GetOperation(item) is not { } value)
                {
                    return UnsupportedExpr(operation);
                }

                var lowered = LowerExpr(value);
                boundArray.Initializers.Add(lowered.Type == boundArray.ElementType ? lowered
                    : new BoundConversion { Operand = lowered, Type = boundArray.ElementType });
            }
        }

        var constructor = span.InstanceConstructors.FirstOrDefault(candidate =>
            candidate.Parameters is [{ Type: IArrayTypeSymbol }]);
        var mapped = constructor == null ? null : MapMethod(constructor, operation.Syntax.GetLocation());
        if (mapped == null)
        {
            return UnsupportedExpr(operation);
        }

        return new BoundNewObject { Type = mapped.Owner, Ctor = mapped, Arguments = [boundArray], Site = boundArray.Site };
    }

    private BoundExpr LowerTypeTest(IIsTypeOperation test)
    {
        var operand = LowerExpr(test.ValueOperand);
        var type = MapType(test.TypeOperand, test.Syntax.GetLocation());
        if (operand.Type.NullableElementType is { } element)
        {
            var input = new BoundPatternInput { Type = operand.Type };
            return Capture(operand, input, type == element || type == _object
                ? HasNullableValue(input)
                : PatternResult(false));
        }

        if (operand.Type.Kind == BoundKind.Struct)
        {
            operand = BoxValue(operand, test.Syntax);
        }

        if (type.Kind == BoundKind.Struct)
        {
            type = StructBox(type).Owner;
        }

        return new BoundIs { Operand = operand, TestType = type, Type = _bool };
    }

    private BoundExpr BoxValue(BoundExpr value, SyntaxNode syntax)
    {
        var box = StructBox(value.Type).Owner;
        return new BoundNewObject
        {
            Type = box,
            Ctor = box.Methods[0],
            Arguments = [value],
            Site = Site(syntax)
        };
    }

    private BoundExpr LowerLiteral(ILiteralOperation literal) =>
        LowerConstant(literal.ConstantValue.HasValue ? literal.ConstantValue.Value : null, literal.Type, literal.Syntax);

    private BoundExpr LowerConstant(object? value, ITypeSymbol? roslynType, SyntaxNode syntax)
    {
        if (value == null)
        {
            var nullType = roslynType == null || roslynType.TypeKind == RoslynKind.Error
                ? _null
                : MapType(roslynType, syntax.GetLocation());
            return new BoundLiteral { Type = nullType == _error ? _null : nullType, LitKind = LiteralKind.Null };
        }

        var type = MapType(roslynType, syntax.GetLocation());
        if (type == _error)
        {
            return ErrorExpr();
        }

        return value switch
        {
            bool boolean => new BoundLiteral { Type = _bool, LitKind = LiteralKind.Bool, BoolValue = boolean },
            char character => new BoundLiteral { Type = _char, LitKind = LiteralKind.Char, IntValue = character },
            string text => new BoundLiteral
            {
                Type = _string,
                LitKind = LiteralKind.String,
                StringValue = text,
                Site = Site(syntax)
            },
            decimal number => DecimalConstant(number),
            float number => new BoundLiteral { Type = _float, LitKind = LiteralKind.Float, FloatValue = number },
            double number => new BoundLiteral { Type = _double, LitKind = LiteralKind.Double, FloatValue = number },
            ulong number => new BoundLiteral { Type = type, LitKind = LiteralKind.ULong, IntValue = unchecked((long)number) },
            long number => new BoundLiteral { Type = type, LitKind = LiteralKind.Long, IntValue = number },
            uint number => new BoundLiteral { Type = type, LitKind = LiteralKind.UInt, IntValue = number },
            _ => new BoundLiteral
            {
                Type = type,
                LitKind = LiteralKind.Int,
                IntValue = Convert.ToInt64(value)
            }
        };
    }

    private BoundExpr LocalRef(ILocalSymbol symbol)
    {
        if (CaptureReference(symbol) is { } capture)
        {
            return capture;
        }

        var local = Local(symbol);
        return new BoundLocal { Symbol = local, Type = local.Type };
    }

    private LocalSymbol Local(ILocalSymbol symbol)
    {
        if (_locals.TryGetValue(symbol, out var existing))
        {
            return existing;
        }

        var created = new LocalSymbol
        {
            Name = symbol.Name,
            Type = MapType(symbol.Type, symbol.Locations.FirstOrDefault()),
            Id = _localId++
        };
        _locals[symbol] = created;
        _methodLocals.Add(created);
        return created;
    }

    private BoundExpr ParameterRef(IParameterSymbol parameter, bool useCapture = true)
    {
        if (useCapture && CaptureReference(parameter) is { } capture)
        {
            return capture;
        }

        // The generated step has no parameters. The source parameters are locals.
        var iterator = _iterator != null && _currentMethod == _iterator.Step ? _iterator : null;
        var async = CurrentAsync;
        var owner = iterator?.Method ?? async?.Method ?? _currentMethod;
        var symbol = owner.Parameters.FirstOrDefault(candidate => candidate.Index == parameter.Ordinal)
            ?? owner.Parameters.FirstOrDefault(candidate => candidate.Name == parameter.Name);
        if (symbol == null)
        {
            Report(parameter.Locations.FirstOrDefault(), $"unknown parameter '{parameter.Name}'", "ARC2002");
            return ErrorExpr();
        }

        if ((iterator?.Parameters ?? async?.Parameters) is { } parameters)
        {
            var local = parameters[symbol];
            return new BoundLocal { Symbol = local, Type = local.Type };
        }

        return new BoundParam { Symbol = symbol, Type = symbol.Type, ByRef = symbol.RefKind != RefKind.None };
    }

    private BoundExpr LowerField(IFieldReferenceOperation operation)
    {
        if (operation.Field.HasConstantValue)
        {
            return LowerConstant(operation.Field.ConstantValue, operation.Type, operation.Syntax);
        }

        var field = MapField(operation.Field, operation.Syntax.GetLocation());
        if (field == null)
        {
            Report(operation.Syntax, $"unknown field '{operation.Field.Name}'", "ARC2002");
            return ErrorExpr();
        }

        BoundExpr? receiver = null;
        if (!field.IsStatic)
        {
            receiver = operation.Instance == null
                ? SourceReceiver()
                : LowerExpr(operation.Instance);
        }

        return new BoundFieldAccess { Receiver = receiver, Field = field, Type = field.Type };
    }

    private BoundExpr LowerProperty(IPropertyReferenceOperation operation)
    {
        var property = operation.Property;
        if (LowerReflectionProperty(operation) is { } reflection)
        {
            return reflection;
        }

        if (property.IsStatic && property.Name == "NewLine" && property.ContainingType.ToDisplayString() == "System.Environment")
        {
            return StringOperation(StringOp.NewLine, _string, null, []);
        }

        if (property.IsStatic && property.Name == "CurrentManagedThreadId" && property.ContainingType.ToDisplayString() == "System.Environment")
        {
            return new BoundNativeIoCall
            {
                Name = "Parallel_CurrentThreadIdI32",
                Arguments = [],
                Type = _int
            };
        }

        if (property.IsStatic && property.Name == "CurrentDirectory" && property.ContainingType.ToDisplayString() == "System.Environment")
        {
            return CallDirectoryCurrent("GetCurrentDirectory", []);
        }

        if (property.IsIndexer && property.ContainingType.SpecialType == SpecialType.System_String)
        {
            return StringOperation(StringOp.Index, _char, LowerExpr(operation.Instance!),
                operation.Arguments.Select(argument => LowerExpr(argument.Value)).ToList());
        }

        if (property.Name == "Length"
            && (property.ContainingType.SpecialType == SpecialType.System_String
                || operation.Instance?.Type is IArrayTypeSymbol))
        {
            var receiver = operation.Instance == null ? ErrorExpr() : LowerExpr(operation.Instance);
            return new BoundLength
            {
                Receiver = receiver,
                IsString = property.ContainingType.SpecialType == SpecialType.System_String,
                Type = _int
            };
        }

        if (property.GetMethod == null)
        {
            Report(operation.Syntax, $"'{property.Name}' has no getter", "ARC2001");
            return ErrorExpr();
        }

        var getter = MapMethod(property.GetMethod, operation.Syntax.GetLocation(), operation.ConstrainedToType);
        if (getter == null)
        {
            Report(operation.Syntax, $"'{operation.Instance?.Type?.ToDisplayString() ?? property.ContainingType.Name}' has no member '{property.Name}'", "ARC2002");
            return ErrorExpr();
        }

        BoundExpr? instance = null;
        if (!getter.IsStatic)
        {
            instance = operation.Instance == null ? SourceReceiver() : LowerExpr(operation.Instance);
        }

        return BindMemberCall(instance, getter, LowerArguments(operation.Arguments, getter));
    }

    private BoundExpr LowerInvocation(IInvocationOperation call)
    {
        var target = call.TargetMethod;
        if (LowerReflectionCall(call) is { } reflection)
        {
            return reflection;
        }

        if (LowerJsonSerializerCall(call) is { } json)
        {
            return json;
        }

        if (target.Name == "RequireExactArrayType" && call.Syntax.SyntaxTree.FilePath == "corelib/Memory.cs"
            && target.DeclaringSyntaxReferences.FirstOrDefault()?.SyntaxTree.FilePath == "corelib/Memory.cs")
        {
            var array = LowerExpr(call.Arguments[0].Value);
            return new BoundArrayExactTypeCheck { Array = array, ElementType = array.Type.ElementType!, Type = _void };
        }

        if (target.ContainingType.ToDisplayString() == "System.Net.NativeNet"
            && call.Syntax.SyntaxTree.FilePath.StartsWith("corelib/Net/", StringComparison.Ordinal))
        {
            var args = new List<BoundExpr>(call.Arguments.Length);
            foreach (var arg in call.Arguments)
            {
                args.Add(LowerExpr(arg.Value));
            }

            return new BoundNativeIoCall
            {
                Name = "Net_" + target.Name,
                Arguments = args,
                Type = MapType(target.ReturnType)
            };
        }

        if (target.ContainingType.ToDisplayString() == "System.IO.NativeIO"
            && target.Name != "ThrowForError"
            && call.Syntax.SyntaxTree.FilePath.StartsWith("corelib/IO/", StringComparison.Ordinal))
        {
            var args = new List<BoundExpr>(call.Arguments.Length);
            foreach (var arg in call.Arguments)
            {
                args.Add(LowerExpr(arg.Value));
            }

            return new BoundNativeIoCall
            {
                Name = target.Name,
                Arguments = args,
                Type = MapType(target.ReturnType)
            };
        }

        if (target.ContainingType.ToDisplayString() == "System.Diagnostics.NativeTime"
            && call.Syntax.SyntaxTree.FilePath.StartsWith("corelib/", StringComparison.Ordinal))
        {
            return new BoundNativeIoCall
            {
                Name = "Time_" + target.Name,
                Arguments = [],
                Type = MapType(target.ReturnType)
            };
        }

        if (target.ContainingType.ToDisplayString() == "System.Threading.Interlocked"
            && target.Name is "Add" or "Exchange" or "CompareExchange" or "Read")
        {
            var args = new List<BoundExpr>(call.Arguments.Length);
            foreach (var arg in call.Arguments)
            {
                args.Add(LowerExpr(arg.Value));
            }

            var suffix = target.ReturnType.SpecialType == SpecialType.System_Int64 ? "I64" : "I32";
            return new BoundNativeIoCall
            {
                Name = "Interlocked_" + target.Name + "_" + suffix,
                Arguments = args,
                Type = MapType(target.ReturnType)
            };
        }

        if (target.ContainingType.ToDisplayString() == "System.Threading.Volatile"
            && target.Name is "Read" or "Write")
        {
            var args = new List<BoundExpr>(call.Arguments.Length);
            foreach (var arg in call.Arguments)
            {
                args.Add(LowerExpr(arg.Value));
            }

            var location = args[0] is BoundByRefArg byRef ? byRef.Lvalue.Type : args[0].Type;
            var suffix = location.IsReferenceType || location == _string ? "Ptr"
                : location == _long ? "I64"
                : "I32";
            return new BoundNativeIoCall
            {
                Name = "Volatile_" + target.Name + "_" + suffix,
                Arguments = args,
                Type = MapType(target.ReturnType)
            };
        }

        if (target.ContainingType.ToDisplayString() == "System.Threading.NativeMonitor"
            && call.Syntax.SyntaxTree.FilePath.StartsWith("corelib/", StringComparison.Ordinal))
        {
            var args = new List<BoundExpr>(call.Arguments.Length);
            foreach (var arg in call.Arguments)
            {
                args.Add(LowerExpr(arg.Value));
            }

            return new BoundNativeIoCall
            {
                Name = "Monitor_" + target.Name,
                Arguments = args,
                Type = MapType(target.ReturnType)
            };
        }

        if (target.ContainingType.ToDisplayString() == "System.Threading.NativeParallel"
            && call.Syntax.SyntaxTree.FilePath.StartsWith("corelib/", StringComparison.Ordinal))
        {
            var args = new List<BoundExpr>(call.Arguments.Length);
            foreach (var arg in call.Arguments)
            {
                args.Add(LowerExpr(arg.Value));
            }

            return new BoundNativeIoCall
            {
                Name = "Parallel_" + target.Name,
                Arguments = args,
                Type = MapType(target.ReturnType)
            };
        }

        if (target.MethodKind == MethodKind.LocalFunction)
        {
            return LowerLocalFunctionCall(call);
        }

        if (IsElementEquality(target))
        {
            return LowerElementCall(call);
        }

        if (IsConsole(target))
        {
            if (target.Name == "ReadLine")
            {
                return StringOperation(StringOp.ReadLine, _string, null, []);
            }

            return LowerConsole(call);
        }

        if (target.Name == "GetEnvironmentVariable" && target.ContainingType.ToDisplayString() == "System.Environment")
        {
            return StringOperation(StringOp.GetEnvironmentVariable, _string, null, [LowerExpr(call.Arguments[0].Value)]);
        }

        if (call.Instance is IPropertyReferenceOperation stream
            && stream.Property.ContainingType.ToDisplayString() == "System.Console")
        {
            if (stream.Property.Name == "In" && target.Name == "ReadLine")
            {
                return StringOperation(StringOp.ReadLine, _string, null, []);
            }

            if (stream.Property.Name is "Out" or "Error" && target.Name is "Write" or "WriteLine")
            {
                return LowerConsole(call, standardError: stream.Property.Name == "Error");
            }
        }

        if (IsConcat(target) && call.Syntax is BinaryExpressionSyntax)
        {
            return LowerConcat(call);
        }

        if (IsWeakReference(target.ContainingType))
        {
            return LowerWeakCall(call);
        }

        if (IsGc(target))
        {
            return LowerGc(call);
        }

        if (LowerStringCall(call) is { } text)
        {
            return text;
        }

        if (LowerTextCall(call) is { } extraText)
        {
            return extraText;
        }

        if (LowerArrayCall(call) is { } arrayCall)
        {
            return arrayCall;
        }

        if (LowerLinqTypeOperator(call) is { } linqType)
        {
            return linqType;
        }

        if (LowerNumericCall(call) is { } numeric)
        {
            return numeric;
        }

        if (target.ContainingType.SpecialType == SpecialType.System_Object
            || IsStringMember(target) && target.Name != "Length")
        {
            Report(call.Syntax, $"'{target.ContainingType.Name}.{target.Name}' is not supported", DiagnosticCatalog.UnsupportedConstructId);
            return ErrorExpr();
        }

        if (call.ConstrainedToType != null && target is { IsStatic: true, IsGenericMethod: true, ContainingType.TypeKind: RoslynKind.Interface })
        {
            Report(call.Syntax, "generic static abstract and static virtual methods are not supported",
                DiagnosticCatalog.UnsupportedConstructId);
            return ErrorExpr();
        }

        var method = MapMethod(target, call.Syntax.GetLocation(), call.ConstrainedToType);
        if (method == null)
        {
            Report(call.Syntax, $"'{target.ContainingType.Name}' has no method '{target.Name}'", "ARC2002");
            return ErrorExpr();
        }

        BoundExpr? receiver = null;
        if (!method.IsStatic)
        {
            receiver = call.Instance == null ? SourceReceiver() : LowerExpr(call.Instance);
        }

        var arguments = LowerArguments(call.Arguments, method);
        if (call.Instance?.Syntax is BaseExpressionSyntax)
        {
            // A base call selects the declared implementation even when the
            // receiver is held in a generated closure or state machine.
            return new BoundCall { Receiver = receiver, Method = method, Arguments = arguments, Type = method.ReturnType };
        }

        if ((target.ReturnsByRef || target.ReturnsByRefReadonly) && !method.ReturnsManagedReference)
        {
            return UnsupportedExpr(call);
        }

        return BindMemberCall(receiver, method, arguments);
    }

    private BoundCall BindMemberCall(BoundExpr? receiver, MethodSymbol method, List<BoundExpr> arguments)
    {
        var interfaceCall = false;
        var selector = 0;
        if (_dispatchRoots.TryGetValue(method, out var dispatchRoot))
        {
            interfaceCall = true;
            selector = _selectors[dispatchRoot];
        }
        else if (method.Owner.Kind == BoundKind.Interface && !method.IsStatic)
        {
            if (receiver != null
                && receiver.Type.Kind is BoundKind.Class or BoundKind.Struct
                && _selectors.TryGetValue(method, out selector)
                && receiver.Type.InterfaceImpl.TryGetValue(selector, out var implementation))
            {
                // A constraint such as `where U : IValue<T>` binds the call to
                // the interface method. The class that satisfies it has the body.
                method = implementation;
            }
            else
            {
                interfaceCall = true;
                _selectors.TryGetValue(method, out selector);
            }
        }

        return new BoundCall
        {
            Receiver = receiver,
            Method = method,
            Arguments = arguments,
            Type = method.ReturnType,
            Interface = interfaceCall,
            Selector = selector,
            Virtual = !interfaceCall && (method.IsVirtual || method.IsOverride)
        };
    }

    private BoundExpr LowerConsole(IInvocationOperation call, bool standardError = false)
    {
        var which = call.TargetMethod.Name == "Write" ? ConsoleKind.Write : ConsoleKind.WriteLine;
        if (call.TargetMethod.Name is not ("Write" or "WriteLine"))
        {
            Report(call.Syntax, $"Console has no method '{call.TargetMethod.Name}'", "ARC2001");
            return ErrorExpr();
        }

        if (call.Arguments.Length == 0)
        {
            return new BoundConsoleCall { Which = which, Type = _void, StandardError = standardError };
        }

        if (call.Arguments.Length != 1)
        {
            Report(call.Syntax, "Console.Write/WriteLine takes 0 or 1 argument", "ARC2001");
        }

        var argument = call.Arguments.Length > 0 ? LowerExpr(UnwrapBoxing(call.Arguments[0].Value)) : null;
        if (argument?.Type.ToStringOverride is { } toString)
        {
            argument = new BoundCall { Receiver = argument, Method = toString, Type = _string };
        }

        if (argument is { Type: { Kind: BoundKind.Class } classType } && classType != _object && classType != _null
            && argument is not BoundLiteral)
        {
            argument = ObjectText(argument);
        }

        if (argument?.Type is { } type && (type.Kind == BoundKind.Enum
            || type.IsReferenceType && type != _string && argument is not BoundLiteral { LitKind: LiteralKind.Null }))
        {
            return UnsupportedExpr(call);
        }

        if (argument is BoundLiteral { LitKind: LiteralKind.Null } literal)
        {
            literal.Type = _string;
        }

        return new BoundConsoleCall { Which = which, Argument = argument, Type = _void, StandardError = standardError };
    }

    private BoundExpr LowerConcat(IInvocationOperation call)
    {
        var parts = new List<BoundExpr>();
        foreach (var argument in call.Arguments)
        {
            if (argument.Value is IArrayCreationOperation array && array.Initializer != null)
            {
                foreach (var element in array.Initializer.ElementValues)
                {
                    parts.Add(StringOperand(LowerExpr(UnwrapBoxing(element)), element.Syntax));
                }
            }
            else
            {
                parts.Add(StringOperand(LowerExpr(UnwrapBoxing(argument.Value)), argument.Syntax));
            }
        }

        return JoinText(parts, call.Syntax);
    }

    private BoundExpr JoinText(List<BoundExpr> parts, SyntaxNode syntax)
    {
        if (parts.Count == 0)
        {
            return new BoundLiteral { Type = _string, LitKind = LiteralKind.String, StringValue = "", Site = Site(syntax) };
        }

        var folded = parts[0];
        for (var i = 1; i < parts.Count; i++)
        {
            folded = new BoundBinary
            {
                Op = OperatorKind.Plus,
                Kind = BinKind.StrConcat,
                Left = folded,
                Right = parts[i],
                Type = _string
            };
        }

        return folded;
    }

    private BoundExpr LowerWeakCall(IInvocationOperation call)
    {
        var receiver = call.Instance == null ? ErrorExpr() : LowerExpr(call.Instance);
        if (call.TargetMethod.Name == "TryGetTarget")
        {
            if (call.Arguments.Length != 1)
            {
                Report(call.Syntax, "TryGetTarget expects a single 'out' argument", "ARC2001");
                return ErrorExpr();
            }

            var target = LValue(call.Arguments[0].Value);
            return new BoundWeakRefTryGet { WeakRef = receiver, OutTarget = target, Type = _bool };
        }

        if (call.TargetMethod.Name == "SetTarget")
        {
            if (call.Arguments.Length != 1)
            {
                Report(call.Syntax, "SetTarget(target) takes one argument", "ARC2001");
                return ErrorExpr();
            }

            return new BoundWeakRefSet
            {
                WeakRef = receiver,
                Target = LowerExpr(call.Arguments[0].Value),
                Type = _void
            };
        }

        Report(call.Syntax, $"WeakReference<T> has no method '{call.TargetMethod.Name}'", "ARC2001");
        return ErrorExpr();
    }

    private BoundExpr LowerGc(IInvocationOperation call)
    {
        switch (call.TargetMethod.Name)
        {
            case "SuppressFinalize" when call.Arguments.Length == 1:
            {
                var target = LowerExpr(call.Arguments[0].Value);
                if (!target.Type.IsReferenceType && target.Type != _error)
                {
                    Report(call.Syntax, "GC.SuppressFinalize takes a reference: a value type would have to be boxed", DiagnosticCatalog.UnsupportedConstructId);
                    return ErrorExpr();
                }

                return new BoundGcCall { Which = GcKind.SuppressFinalize, Argument = target, Type = _void };
            }
            case "Collect" when call.Arguments.Length == 0:
                Report(call.Syntax, DiagnosticCatalog.GcCollectMessage, DiagnosticCatalog.ArcClrDisagreementId, DiagnosticSeverity.Info);
                return new BoundGcCall { Which = GcKind.Collect, Type = _void };
            case "WaitForPendingFinalizers" when call.Arguments.Length == 0:
                Report(call.Syntax, DiagnosticCatalog.GcWaitMessage, DiagnosticCatalog.ArcClrDisagreementId, DiagnosticSeverity.Info);
                return new BoundGcCall { Which = GcKind.WaitForPendingFinalizers, Type = _void };
            case "ReRegisterForFinalize":
                Report(call.Syntax, DiagnosticCatalog.GcReRegisterMessage, DiagnosticCatalog.UnsupportedConstructId);
                return ErrorExpr();
        }

        Report(call.Syntax, $"GC.{call.TargetMethod.Name} is not supported", DiagnosticCatalog.UnsupportedConstructId);
        return ErrorExpr();
    }

    private BoundExpr LowerTypeParameterCreation(ITypeSymbol? type, SyntaxNode syntax)
    {
        var concrete = MapType(type, syntax.GetLocation());
        if (concrete.Kind is BoundKind.Primitive or BoundKind.Enum or BoundKind.String)
        {
            return DefaultValue(concrete);
        }

        var parameterless = concrete.Methods.FirstOrDefault(method => method.IsConstructor && method.Parameters.Count == 0);
        return new BoundNewObject
        {
            Ctor = parameterless,
            Type = concrete,
            Site = Site(syntax)
        };
    }

    private BoundExpr LowerCreation(IObjectCreationOperation creation)
    {
        if (creation.Type is ITypeParameterSymbol || creation.Constructor?.ContainingType.TypeKind == RoslynKind.TypeParameter)
        {
            if (creation.Initializer != null)
            {
                return UnsupportedExpr(creation);
            }

            return LowerTypeParameterCreation(creation.Type, creation.Syntax);
        }

        var type = MapType(creation.Type, creation.Syntax.GetLocation());
        if (type.Kind is BoundKind.Primitive or BoundKind.Enum)
        {
            return DefaultValue(type);
        }

        if (type.Kind == BoundKind.WeakRef)
        {
            var target = creation.Arguments.Length == 1 ? LowerExpr(creation.Arguments[0].Value) : ErrorExpr();
            return new BoundWeakRefNew { Target = target, Type = type, Site = Site(creation.Syntax) };
        }

        if (type == _decimal)
        {
            return creation.Arguments.Length switch
            {
                0 => DefaultValue(type),
                1 => DecimalConversion(LowerExpr(creation.Arguments[0].Value), type) ?? UnsupportedExpr(creation),
                _ => UnsupportedExpr(creation)
            };
        }

        if (type.IsAbstract)
        {
            Report(creation.Syntax, $"cannot instantiate abstract class '{type.Name}'", "ARC2012");
            return ErrorExpr();
        }

        if (type.Kind is not (BoundKind.Class or BoundKind.Struct))
        {
            Report(creation.Syntax, $"cannot instantiate '{type.Name}'", "ARC2001");
            return ErrorExpr();
        }

        MethodSymbol? ctor = null;
        _usesObjectAllocation |= type == _object;
        if (creation.Constructor != null
            && (!creation.Constructor.IsImplicitlyDeclared || type.Kind == BoundKind.Class)
            && creation.Constructor.ContainingType.SpecialType != SpecialType.System_Object)
        {
            ctor = MapMethod(creation.Constructor, creation.Syntax.GetLocation());
        }

        BoundExpr created = new BoundNewObject
        {
            Ctor = ctor,
            Arguments = ctor == null ? [] : LowerArguments(creation.Arguments, ctor),
            Type = type,
            Site = Site(creation.Syntax)
        };

        if (creation.Initializer == null)
        {
            return created;
        }

        if (creation.Initializer.Syntax.IsKind(SyntaxKind.CollectionInitializerExpression))
        {
            Report(creation.Initializer.Syntax, "collection initialisers are not supported: call 'Add' after 'new'",
                DiagnosticCatalog.UnsupportedConstructId);
            return created;
        }

        if (type.Kind == BoundKind.Struct)
        {
            Report(creation.Initializer.Syntax, "object initialisers on structs are not supported: assign the fields after 'new'",
                DiagnosticCatalog.UnsupportedConstructId);
            return created;
        }

        return LowerInitialised(created, creation.Initializer);
    }

    // The new object is held once, every member initialiser runs against it in
    // source order, and the object is the value of the whole expression. An
    // initialiser's implicit receiver is that held object.
    private BoundExpr LowerInitialised(BoundExpr created, IObjectOrCollectionInitializerOperation initialiser)
    {
        var input = new BoundPatternInput { Type = created.Type };
        var effects = new List<BoundExpr>();
        _initialiserTargets.Push(input);
        AppendMemberInitialisers(effects, initialiser);
        _initialiserTargets.Pop();
        return Capture(created, input, new BoundSequence { Effects = effects, Value = input, Type = created.Type });
    }

    private void AppendMemberInitialisers(List<BoundExpr> effects, IObjectOrCollectionInitializerOperation initialiser)
    {
        foreach (var item in initialiser.Initializers)
        {
            switch (item)
            {
                case ISimpleAssignmentOperation assignment:
                    effects.Add(LowerExpr(assignment));
                    break;
                case IMemberInitializerOperation { Initializer: { } nested } member
                    when member.InitializedMember.Type is { IsValueType: false }:
                {
                    var current = LowerExpr(member.InitializedMember);
                    var inner = new BoundPatternInput { Type = current.Type };
                    var nestedEffects = new List<BoundExpr>();
                    _initialiserTargets.Push(inner);
                    AppendMemberInitialisers(nestedEffects, nested);
                    _initialiserTargets.Pop();
                    effects.Add(Capture(current, inner,
                        new BoundSequence { Effects = nestedEffects, Value = inner, Type = current.Type }));
                    break;
                }

                default:
                    effects.Add(UnsupportedExpr(item));
                    break;
            }
        }
    }

    private BoundExpr LowerArray(IArrayCreationOperation array) => LowerArray(array, isParams: false);

    private BoundExpr LowerArray(IArrayCreationOperation array, bool isParams)
    {
        if (array.DimensionSizes.Length != 1)
        {
            Report(array.Syntax, "jagged and multidimensional arrays are not supported", DiagnosticCatalog.UnsupportedConstructId);
            return ErrorExpr();
        }

        if (array.Initializer != null && !isParams)
        {
            Report(array.Syntax, "array initialisers are not supported", DiagnosticCatalog.UnsupportedConstructId);
            return ErrorExpr();
        }

        var type = MapType(array.Type, array.Syntax.GetLocation());
        var element = type.ElementType ?? _error;
        return new BoundNewArray
        {
            ElementType = element,
            Size = LowerExpr(array.DimensionSizes[0]),
            Initializers = array.Initializer?.ElementValues.Select(LowerExpr).ToList() ?? [],
            Type = type,
            Site = Site(array.Syntax)
        };
    }

    private BoundExpr LowerElement(IArrayElementReferenceOperation element)
    {
        var receiver = LowerExpr(element.ArrayReference);
        if (element.Indices.Length != 1)
        {
            Report(element.Syntax, "jagged and multidimensional arrays are not supported", DiagnosticCatalog.UnsupportedConstructId);
            return ErrorExpr();
        }

        return new BoundIndex
        {
            Receiver = receiver,
            Index = LowerExpr(element.Indices[0]),
            Type = receiver.Type.ElementType ?? _error
        };
    }

    private BoundExpr LowerBinary(IBinaryOperation binary)
    {
        if (binary.IsLifted || IsNullableSymbol(binary.LeftOperand.Type) || IsNullableSymbol(binary.RightOperand.Type))
        {
            return LowerLiftedBinary(binary);
        }

        if (binary.OperatorMethod == null
            && (IsDelegateType(binary.LeftOperand.Type) || IsDelegateType(binary.RightOperand.Type)))
        {
            return LowerDelegateBinary(binary);
        }

        // Roslyn gives the built-in decimal operators no method of their own.
        if (binary.OperatorMethod == null && binary.LeftOperand.Type?.SpecialType == SpecialType.System_Decimal
            && DecimalBinaryMethod(binary.OperatorKind) is { } decimalMethod)
        {
            return OperatorCall(decimalMethod, LowerExpr(binary.LeftOperand), LowerExpr(binary.RightOperand));
        }

        if (binary.OperatorMethod is { } method)
        {
            if (binary.IsLifted)
            {
                return UnsupportedExpr(binary);
            }

            return binary.OperatorKind is BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr
                ? LowerConditionalOperator(binary, method)
                : LowerOperator(binary, method, binary.LeftOperand, binary.RightOperand);
        }

        if (binary.OperatorKind is BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr)
        {
            if (CurrentAsync?.Statement is { } statement && HasAwait(binary.RightOperand))
            {
                return LowerAsyncShortCircuit(binary, statement.Prefix);
            }

            return new BoundBinary
            {
                Op = binary.OperatorKind == BinaryOperatorKind.ConditionalAnd ? OperatorKind.AmpAmp : OperatorKind.PipePipe,
                Kind = BinKind.BoolLogic,
                Left = LowerExpr(binary.LeftOperand),
                Right = LowerExpr(binary.RightOperand),
                Type = _bool
            };
        }

        if (binary.OperatorKind is BinaryOperatorKind.Add or BinaryOperatorKind.Concatenate
            && (IsStringSide(binary.LeftOperand) || IsStringSide(binary.RightOperand)))
        {
            var first = LowerExpr(UnwrapBoxing(binary.LeftOperand));
            return new BoundBinary
            {
                Op = OperatorKind.Plus,
                Kind = BinKind.StrConcat,
                Left = PreserveAsyncLeft(binary,
                    StringOperand(first, binary.LeftOperand.Syntax)),
                Right = StringOperand(LowerExpr(UnwrapBoxing(binary.RightOperand)), binary.RightOperand.Syntax),
                Type = _string
            };
        }

        var left = PreserveAsyncLeft(binary, LowerExpr(binary.LeftOperand));
        var right = LowerExpr(binary.RightOperand);
        var op = BinaryToken(binary.OperatorKind);
        if (op is OperatorKind.EqualsEquals or OperatorKind.BangEquals
            && binary.LeftOperand.Type?.SpecialType == SpecialType.System_String
            && binary.RightOperand.Type?.SpecialType == SpecialType.System_String)
        {
            return new BoundBinary { Op = op, Kind = BinKind.StrEq, Left = left, Right = right, Type = _bool };
        }

        if (op is OperatorKind.EqualsEquals or OperatorKind.BangEquals
            && (left.Type.IsReferenceType || right.Type.IsReferenceType || left.Type == _null || right.Type == _null))
        {
            return new BoundBinary { Op = op, Kind = BinKind.RefEq, Left = left, Right = right, Type = _bool };
        }

        var operand = left.Type.Kind == BoundKind.Error ? right.Type : left.Type;
        var compare = op is OperatorKind.Less or OperatorKind.LessEquals or OperatorKind.Greater
            or OperatorKind.GreaterEquals or OperatorKind.EqualsEquals or OperatorKind.BangEquals;
        var representation = left.Type.EnumUnderlyingType ?? right.Type.EnumUnderlyingType;
        if (representation != null)
        {
            return new BoundBinary
            {
                Op = op,
                Kind = compare ? BinKind.IntCmp : BinKind.IntArith,
                IsUnsigned = representation.IsUnsignedInteger,
                IsChecked = binary.IsChecked,
                Left = left,
                Right = right,
                Type = MapType(binary.Type, binary.Syntax.GetLocation())
            };
        }

        var (kind, unsigned) = operand switch
        {
            _ when operand == _bool => (compare ? BinKind.BoolCmp : BinKind.BoolArith, false),
            _ when operand == _double && compare => (BinKind.DoubleCmp, false),
            _ when operand == _float && compare => (BinKind.FloatCmp, false),
            _ when operand == _long || operand == _ulong => compare
                ? (BinKind.LongCmp, operand.IsUnsignedInteger)
                : (BinKind.LongArith, operand.IsUnsignedInteger),
            _ when operand == _double => (BinKind.DoubleArith, false),
            _ when operand == _float => (BinKind.FloatArith, false),
            _ => compare ? (BinKind.IntCmp, operand.IsUnsignedInteger) : (BinKind.IntArith, operand.IsUnsignedInteger)
        };
        return new BoundBinary
        {
            Op = op,
            Kind = kind,
            IsUnsigned = unsigned,
            IsChecked = binary.IsChecked,
            Left = left,
            Right = right,
            Type = compare ? _bool : operand
        };
    }

    private BoundExpr LowerUnary(IUnaryOperation unary)
    {
        if (unary.IsLifted)
        {
            return LowerLiftedUnary(unary);
        }

        if (unary.OperatorMethod == null && unary.OperatorKind == UnaryOperatorKind.Minus
            && unary.Operand.Type?.SpecialType == SpecialType.System_Decimal)
        {
            return OperatorCall(FindDecimalMethod("op_UnaryNegation")!, LowerExpr(unary.Operand));
        }

        if (unary.OperatorMethod is { } method)
        {
            return unary.IsLifted ? UnsupportedExpr(unary) : LowerOperator(unary, method, unary.Operand);
        }

        var operand = LowerExpr(unary.Operand);
        if (unary.OperatorKind == UnaryOperatorKind.Plus)
        {
            return operand;
        }

        if (unary.OperatorKind == UnaryOperatorKind.Not)
        {
            return new BoundUnary { Op = OperatorKind.Bang, Operand = operand, Type = _bool };
        }

        if (unary.OperatorKind == UnaryOperatorKind.BitwiseNegation)
        {
            return new BoundUnary { Op = OperatorKind.Tilde, Operand = operand, Type = operand.Type };
        }

        if (unary.OperatorKind == UnaryOperatorKind.Minus)
        {
            return new BoundUnary { Op = OperatorKind.Minus, Operand = operand, Type = operand.Type, IsChecked = unary.IsChecked };
        }

        return UnsupportedExpr(unary);
    }

    private BoundExpr LowerConversion(IConversionOperation conversion)
    {
        if (!conversion.IsTryCast)
        {
            // The conversion supplies the type that a dynamic member's result
            // must reach, so the access is lowered with it.
            if (conversion.Operand is IDynamicInvocationOperation or IDynamicMemberReferenceOperation)
            {
                return LowerDynamic(conversion.Operand, conversion);
            }

            if (conversion.Operand.Type is IDynamicTypeSymbol && !conversion.Conversion.IsIdentity)
            {
                return LowerFromDynamic(conversion);
            }
        }

        if (conversion.OperatorMethod is { } method)
        {
            var lifted = (IsNullableSymbol(conversion.Type) && !IsNullableSymbol(method.ReturnType))
                || (IsNullableSymbol(conversion.Operand.Type) && !IsNullableSymbol(method.Parameters[0].Type));
            return lifted ? LowerLiftedConversion(conversion, method) : LowerOperator(conversion, method, conversion.Operand);
        }

        if (conversion.Operand is IMethodReferenceOperation reference)
        {
            return NewDelegate(MapType(conversion.Type, conversion.Syntax.GetLocation()), reference, conversion.Syntax);
        }

        if (conversion.IsTryCast)
        {
            var operand = LowerExpr(conversion.Operand);
            var target = MapType(conversion.Type, conversion.Syntax.GetLocation());
            if (target.NullableElementType is { Kind: BoundKind.Struct } && operand.Type.IsReferenceType)
            {
                return LowerNullableUnboxing(operand, target, tryCast: true);
            }

            return target.NullableElementType != null
                ? UnsupportedExpr(conversion)
                : new BoundAs { Operand = operand, TestType = target, Type = target };
        }

        if ((conversion.Operand.Type?.TypeKind == RoslynKind.Enum && conversion.Type?.IsReferenceType == true)
            || (conversion.Type?.TypeKind == RoslynKind.Enum && conversion.Operand.Type?.IsReferenceType == true))
        {
            return UnsupportedExpr(conversion);
        }

        if (conversion.Conversion.IsIdentity)
        {
            return LowerExpr(conversion.Operand);
        }

        var value = LowerExpr(conversion.Operand);
        var type = MapType(conversion.Type, conversion.Syntax.GetLocation());
        if (value.Type == type || type == _error || value.Type == _error)
        {
            return value;
        }

        if ((value.Type == _decimal && type.NullableElementType == null)
            || (type == _decimal && value.Type.NullableElementType == null))
        {
            return DecimalConversion(value, type) ?? UnsupportedExpr(conversion);
        }

        if (value.Type.NullableElementType is { Kind: BoundKind.Struct } && type.IsReferenceType)
        {
            return LowerNullableBoxing(value, type, conversion.Syntax);
        }

        if (type.NullableElementType is { Kind: BoundKind.Struct } && value.Type.IsReferenceType)
        {
            return LowerNullableUnboxing(value, type, tryCast: false);
        }

        if (value.Type.NullableElementType != null || type.NullableElementType != null)
        {
            return LowerNullableConversion(conversion, value, type);
        }

        if (value.Type.Kind == BoundKind.Struct && type.IsReferenceType)
        {
            return new BoundConversion { Operand = BoxValue(value, conversion.Syntax), Type = type };
        }

        if (type.Kind == BoundKind.Struct && value.Type.IsReferenceType)
        {
            return new BoundUnbox { Operand = value, BoxedValue = StructBox(type), Type = type };
        }

        if (value.Type.Kind == BoundKind.Array && type.Kind == BoundKind.Interface
            && conversion.Operand.Type is IArrayTypeSymbol arrayType)
        {
            return ArrayAsSequence(value, arrayType, type, conversion.Syntax);
        }

        if (IsBoxing(conversion))
        {
            return UnsupportedExpr(conversion);
        }

        // An explicit reference conversion can fail at run time. A cast to an
        // interface stays unchecked, because only classes have a type descriptor
        // the runtime can test against.
        var castCheck = conversion.Conversion is { IsReference: true, IsImplicit: false }
            && type.Kind == BoundKind.Class
            && type != _object;
        return new BoundConversion { Operand = value, Type = type, CastCheck = castCheck, IsChecked = conversion.IsChecked };
    }

    private BoundExpr LowerOperator(IOperation operation, IMethodSymbol method, params IOperation[] operands)
    {
        var constrainedTo = operation switch
        {
            IBinaryOperation binary => binary.ConstrainedToType,
            IUnaryOperation unary => unary.ConstrainedToType,
            _ => null
        };
        var mapped = MapMethod(method, operation.Syntax.GetLocation(), constrainedTo);
        if (mapped == null || mapped.IsAbstract || !mapped.IsStatic
            || mapped.Parameters.Any(parameter => parameter.RefKind != RefKind.None))
        {
            return UnsupportedExpr(operation);
        }

        return new BoundCall
        {
            Method = mapped,
            Arguments = operands.Select(LowerExpr).ToList(),
            Type = mapped.ReturnType
        };
    }

    private BoundExpr LowerAssignment(ISimpleAssignmentOperation assignment)
    {
        if (assignment.IsRef)
        {
            var address = LowerExpr(assignment.Value);
            var destination = LowerExpr(assignment.Target);
            if (destination is BoundFieldAccess { Field.IsManagedReference: true }
                    or BoundLocal { Symbol.ManagedOwner: not null }
                && address is BoundLocal or BoundParam or BoundFieldAccess or BoundIndex
                    or BoundCall { Method.ReturnsManagedReference: true } or BoundChoice { IsRef: true })
            {
                return new BoundAssign { Target = destination, Value = address, Type = destination.Type, RebindsReference = true };
            }

            return UnsupportedExpr(assignment);
        }

        if (assignment.Target is IPropertyReferenceOperation { Property.ReturnsByRef: false } property)
        {
            return AssignProperty(property, LowerExpr(assignment.Value), assignment.Syntax);
        }

        var target = LowerExpr(assignment.Target);
        var value = LowerExpr(assignment.Value);
        if (target is BoundParam { Symbol: { Type.IsReferenceType: true, RefKind: RefKind.None } parameter })
        {
            Report(assignment.Syntax, "reassigning a reference-typed parameter is not supported in this first pass", "ARC2001");
            _ = parameter;
        }

        return new BoundAssign { Target = target, Value = value, Type = target.Type == _error ? value.Type : target.Type };
    }

    private BoundExpr? LowerUpdateTarget(IOperation operation)
    {
        if (operation.Syntax.IsKind(SyntaxKind.PointerIndirectionExpression)
            || (operation.Syntax is ElementAccessExpressionSyntax && operation.Kind == OperationKind.None)
            || operation is ILocalReferenceOperation or IParameterReferenceOperation
            or IFieldReferenceOperation or IEventReferenceOperation or IArrayElementReferenceOperation
            or IPropertyReferenceOperation { Property.ReturnsByRef: true }
            or IInvocationOperation { TargetMethod.ReturnsByRef: true })
        {
            return LowerExpr(operation);
        }

        if (operation is not IPropertyReferenceOperation property || property.Property.IsVirtual
            || property.Property.IsOverride || property.Property.IsAbstract || property.Property.IsIndexer
            || property.Property.GetMethod is not { } getter
            || property.Property.SetMethod is not { } setter
            || HasAccessorBody(getter) || HasAccessorBody(setter))
        {
            return null;
        }

        var method = MapMethod(getter, operation.Syntax.GetLocation());
        var field = method?.Owner.Properties.Find(candidate => candidate.Getter == method)?.BackingField;
        if (field == null)
        {
            return null;
        }

        return new BoundFieldAccess
        {
            Type = field.Type,
            Field = field,
            Receiver = field.IsStatic ? null : property.Instance == null
                ? SourceReceiver()
                : LowerExpr(property.Instance)
        };
    }

    // A property or indexer with accessor bodies, or a virtual one, has no
    // address to update. The update reads into a hidden local, applies the
    // ordinary update to that local, and calls the setter with the result.
    // The receiver and the index arguments run once, in C# order.
    private BoundExpr LowerAccessorUpdate(IOperation operation, IPropertyReferenceOperation property,
        Func<BoundExpr, BoundExpr> update)
    {
        var symbol = property.Property;
        if (symbol.GetMethod is not { } getterSymbol || symbol.SetMethod is not { } setterSymbol
            || property.Instance?.Type is { IsValueType: true }
            || MapMethod(getterSymbol, operation.Syntax.GetLocation()) is not { } getter
            || MapMethod(setterSymbol, operation.Syntax.GetLocation()) is not { } setter
            || getter.IsStatic != setter.IsStatic)
        {
            return UnsupportedExpr(operation);
        }

        var effects = new List<BoundExpr>();
        var captures = new List<(BoundExpr Value, BoundPatternInput Input)>();
        BoundPatternInput Hold(BoundExpr value)
        {
            var input = new BoundPatternInput { Type = value.Type };
            captures.Add((value, input));
            return input;
        }

        BoundPatternInput? receiver = null;
        if (!getter.IsStatic)
        {
            receiver = Hold(property.Instance == null
                ? SourceReceiver()
                : LowerExpr(property.Instance));
        }

        var indexes = new List<BoundExpr>();
        foreach (var argument in LowerArguments(property.Arguments, getter))
        {
            if (argument is BoundNamedArgument or BoundByRefArg)
            {
                return UnsupportedExpr(operation);
            }

            indexes.Add(Hold(argument));
        }

        var current = new LocalSymbol { Name = "#current", Id = _localId++, Type = getter.ReturnType };
        var result = new LocalSymbol { Name = "#result", Id = _localId++, Type = getter.ReturnType };
        _methodLocals.Add(current);
        _methodLocals.Add(result);
        BoundLocal Read(LocalSymbol local) => new() { Symbol = local, Type = local.Type };

        var read = BindMemberCall(receiver, getter, [.. indexes]);
        effects.Add(new BoundAssign { Target = Read(current), Value = read, Type = current.Type });
        var updated = update(Read(current));
        effects.Add(new BoundAssign { Target = Read(result), Value = updated, Type = result.Type });
        effects.Add(BindMemberCall(receiver, setter, [.. indexes, Read(current)]));

        BoundExpr body = new BoundSequence { Effects = effects, Value = Read(result), Type = result.Type };
        for (var i = captures.Count - 1; i >= 0; i--)
        {
            body = Capture(captures[i].Value, captures[i].Input, body);
        }

        return body;
    }

    private BoundExpr LowerIncrement(IIncrementOrDecrementOperation operation)
    {
        var target = LowerUpdateTarget(operation.Target);
        if (target == null)
        {
            return operation.Target is IPropertyReferenceOperation property
                ? LowerAccessorUpdate(operation, property, local => LowerIncrementOn(operation, local))
                : UnsupportedExpr(operation);
        }

        return LowerIncrementOn(operation, target);
    }

    private BoundExpr LowerIncrementOn(IIncrementOrDecrementOperation operation, BoundExpr target)
    {
        if (operation.IsLifted)
        {
            return LowerLiftedIncrement(operation, target);
        }

        if (target.Type == _decimal && operation.OperatorMethod == null)
        {
            var name = operation.Kind == OperationKind.Decrement ? "op_Decrement" : "op_Increment";
            return LowerOperatorUpdate(operation, target, FindDecimalMethod(name), null, operation.IsPostfix, false);
        }

        if (operation.OperatorMethod is { } method)
        {
            return LowerOperatorUpdate(operation, target, method, null, operation.IsPostfix, operation.IsChecked);
        }

        if (!(target.Type.IsInteger || target.Type.IsFloat))
        {
            return UnsupportedExpr(operation);
        }

        return new BoundIncrement
        {
            Target = target,
            Type = target.Type,
            IsDecrement = operation.Kind == OperationKind.Decrement,
            IsPostfix = operation.IsPostfix,
            IsChecked = operation.IsChecked
        };
    }

    private BoundExpr LowerCompound(ICompoundAssignmentOperation assignment)
    {
        var target = LowerUpdateTarget(assignment.Target);
        if (target == null)
        {
            return assignment.Target is IPropertyReferenceOperation property
                ? LowerAccessorUpdate(assignment, property, local => LowerCompoundOn(assignment, local))
                : UnsupportedExpr(assignment);
        }

        return LowerCompoundOn(assignment, target);
    }

    private BoundExpr LowerCompoundOn(ICompoundAssignmentOperation assignment, BoundExpr target)
    {
        if (assignment.IsLifted)
        {
            return LowerLiftedCompound(assignment, target);
        }

        // Roslyn gives the built-in decimal operators no method of their own.
        if (target.Type == _decimal && assignment.OperatorMethod == null)
        {
            return LowerOperatorUpdate(assignment, target, DecimalBinaryMethod(assignment.OperatorKind),
                LowerExpr(assignment.Value), false, false);
        }

        if (assignment.OperatorMethod is { } method)
        {
            return LowerOperatorUpdate(assignment, target, method, LowerExpr(assignment.Value), false,
                assignment.IsChecked, assignment.InConversion, assignment.OutConversion);
        }

        if (target.Type.IsDelegate && assignment.OperatorKind is BinaryOperatorKind.Add or BinaryOperatorKind.Subtract)
        {
            return LowerDelegateCompound(assignment, target);
        }

        if (target.Type == _string && assignment.OperatorKind == BinaryOperatorKind.Add)
        {
            if (target is BoundParam { Symbol.RefKind: RefKind.None })
            {
                Report(assignment.Syntax, "reassigning a reference-typed parameter is not supported", "ARC2001");
                return ErrorExpr();
            }

            var value = LowerExpr(UnwrapBoxing(assignment.Value));
            if (value.Type != _string && !(value.Type.IsInteger || value.Type.IsFloat || value.Type == _bool)
                && value is not BoundLiteral { LitKind: LiteralKind.Null })
            {
                return UnsupportedExpr(assignment);
            }

            return new BoundStringCompound { Target = target, Right = value, Type = _string };
        }

        if (assignment.OperatorKind is not (BinaryOperatorKind.Add or BinaryOperatorKind.Subtract
            or BinaryOperatorKind.Multiply or BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder
            or BinaryOperatorKind.And or BinaryOperatorKind.Or or BinaryOperatorKind.ExclusiveOr
            or BinaryOperatorKind.LeftShift or BinaryOperatorKind.RightShift or BinaryOperatorKind.UnsignedRightShift))
        {
            return UnsupportedExpr(assignment);
        }

        var operand = LowerExpr(assignment.Value);
        if (!(target.Type.IsInteger || target.Type.IsFloat || target.Type == _bool)
            || !(operand.Type.IsInteger || operand.Type.IsFloat || operand.Type == _bool))
        {
            return UnsupportedExpr(assignment);
        }

        var isShift = assignment.OperatorKind is BinaryOperatorKind.LeftShift
            or BinaryOperatorKind.RightShift or BinaryOperatorKind.UnsignedRightShift;
        var operationType = isShift
            ? (target.Type == _uint || target.Type == _long || target.Type == _ulong ? target.Type : _int)
            : ArithmeticType(target.Type, operand.Type);
        return new BoundNumericCompound
        {
            Target = target,
            Right = operand,
            Type = target.Type,
            OperationType = operationType,
            Op = BinaryToken(assignment.OperatorKind),
            IsChecked = assignment.IsChecked
        };
    }

    private BoundExpr LowerOperatorUpdate(IOperation operation, BoundExpr target, IMethodSymbol method,
        BoundExpr? right, bool postfix, bool isChecked, CommonConversion incoming = default, CommonConversion outgoing = default) =>
        LowerOperatorUpdate(operation, target, MapMethod(method, operation.Syntax.GetLocation()), right, postfix, isChecked,
            incoming, outgoing);

    private BoundExpr LowerOperatorUpdate(IOperation operation, BoundExpr target, MethodSymbol? mapped,
        BoundExpr? right, bool postfix, bool isChecked, CommonConversion incoming = default, CommonConversion outgoing = default)
    {
        if (mapped == null || mapped.IsAbstract || mapped.Parameters.Any(parameter => parameter.RefKind != RefKind.None))
        {
            return UnsupportedExpr(operation);
        }

        if (target is BoundParam { Symbol: { RefKind: RefKind.None, Type.IsReferenceType: true } })
        {
            Report(operation.Syntax, "reassigning a reference-typed parameter is not supported", "ARC2001");
            return ErrorExpr();
        }

        BoundExpr Convert(BoundExpr value, TypeSymbol type, CommonConversion conversion)
        {
            if (conversion.MethodSymbol is { } conversionMethod)
            {
                var implementation = MapMethod(conversionMethod, operation.Syntax.GetLocation());
                if (implementation == null)
                {
                    return UnsupportedExpr(operation);
                }

                value = new BoundCall { Type = implementation.ReturnType, Method = implementation, Arguments = [value] };
            }

            return value.Type == type
                ? value
                : NumericConversion(value, type, isChecked);
        }

        var input = new BoundPatternInput { Type = target.Type };
        var arguments = new List<BoundExpr> { Convert(input, mapped.Parameters[0].Type, incoming) };
        if (right != null)
        {
            arguments.Add(Convert(right, mapped.Parameters[1].Type, default));
        }

        var call = new BoundCall { Type = mapped.ReturnType, Method = mapped, Arguments = arguments };
        return new BoundOperatorUpdate
        {
            Target = target, Type = target.Type, Input = input, Result = Convert(call, target.Type, outgoing), IsPostfix = postfix
        };
    }

    private TypeSymbol ArithmeticType(TypeSymbol left, TypeSymbol right)
    {
        if (left.EnumUnderlyingType != null)
        {
            return left.EnumUnderlyingType;
        }

        if (left == _bool)
        {
            return _bool;
        }

        if (left == _double || right == _double)
        {
            return _double;
        }

        if (left == _float || right == _float)
        {
            return _float;
        }

        if (left == _ulong || right == _ulong)
        {
            return _ulong;
        }

        if (left == _long || right == _long)
        {
            return _long;
        }

        if (left == _uint || right == _uint)
        {
            return left.IsUnsignedInteger && right.IsUnsignedInteger ? _uint : _long;
        }

        return _int;
    }

    private BoundExpr AssignProperty(IPropertyReferenceOperation property, BoundExpr value, SyntaxNode syntax)
    {
        if (property.Property.IsStatic && property.Property.Name == "CurrentDirectory"
            && property.Property.ContainingType.ToDisplayString() == "System.Environment")
        {
            var directorySetter = CallDirectoryCurrent("SetCurrentDirectory", [value]);
            return new BoundSequence { Effects = [directorySetter], Value = value, Type = value.Type };
        }

        if (property.Property.SetMethod == null)
        {
            var getter = property.Property.GetMethod == null
                ? null
                : MapMethod(property.Property.GetMethod, syntax.GetLocation());
            var backing = getter?.Owner.Properties.Find(candidate => candidate.Getter == getter)?.BackingField;
            if (_currentMethod.IsConstructor && backing != null && backing.Owner == _currentType
                && property.Instance is IInstanceReferenceOperation instance)
            {
                var target = new BoundFieldAccess
                {
                    Receiver = LowerExpr(instance),
                    Field = backing,
                    Type = backing.Type
                };
                return new BoundAssign { Target = target, Value = value, Type = backing.Type };
            }

            Report(syntax, $"get-only property '{property.Property.Name}' cannot be assigned", "ARC2001");
            return ErrorExpr();
        }

        var setter = MapMethod(property.Property.SetMethod, syntax.GetLocation(), property.ConstrainedToType);
        if (setter == null)
        {
            Report(syntax, $"'{property.Property.Name}' has no setter", "ARC2002");
            return ErrorExpr();
        }

        BoundExpr? receiver = null;
        if (!setter.IsStatic)
        {
            receiver = property.Instance == null ? SourceReceiver() : LowerExpr(property.Instance);
        }

        var arguments = LowerArguments(property.Arguments, setter);
        arguments.Add(value);
        var call = BindMemberCall(receiver, setter, arguments);
        call.Type = setter.Parameters[^1].Type;
        call.ReturnsAssignedValue = true;
        return call;
    }

    private List<BoundExpr> LowerArguments(ImmutableArray<IArgumentOperation> arguments, MethodSymbol method)
    {
        var bound = new List<BoundExpr>();
        for (var i = 0; i < arguments.Length; i++)
        {
            var argument = arguments[i];
            var ordinal = argument.Parameter?.Ordinal ?? i;
            var parameter = ordinal < method.Parameters.Count ? method.Parameters[ordinal] : null;
            BoundExpr value;
            if (parameter != null && parameter.RefKind != RefKind.None)
            {
                var lvalue = parameter.RefKind == RefKind.In
                    ? LowerExpr(argument.Value)
                    : LValue(argument.Value);
                value = new BoundByRefArg { Lvalue = lvalue, Kind = parameter.RefKind, Type = lvalue.Type };
            }
            else
            {
                value = argument is { ArgumentKind: ArgumentKind.ParamArray, Value: IArrayCreationOperation array }
                    ? LowerArray(array, isParams: true)
                    : LowerExpr(argument.Value);
            }

            bound.Add(ordinal == i ? value : new BoundNamedArgument { Ordinal = ordinal, Value = value, Type = value.Type });
        }

        return bound;
    }

    private BoundExpr LValue(IOperation operation)
    {
        if (operation is IDeclarationExpressionOperation declaration)
        {
            operation = declaration.Expression;
        }

        if (operation is IConversionOperation conversion)
        {
            operation = conversion.Operand;
        }

        return LowerExpr(operation);
    }

    private static bool IsBoxing(IConversionOperation conversion) =>
        conversion.Operand.Type is { IsValueType: true } && conversion.Type is { IsReferenceType: true };

    private static IOperation UnwrapBoxing(IOperation operation)
    {
        while (operation is IConversionOperation conversion
               && (IsBoxing(conversion) || conversion.Conversion.IsIdentity
                   || conversion.Type?.SpecialType == SpecialType.System_Object))
        {
            operation = conversion.Operand;
        }

        return operation;
    }

    private BoundExpr DefaultValue(ITypeSymbol type, Location location) => DefaultValue(MapType(type, location));

    private BoundExpr DefaultValue(TypeSymbol type)
    {
        if (type.Kind == BoundKind.Struct)
        {
            return new BoundNewObject { Type = type };
        }

        if (type.IsReferenceType || type == _null)
        {
            return new BoundLiteral { Type = type == _null ? _null : type, LitKind = LiteralKind.Null };
        }

        if (type == _bool)
        {
            return new BoundLiteral { Type = _bool, LitKind = LiteralKind.Bool };
        }

        if (type == _float)
        {
            return new BoundLiteral { Type = _float, LitKind = LiteralKind.Float };
        }

        if (type == _double)
        {
            return new BoundLiteral { Type = _double, LitKind = LiteralKind.Double };
        }

        if (type == _long)
        {
            return new BoundLiteral { Type = _long, LitKind = LiteralKind.Long };
        }

        return new BoundLiteral { Type = type == _error ? _int : type, LitKind = LiteralKind.Int };
    }

    private static OperatorKind BinaryToken(BinaryOperatorKind kind) => kind switch
    {
        BinaryOperatorKind.Add => OperatorKind.Plus,
        BinaryOperatorKind.Subtract => OperatorKind.Minus,
        BinaryOperatorKind.Multiply => OperatorKind.Star,
        BinaryOperatorKind.Divide => OperatorKind.Slash,
        BinaryOperatorKind.Remainder => OperatorKind.Percent,
        BinaryOperatorKind.And => OperatorKind.Amp,
        BinaryOperatorKind.Or => OperatorKind.Pipe,
        BinaryOperatorKind.ExclusiveOr => OperatorKind.Caret,
        BinaryOperatorKind.LeftShift => OperatorKind.LeftShift,
        BinaryOperatorKind.RightShift => OperatorKind.RightShift,
        BinaryOperatorKind.UnsignedRightShift => OperatorKind.UnsignedRightShift,
        BinaryOperatorKind.Equals => OperatorKind.EqualsEquals,
        BinaryOperatorKind.NotEquals => OperatorKind.BangEquals,
        BinaryOperatorKind.LessThan => OperatorKind.Less,
        BinaryOperatorKind.LessThanOrEqual => OperatorKind.LessEquals,
        BinaryOperatorKind.GreaterThan => OperatorKind.Greater,
        BinaryOperatorKind.GreaterThanOrEqual => OperatorKind.GreaterEquals,
        _ => OperatorKind.Plus
    };

    private static bool IsStringSide(IOperation operation)
    {
        operation = UnwrapBoxing(operation);
        return operation.Type?.SpecialType == SpecialType.System_String;
    }

    private static bool IsConsole(IMethodSymbol method) =>
        method.ContainingType.Name == "Console" && method.ContainingType.ContainingNamespace?.ToDisplayString() == "System";

    private static bool IsGc(IMethodSymbol method) =>
        method.ContainingType.Name == "GC" && method.ContainingType.ContainingNamespace?.ToDisplayString() == "System";

    private static bool IsConcat(IMethodSymbol method) =>
        method.Name == "Concat" && method.ContainingType.SpecialType == SpecialType.System_String;

    private static bool IsStringMember(IMethodSymbol method) =>
        method.ContainingType.SpecialType == SpecialType.System_String;

    private BoundStmt UnsupportedStmt(IOperation operation)
    {
        Report(operation.Syntax, $"'{Describe(operation)}' is not supported", DiagnosticCatalog.UnsupportedConstructId);
        return new BoundBlock();
    }

    private BoundExpr CallDirectoryCurrent(string name, List<BoundExpr> arguments)
    {
        var method = _compilation.GetTypeByMetadataName("System.IO.Directory")
            ?.GetMembers(name).OfType<IMethodSymbol>().FirstOrDefault(candidate => candidate.Parameters.Length == arguments.Count);
        var mapped = method == null ? null : MapMethod(method, null);
        if (mapped == null)
        {
            Report(method?.Locations.FirstOrDefault(), $"System.IO.Directory has no method '{name}'", "ARC2002");
            return ErrorExpr();
        }

        return BindMemberCall(null, mapped, arguments);
    }

    private BoundExpr UnsupportedExpr(IOperation operation)
    {
        Report(operation.Syntax, $"'{Describe(operation)}' is not supported", DiagnosticCatalog.UnsupportedConstructId);
        return ErrorExpr();
    }

    private static string Describe(IOperation operation) => operation.Syntax.Kind().ToString();

    private BoundExpr ErrorExpr() => new BoundLiteral { Type = _error, LitKind = LiteralKind.Null };

    private string Site(SyntaxNode node)
    {
        var span = node.GetLocation().GetLineSpan();
        var file = string.IsNullOrEmpty(_currentType.SourceFile)
            ? Path.GetFileName(span.Path)
            : _currentType.SourceFile;
        if (string.IsNullOrEmpty(file))
        {
            file = Path.GetFileName(span.Path);
        }

        return file + ":" + (span.StartLinePosition.Line + 1);
    }

    private static int LineOf(SyntaxNode node) =>
        node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
}
