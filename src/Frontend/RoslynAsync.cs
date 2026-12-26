using ArcSharp.Binding;
using ArcSharp.Diagnostics;
using ArcSharp.Syntax;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using BoundKind = ArcSharp.Binding.TypeKind;

namespace ArcSharp.Frontend;

sealed partial class RoslynLowering
{
    private AsyncContext? _async;

    private AsyncContext? CurrentAsync => _async is { } context && _currentMethod == context.Step ? context : null;

    private sealed class AsyncContext
    {
        public required MethodSymbol Method;
        public required MethodSymbol Step;
        public required FieldSymbol State;
        public Dictionary<ParamSymbol, LocalSymbol> Parameters { get; } = [];
        public List<(BoundBlock Save, BoundBlock Restore)> Suspensions { get; } = [];
        public (IOperation Operation, BoundBlock Prefix, List<BoundLocal> Temporaries)? Statement;
        public BoundLocal? CaughtException;
    }

    private void LowerAsyncMethod(MethodSymbol method, IMethodSymbol roslyn, SyntaxNode syntax, BoundBlock factory)
    {
        var task = _compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
        var genericTask = _compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
        var generic = SymbolEqualityComparer.Default.Equals(roslyn.ReturnType.OriginalDefinition, genericTask);
        var valueTask = IsNamedAsyncType(roslyn.ReturnType, "System.Threading.Tasks.ValueTask");
        if (method.Owner.Kind != BoundKind.Class
            || !generic && !valueTask && !SymbolEqualityComparer.Default.Equals(roslyn.ReturnType, task)
            || ContainsYield(syntax))
        {
            Report(syntax, "async is supported on class methods returning Task, Task<T> or ValueTask",
                DiagnosticCatalog.UnsupportedConstructId);
            return;
        }

        var location = syntax.GetLocation();
        if (_compilation.GetSemanticModel(syntax.SyntaxTree).GetOperation(syntax) is not IMethodBodyOperation operation
            || (operation.BlockBody ?? operation.ExpressionBody) is not { } sourceBody)
        {
            Report(syntax, "could not lower the async method body", "ARC2001");
            return;
        }

        var baseName = "System.Runtime.CompilerServices.AsyncStateMachine" + (generic ? "`1" : "");
        var definition = _compilation.GetTypeByMetadataName(baseName);
        if (definition == null)
        {
            Report(syntax, "could not resolve the async state machine", "ARC2001");
            return;
        }

        var baseType = MapType(generic ? definition.Construct(((INamedTypeSymbol)roslyn.ReturnType).TypeArguments[0])
            : definition, location);
        if (baseType == _error || method.ReturnType == _error)
        {
            return;
        }

        var owner = NewLambdaType("async", location);
        owner.BaseType = baseType;
        var inputs = new List<FieldSymbol>();
        FieldSymbol? receiver = null;
        if (!method.IsStatic)
        {
            receiver = new FieldSymbol { Name = "receiver", Owner = owner, Type = method.Owner };
            inputs.Add(receiver);
        }

        foreach (var parameter in method.Parameters)
        {
            inputs.Add(new FieldSymbol { Name = "arg_" + parameter.Name, Owner = owner, Type = parameter.Type });
        }

        var constructor = AddLambdaConstructor(owner, inputs);
        var constructorBody = _readyBodies[^1].Body;
        var baseConstructor = baseType.Methods.First(candidate => candidate.IsConstructor && candidate.Parameters.Count == 0);
        constructorBody.Statements.Insert(0, new BoundExprStmt
        {
            Expression = BindMemberCall(This(owner), baseConstructor, [])
        });

        var step = new MethodSymbol
        {
            Name = "Step", Owner = owner, ReturnType = generic ? method.ReturnType.TypeArguments[0] : _void,
            DeclarationLine = owner.DeclarationLine
        };
        var moveNext = new MethodSymbol
        {
            Name = "MoveNext", Owner = owner, ReturnType = _void, IsPublic = true, IsOverride = true,
            DeclarationLine = owner.DeclarationLine
        };
        var context = new AsyncContext { Method = method, Step = step, State = BaseField(baseType, "State") };
        var stepBody = LowerAsyncStep(context, roslyn, syntax, sourceBody, inputs, receiver, out var stepLocals);
        Layout(owner, inputs, [constructor, step, moveNext]);
        MapInterfaces(owner);

        _readyBodies.Add(new BoundMethodBody
        {
            Method = step, Body = stepBody, AllLocals = stepLocals, SkipDefiniteAssignment = true, Source = DebugPosition(syntax)
        });
        var taskField = BaseField(baseType, "Task");
        AddAsyncMoveNext(context, moveNext, taskField);

        var arguments = new List<BoundExpr>();
        if (receiver != null)
        {
            arguments.Add(This(method.Owner));
        }

        arguments.AddRange(method.Parameters.Select(parameter =>
            (BoundExpr)new BoundParam { Symbol = parameter, Type = parameter.Type }));
        var machine = AsyncLocal("machine", owner);
        factory.Statements.Add(new BoundLocalDecl { Symbol = machine.Symbol, Initializer = NewEnvironment(constructor, arguments, syntax) });
        factory.Statements.Add(new BoundExprStmt { Expression = BindMemberCall(machine, moveNext, []) });
        var taskResult = CaptureField(machine, taskField);
        factory.Statements.Add(new BoundReturn
        {
            Value = valueTask ? new BoundNewObject
            {
                Type = method.ReturnType,
                Ctor = method.ReturnType.Methods.First(candidate => candidate.IsConstructor && candidate.Parameters.Count == 1),
                Arguments = [taskResult]
            } : taskResult
        });
    }

