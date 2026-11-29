using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace ArcSharp.Frontend;

internal static class AsyncAwaitShape
{
    // Hoisting relatively simple await expressions to a statement must preserve
    // their execution path and the evaluation order of surrounding expressions.
    public static bool CanLift(IAwaitOperation operation, IOperation statement)
    {
        IOperation current = operation;
        while (current != statement && current.Parent is { } parent)
        {
            switch (parent)
            {
                case IAwaitOperation or IArgumentOperation or IConversionOperation or IUnaryOperation
                    or IVariableInitializerOperation or IVariableDeclaratorOperation or IVariableDeclarationOperation
                    or IVariableDeclarationGroupOperation or IReturnOperation or IExpressionStatementOperation
                    or IThrowOperation or IIsTypeOperation:
                    break;
                case ISimpleAssignmentOperation assignment when assignment.Value == current
                    && assignment.Target is ILocalReferenceOperation or IParameterReferenceOperation:
                    break;
                case IConditionalOperation conditional when conditional.Condition == current || conditional.Type != null:
                    break;
                case ICoalesceOperation coalesce when coalesce.Value == current:
                    break;
                case IBinaryOperation binary when binary.LeftOperand == current || CanLiftRightOperand(binary):
                    break;
                case IInvocationOperation invocation when invocation.Instance == current
                    || (invocation.Instance == null || invocation.Instance is IInstanceReferenceOperation)
                        && invocation.Arguments.TakeWhile(argument => argument != current)
                            .All(argument => argument.Value.ConstantValue.HasValue):
                    break;
                case IPropertyReferenceOperation property when property.Instance == current:
                    break;
                case IFieldReferenceOperation field when field.Instance == current:
                    break;
                case IArrayElementReferenceOperation element when element.ArrayReference == current:
                    break;
                case IIsPatternOperation pattern when pattern.Value == current:
                    break;
                case ISwitchOperation selection when selection.Value == current:
                    break;
                case IForEachLoopOperation loop when loop.Collection == current:
                    break;
                default:
                    return false;
            }

            current = parent;
        }

        return current == statement;
    }

    private static bool CanLiftRightOperand(IBinaryOperation binary) =>
        binary.OperatorMethod == null
        && !binary.IsLifted
        && CanCaptureOperand(binary.LeftOperand)
        && CanCaptureOperand(binary.RightOperand);

    private static bool CanCaptureOperand(IOperation operand) =>
        operand.Type is not { TypeKind: TypeKind.Delegate }
        && operand.Type?.SpecialType != SpecialType.System_Decimal
        && operand.Type?.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T;
}
