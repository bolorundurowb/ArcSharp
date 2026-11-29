using ArcSharp.Binding;
using ArcSharp.Lexing;

namespace ArcSharp.Frontend;

sealed partial class RoslynLowering
{
    // Route all exits through one copy of the cleanup. The pending exception
    // and return value are ordinary locals, so they survive suspension along
    // with the rest of the state machine's locals.
    private BoundBlock AsyncCleanup(AsyncContext context, BoundStmt body, BoundBlock cleanup)
    {
        const int returnRoute = 1;
        const int breakRoute = 2;
        const int continueRoute = 3;
        var route = AsyncLocal("cleanupRoute", _int);
        var exceptionType = MapType(_compilation.GetTypeByMetadataName("System.Exception"), null);
        var pending = AsyncLocal("cleanupException", exceptionType);
        var caught = AsyncLocal("cleanupCaught", exceptionType);
        var returnType = context.Step.ReturnType;
        BoundLocal? result = null;
        var returns = false;
        var breaks = false;
        var continues = false;

        var label = "cleanup" + route.Symbol.Id;
        var attempt = new BoundTry
        {
            Body = new BoundBlock(),
            Catches = [new BoundCatch { Variable = caught.Symbol, Body = new BoundBlock() }]
        };
        attempt.Body.Statements.Add(RouteExits(body, 0, 0));
        var handler = attempt.Catches[0].Body;
        handler.Statements.Add(Store(pending, caught));
        if (result != null)
        {
            // A synchronous finally in the body can replace a prepared return.
            handler.Statements.Add(Store(result, DefaultValue(returnType)));
        }

        var finish = new BoundBlock { Statements = [cleanup, new BoundIf
        {
            Condition = AsyncNotNull(pending), Then = new BoundThrow { Value = pending }
        }] };
        if (returns)
        {
            finish.Statements.Add(ResumeExit(returnRoute, new BoundReturn { Value = result }));
        }

        if (breaks)
        {
            finish.Statements.Add(ResumeExit(breakRoute, new BoundBranch { IsContinue = false }));
        }

        if (continues)
        {
            finish.Statements.Add(ResumeExit(continueRoute, new BoundBranch { IsContinue = true }));
        }

        var drop = new BoundBlock { Statements = [Store(pending, DefaultValue(exceptionType))] };
        if (result != null)
        {
            drop.Statements.Add(Store(result, DefaultValue(returnType)));
        }

        return new BoundBlock
        {
            Statements = [Store(route, IntLiteral(0)), attempt, new BoundLabel { Name = label },
                new BoundTry { Body = finish, Finally = drop }]
        };

        BoundIf ResumeExit(int id, BoundStmt exit) => new()
        {
            Condition = new BoundBinary
            {
                Op = TokenKind.EqualsEquals, Kind = BinKind.IntCmp, Left = route, Right = IntLiteral(id), Type = _bool
            },
            Then = exit
        };

        BoundBlock Leave(int id) => new()
        {
            Statements = [Store(route, IntLiteral(id)), new BoundGoto { Name = label, LeaveTry = attempt }]
        };

        BoundStmt RouteExits(BoundStmt statement, int breakDepth, int continueDepth)
        {
            switch (statement)
            {
                case BoundBlock block:
                    for (var i = 0; i < block.Statements.Count; i++)
                    {
                        block.Statements[i] = RouteExits(block.Statements[i], breakDepth, continueDepth);
                    }

                    break;
                case BoundIf conditional:
                    conditional.Then = RouteExits(conditional.Then, breakDepth, continueDepth);
                    if (conditional.Else != null)
                    {
                        conditional.Else = RouteExits(conditional.Else, breakDepth, continueDepth);
                    }

                    break;
                case BoundWhile loop:
                    loop.Body = RouteExits(loop.Body, breakDepth + 1, continueDepth + 1);
                    break;
                case BoundFor loop:
                    loop.Body = RouteExits(loop.Body, breakDepth + 1, continueDepth + 1);
                    break;
                case BoundSwitch selection:
                    foreach (var section in selection.Sections)
                    {
                        RouteExits(section.Body, breakDepth + 1, continueDepth);
                    }

                    break;
                case BoundTry nested:
                    RouteExits(nested.Body, breakDepth, continueDepth);
                    foreach (var clause in nested.Catches)
                    {
                        RouteExits(clause.Body, breakDepth, continueDepth);
                    }

                    break;
                case BoundUsing scope:
                    scope.Body = RouteExits(scope.Body, breakDepth, continueDepth);
                    break;
                case BoundReturn { SkipCleanups: false } returned:
                    returns = true;
                    var leave = Leave(returnRoute);
                    if (returned.Value != null)
                    {
                        result ??= AsyncLocal("cleanupResult", returnType);
                        leave.Statements.Insert(0, Store(result, returned.Value));
                    }

                    return leave;
                case BoundBranch { IsContinue: false } when breakDepth == 0:
                    breaks = true;
                    return Leave(breakRoute);
                case BoundBranch { IsContinue: true } when continueDepth == 0:
                    continues = true;
                    return Leave(continueRoute);
            }

            return statement;
        }
    }

    private BoundBinary AsyncNotNull(BoundLocal local) => new()
    {
        Op = TokenKind.BangEquals, Kind = BinKind.RefEq, Left = local, Right = DefaultValue(local.Type), Type = _bool
    };
}