    private BoundBlock LowerAsyncStep(AsyncContext context, IMethodSymbol roslyn, SyntaxNode syntax,
        IBlockOperation operation, List<FieldSymbol> fields, FieldSymbol? receiver, out List<LocalSymbol> locals)
    {
        var previous = (_currentType, _currentMethod, _methodLocals, _localId, _captureCells, _lambdaCaptures,
            _lambdaReceiver, _canCaptureReceiver, _async);
        var outerLocals = _locals.ToArray();
        _locals.Clear();
        _currentType = context.Step.Owner;
        _currentMethod = context.Step;
        _methodLocals = [];
        _localId = 0;
        _captureCells = new(SymbolEqualityComparer.Default);
        _lambdaCaptures = new(SymbolEqualityComparer.Default);
        _lambdaReceiver = receiver;
        _canCaptureReceiver = receiver != null;
        _async = context;

        var start = new BoundBlock();
        var owner = context.Step.Owner;
        for (var i = 0; i < context.Method.Parameters.Count; i++)
        {
            var parameter = context.Method.Parameters[i];
            var local = AsyncLocal(parameter.Name, parameter.Type);
            var input = CaptureField(This(owner), fields[i + (receiver != null ? 1 : 0)]);
            context.Parameters.Add(parameter, local.Symbol);
            start.Statements.Add(new BoundLocalDecl { Symbol = local.Symbol, Initializer = input });
            start.Statements.Add(Store(input, DefaultValue(input.Type)));
        }

        PrepareCaptures(roslyn, syntax, start);
        AppendBlock(start, operation);
        locals = _methodLocals;
        var initialisers = new BoundBlock();
        if (context.Suspensions.Count > 0)
        {
            foreach (var local in locals.Where(local => local.Type.Kind is not (BoundKind.Error or BoundKind.Void)))
            {
                var field = new FieldSymbol { Name = "local" + local.Id, Owner = owner, Type = local.Type };
                fields.Add(field);
                var source = new BoundLocal { Symbol = local, Type = local.Type };
                var spill = CaptureField(This(owner), field);
                if (!local.Type.IsReferenceType && local.Type.Kind != BoundKind.Struct)
                {
                    // The first suspension can be before a primitive declaration.
                    initialisers.Statements.Add(Store(source, DefaultValue(local.Type)));
                }

                foreach (var (save, restore) in context.Suspensions)
                {
                    save.Statements.Add(Store(spill, source));
                    restore.Statements.Add(Store(source, spill));
                    restore.Statements.Add(Store(spill, DefaultValue(local.Type)));
                }
            }
        }

        var body = new BoundBlock();
        for (var site = 1; site <= context.Suspensions.Count; site++)
        {
            body.Statements.Add(new BoundIf
            {
                Condition = AsyncStateIs(context, site, equal: true),
                Then = new BoundGoto { Name = ResumeLabel(site) }
            });
        }

        body.Statements.Add(Store(CaptureField(This(owner), context.State), IntLiteral(-1)));
        body.Statements.Add(initialisers);
        body.Statements.Add(start);
        (_currentType, _currentMethod, _methodLocals, _localId, _captureCells, _lambdaCaptures,
            _lambdaReceiver, _canCaptureReceiver, _async) = previous;
        _locals.Clear();
        foreach (var pair in outerLocals)
        {
            _locals.Add(pair.Key, pair.Value);
        }

        return body;
    }

    private void AddAsyncMoveNext(AsyncContext context, MethodSymbol moveNext, FieldSymbol taskField)
    {
        var owner = moveNext.Owner;
        var task = CaptureField(This(owner), taskField);
        var stepCall = BindMemberCall(This(owner), context.Step, []);
        var locals = new List<LocalSymbol>();
        var execute = new BoundBlock();
        var results = new List<BoundExpr>();
        if (stepCall.Type == _void)
        {
            execute.Statements.Add(new BoundExprStmt { Expression = stepCall });
        }
        else
        {
            var result = new LocalSymbol { Id = locals.Count, Name = "result", Type = stepCall.Type };
            locals.Add(result);
            execute.Statements.Add(new BoundLocalDecl { Symbol = result, Initializer = stepCall });
            results.Add(new BoundLocal { Symbol = result, Type = result.Type });
        }

        execute.Statements.Add(new BoundIf
        {
            Condition = AsyncStateIs(context, -1, equal: true),
            Then = new BoundExprStmt { Expression = BindMemberCall(task, FindMethod(task.Type, "SetResult", results.Count)!, results) }
        });
        var exceptionType = MapType(_compilation.GetTypeByMetadataName("System.Exception"), null);
        var error = new LocalSymbol { Id = locals.Count, Name = "error", Type = exceptionType };
        locals.Add(error);
        var body = new BoundBlock
        {
            Statements = [new BoundTry
            {
                Body = execute,
                Catches = [new BoundCatch
                {
                    Variable = error,
                    Body = new BoundBlock
                    {
                        Statements = [new BoundExprStmt
                        {
                            Expression = BindMemberCall(task, FindMethod(task.Type, "SetException", 1)!,
                                [new BoundLocal { Symbol = error, Type = error.Type }])
                        }]
                    }
                }]
            }]
        };
        _readyBodies.Add(new BoundMethodBody { Method = moveNext, Body = body, AllLocals = locals });
    }

    private BoundBinary AsyncStateIs(AsyncContext context, int state, bool equal) => new()
    {
        Op = equal ? OperatorKind.EqualsEquals : OperatorKind.BangEquals,
        Kind = BinKind.IntCmp,
        Left = CaptureField(This(context.Step.Owner), context.State),
        Right = IntLiteral(state),
        Type = _bool
    };

    private BoundLocal AsyncLocal(string name, TypeSymbol type)
    {
        var local = new LocalSymbol { Name = name, Type = type, Id = _localId++ };
        _methodLocals.Add(local);
        return new BoundLocal { Symbol = local, Type = type };
    }

    private (BoundExpr? Value, BoundBlock? Prelude) LowerLoopExpression(IOperation? operation)
    {
        if (operation == null)
        {
            return (null, null);
        }

        if (CurrentAsync == null)
        {
            return (LowerExpr(operation), null);
        }

        var prefix = new BoundBlock();
        var value = LowerAsyncExpression(operation, prefix);
        return (value, prefix.Statements.Count == 0 ? null : prefix);
    }

    private static bool HasAwait(IOperation operation) => operation.DescendantsAndSelf().Any(node => node is IAwaitOperation);

    private BoundExpr PreserveAsyncLeft(IBinaryOperation binary, BoundExpr left)
    {
        if (CurrentAsync?.Statement is not { } statement || !HasAwait(binary.RightOperand)
            || left.Type == _error || left.Type == _void)
        {
            return left;
        }

        var local = AsyncTemporary("leftOperand", left.Type);
        statement.Prefix.Statements.Add(new BoundLocalDecl { Symbol = local.Symbol, Initializer = left });
        return TakeAsyncValue(local);
    }

    private BoundExpr LowerAsyncShortCircuit(IBinaryOperation binary, BoundBlock prefix)
    {
        var local = AsyncLocal("logicalResult", _bool);
        prefix.Statements.Add(new BoundLocalDecl { Symbol = local.Symbol, Initializer = LowerExpr(binary.LeftOperand) });
        var whenNeeded = new BoundBlock();
        var right = LowerAsyncBranch(binary.RightOperand, whenNeeded);
        whenNeeded.Statements.Add(Store(local, right));
        prefix.Statements.Add(new BoundIf
        {
            Condition = binary.OperatorKind == BinaryOperatorKind.ConditionalAnd ? local
                : new BoundUnary { Op = OperatorKind.Bang, Operand = local, Type = _bool },
            Then = whenNeeded
        });
        return TakeAsyncValue(local);
    }

    private BoundExpr LowerChoice(IConditionalOperation choice, IOperation otherwise)
    {
        var condition = LowerExpr(choice.Condition);
        var type = MapType(choice.Type, choice.Syntax.GetLocation());
        if (CurrentAsync?.Statement is not { } statement || !HasAwait(choice.WhenTrue) && !HasAwait(otherwise))
        {
            return new BoundChoice
            {
                Condition = condition, Type = type, WhenTrue = LowerExpr(choice.WhenTrue), WhenFalse = LowerExpr(otherwise)
            };
        }

        var local = AsyncTemporary("conditionalResult", type);
        var whenTrue = new BoundBlock();
        var whenFalse = new BoundBlock();
        whenTrue.Statements.Add(Store(local, LowerAsyncBranch(choice.WhenTrue, whenTrue)));
        whenFalse.Statements.Add(Store(local, LowerAsyncBranch(otherwise, whenFalse)));
        statement.Prefix.Statements.Add(new BoundIf { Condition = condition, Then = whenTrue, Else = whenFalse });
        return TakeAsyncValue(local);
    }

    private BoundExpr LowerAsyncBranch(IOperation operation, BoundBlock prefix)
    {
        var context = CurrentAsync!;
        var previous = context.Statement!.Value;
        context.Statement = (previous.Operation, prefix, previous.Temporaries);
        var result = LowerExpr(operation);
        context.Statement = previous;
        return result;
    }

    private bool IsNamedAsyncType(ITypeSymbol? type, string metadataName) => type != null
        && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, _compilation.GetTypeByMetadataName(metadataName));

    private BoundExpr LowerAwait(IAwaitOperation operation)
    {
        var context = CurrentAsync;
        if (context?.Statement is not { } statement)
        {
            return UnsupportedExpr(operation);
        }

        var type = operation.Operation.Type;
        var yield = IsNamedAsyncType(type, "System.Runtime.CompilerServices.YieldAwaitable");
        var valueTask = IsNamedAsyncType(type, "System.Threading.Tasks.ValueTask")
            || IsNamedAsyncType(type, "System.Threading.Tasks.ValueTask`1");
        if (!yield && !valueTask && !IsNamedAsyncType(type, "System.Threading.Tasks.Task")
            && !IsNamedAsyncType(type, "System.Threading.Tasks.Task`1"))
        {
            Report(operation.Syntax, "this awaitable is not supported", DiagnosticCatalog.UnsupportedConstructId);
            return ErrorExpr();
        }

        if (!AsyncAwaitShape.CanLift(operation, statement.Operation))
        {
            Report(operation.Syntax, "this 'await' expression position is not supported",
                DiagnosticCatalog.UnsupportedConstructId);
            return ErrorExpr();
        }

        var awaited = LowerExpr(operation.Operation);
        if (awaited.Type == _error)
        {
            return awaited;
        }

        var prefix = statement.Prefix;
        if (yield)
        {
            prefix.Statements.Add(new BoundExprStmt { Expression = awaited });
            prefix.Statements.Add(AsyncSuspension(context,
                BindMemberCall(This(context.Step.Owner), FindMethod(context.Step.Owner.BaseType, "Yield", 0)!, [])));
            return AsyncVoidValue();
        }

        var taskExpression = valueTask ? BindMemberCall(awaited, FindMethod(awaited.Type, "AsTask", 0)!, []) : awaited;
        return LowerAwaitTask(context, prefix, taskExpression);
    }

    private BoundExpr LowerAwaitTask(AsyncContext context, BoundBlock prefix, BoundExpr taskExpression)
    {
        // GetResult is used only after the completion test or after a scheduled resumption.
        var task = AsyncLocal("awaitedTask", taskExpression.Type);
        prefix.Statements.Add(new BoundLocalDecl { Symbol = task.Symbol, Initializer = taskExpression });
        var wait = new BoundBlock();
        var completed = BindMemberCall(task, FindMethod(task.Type, "get_IsCompleted", 0)!, []);
        wait.Statements.Add(new BoundIf
        {
            Condition = new BoundUnary { Op = OperatorKind.Bang, Operand = completed, Type = _bool },
            Then = AsyncSuspension(context,
                BindMemberCall(This(context.Step.Owner), FindMethod(context.Step.Owner.BaseType, "Suspend", 1)!, [task]))
        });
        var getResult = BindMemberCall(task, FindMethod(task.Type, "GetResult", 0)!, []);
        BoundExpr result;
        if (getResult.Type == _void)
        {
            wait.Statements.Add(new BoundExprStmt { Expression = getResult });
            result = AsyncVoidValue();
        }
        else
        {
            var value = AsyncTemporary("awaitedValue", getResult.Type);
            wait.Statements.Add(new BoundLocalDecl { Symbol = value.Symbol, Initializer = getResult });
            result = TakeAsyncValue(value);
        }

        prefix.Statements.Add(ReleaseAsyncTemporaries(wait, [task]));
        return result;
    }

    private BoundBlock AsyncSuspension(AsyncContext context, BoundExpr schedule)
    {
        var owner = context.Step.Owner;
        var state = CaptureField(This(owner), context.State);
        var save = new BoundBlock();
        var restore = new BoundBlock();
        context.Suspensions.Add((save, restore));
        var site = context.Suspensions.Count;
        return new BoundBlock
        {
            Statements = [
                new BoundExprStmt { Expression = schedule },
                save,
                Store(state, IntLiteral(site)),
                new BoundReturn
                {
                    Value = context.Step.ReturnType == _void ? null : DefaultValue(context.Step.ReturnType),
                    SkipCleanups = true
                },
                new BoundLabel { Name = ResumeLabel(site) },
                Store(state, IntLiteral(-1)),
                restore
            ]
        };
    }

    private BoundLiteral AsyncVoidValue() => new() { Type = _void, LitKind = LiteralKind.Null };

    private BoundBlock LowerCatchHandler(ICatchClauseOperation clause, TypeSymbol type, LocalSymbol? variable,
        out LocalSymbol? caught)
    {
        caught = variable;
        if (CurrentAsync is not { } context)
        {
            return LowerBlock(clause.Handler);
        }

        // The emitter's hidden rethrow slot belongs to one invocation of Step.
        // Keep the original exception in a spillable local, separate from any
        // named catch variable (which source code can reassign).
        var original = AsyncLocal("caughtException", type == _object
            ? MapType(_compilation.GetTypeByMetadataName("System.Exception"), clause.Syntax.GetLocation()) : type);
        caught = original.Symbol;
        var previous = context.CaughtException;
        context.CaughtException = original;
        var body = LowerBlock(clause.Handler);
        context.CaughtException = previous;
        if (variable != null)
        {
            body.Statements.Insert(0, new BoundLocalDecl { Symbol = variable, Initializer = original });
            body.Statements.Add(Store(new BoundLocal { Symbol = variable, Type = variable.Type }, DefaultValue(variable.Type)));
        }

        return body;
    }

    private BoundStmt LowerAsyncUsing(IUsingOperation operation)
    {
        if (CurrentAsync == null)
        {
            return UnsupportedStmt(operation);
        }

        if (operation.Resources is not IVariableDeclarationGroupOperation group)
        {
            var prefix = new BoundBlock();
            var initializer = LowerAsyncExpression(operation.Resources, prefix);
            prefix.Statements.Add(AsyncUsingResource(operation.Syntax, AsyncLocal("asyncResource", initializer.Type),
                initializer, LowerStmt(operation.Body)));
            return prefix;
        }

        return LowerAsyncResources(operation.Syntax, group, () => LowerStmt(operation.Body));
    }

    private BoundStmt LowerAsyncResources(SyntaxNode syntax, IVariableDeclarationGroupOperation group, Func<BoundStmt> lowerBody)
    {
        var resources = new List<(BoundLocal Resource, BoundExpr Initializer, BoundBlock Prefix)>();
        foreach (var declarator in group.Declarations.SelectMany(declaration => declaration.Declarators))
        {
            var local = Local(declarator.Symbol);
            var prefix = new BoundBlock();
            var initializer = declarator.Initializer == null ? DefaultValue(local.Type)
                : LowerAsyncExpression(declarator.Initializer.Value, prefix);
            resources.Add((new BoundLocal { Symbol = local, Type = local.Type }, initializer, prefix));
        }

        var body = lowerBody();
        for (var i = resources.Count - 1; i >= 0; i--)
        {
            var (resource, initializer, prefix) = resources[i];
            prefix.Statements.Add(AsyncUsingResource(syntax, resource, initializer, body));
            body = prefix;
        }

        return body;
    }

    private BoundExpr LowerAsyncExpression(IOperation operation, BoundBlock prefix)
    {
        var context = CurrentAsync!;
        var previous = context.Statement;
        var temporaries = new List<BoundLocal>();
        context.Statement = (operation, prefix, temporaries);
        var expression = LowerExpr(operation);
        context.Statement = previous;
        if (temporaries.Count == 0)
        {
            return expression;
        }

        var result = expression.Type == _void ? null : AsyncLocal("expressionResult", expression.Type);
        prefix.Statements.Add(result == null
            ? new BoundExprStmt { Expression = expression }
            : new BoundLocalDecl { Symbol = result.Symbol, Initializer = expression });
        var body = new BoundBlock { Statements = prefix.Statements };
        prefix.Statements = [ReleaseAsyncTemporaries(body, temporaries)];
        return result == null ? AsyncVoidValue() : TakeAsyncValue(result);
    }

    private BoundLocal AsyncTemporary(string name, TypeSymbol type)
    {
        var local = AsyncLocal(name, type);
        if ((type.IsReferenceType || type.Kind == BoundKind.Struct) && CurrentAsync?.Statement is { } statement)
        {
            statement.Temporaries.Add(local);
        }

        return local;
    }

    // A suspension skips this cleanup. Completion and unwinding release any
    // staged values that the rest of the expression did not consume.
    private BoundTry ReleaseAsyncTemporaries(BoundBlock body, List<BoundLocal> temporaries) => new()
    {
        Body = body,
        Finally = new BoundBlock
        {
            Statements = temporaries.AsEnumerable().Reverse()
                .Select(local => (BoundStmt)Store(local, DefaultValue(local.Type))).ToList()
        }
    };

    private static BoundExpr TakeAsyncValue(BoundLocal value) =>
        value.Type.IsReferenceType || value.Type.Kind == BoundKind.Struct
            ? new BoundTakeLocal { Symbol = value.Symbol, Type = value.Type }
            : value;

    private BoundStmt AsyncUsingResource(SyntaxNode syntax, BoundLocal resource, BoundExpr initializer, BoundStmt body)
    {
        var disposable = MapType(_compilation.GetTypeByMetadataName("System.IAsyncDisposable"), syntax.GetLocation());
        var dispose = FindMethod(disposable, "DisposeAsync", 0);
        if (dispose == null || !resource.Type.IsReferenceType
            || resource.Type != _null && resource.Type != disposable
                && !ImplementsInterface(resource.Type, disposable))
        {
            Report(syntax, "'await using' requires a reference type implementing IAsyncDisposable",
                DiagnosticCatalog.UnsupportedConstructId);
            return body;
        }

        var cleanup = BindMemberCall(new BoundConversion { Operand = resource, Type = disposable }, dispose, []);
        var task = BindMemberCall(cleanup, FindMethod(cleanup.Type, "AsTask", 0)!, []);
        var context = CurrentAsync!;
        var awaitDisposal = new BoundBlock();
        LowerAwaitTask(context, awaitDisposal, task);
        var releaseResource = new BoundTry
        {
            Body = new BoundBlock { Statements = [new BoundIf { Condition = AsyncNotNull(resource), Then = awaitDisposal }] },
            Finally = new BoundBlock { Statements = [Store(resource, DefaultValue(resource.Type))] }
        };
        return new BoundBlock
        {
            Statements = [
                new BoundLocalDecl { Symbol = resource.Symbol, Initializer = initializer },
                AsyncCleanup(context, body, new BoundBlock { Statements = [releaseResource] })
            ]
        };
    }
}
