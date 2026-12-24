using Ashes.Frontend;

namespace Ashes.Semantics;

// Where the expression being lowered stands in the function around it: the tail self call's argument
// it is written in, the call it is handed to, the constructor field it fills. A function lowered in
// the middle of that expression stands in none of these places: a copy of `called` made for the call
// in `rep(i - 1)(acc + sum(called(0)(f)(g)))` took its own exit (`if n <= 0 then (f, g) else ..`) for
// a part of that argument, and the references the exit's cells hold were left to a back edge that
// never sees them. The retains a call's argument takes are collected for a release behind the call,
// and a function written in the argument (`f(let recursive walk .. in ..)`) has none of its cells'
// retains in that collection either. Whether a function leaked depended on the place of its first use
// (GRC_NO_NESTEDBODYPOSITION).
public sealed partial class Lowering
{
    private static bool NestedBodyPositionCleared
        => Environment.GetEnvironmentVariable("GRC_NO_NESTEDBODYPOSITION") is null;

    private sealed record ExpressionPosition(
        bool BackEdgeArguments,
        (TcoContext Loop, int Index)? BackEdgeArgumentPosition,
        Expr? TcoArgumentExpression,
        Expr? ArenaSuccessorJoin,
        TcoContext? ArenaSuccessorLetLoop,
        TcoContext? ArenaKeptSuccessorLetLoop,
        CallArgumentRetainFrame? CallArgumentRetainFrame,
        Expr.Cons? CallArgumentCell,
        bool CallArgumentInsideSuccessor,
        TypeRef? SuccessorCallResultType,
        AccumulatedLet? AccumulatedLet,
        Expr? ConstructorFieldArgument,
        Expr? LoopResultConstructorField,
        Expr? LoopResultLiteralElement,
        Expr? LoopResultNestedCell,
        Expr? ConstrainedCallArgument,
        TypeRef? ConstructorFieldType);

    private ExpressionPosition CurrentExpressionPosition()
        => new(
            _loweringTcoBackEdgeArguments,
            _backEdgeArgumentPosition,
            _tcoArgumentExpression,
            _arenaSuccessorJoin,
            _arenaSuccessorLetLoop,
            _arenaKeptSuccessorLetLoop,
            _callArgumentRetainFrame,
            _callArgumentCell,
            _loweringCallArgumentInsideSuccessor,
            _successorCallResultType,
            _accumulatedLet,
            _constructorFieldArgument,
            _loopResultConstructorField,
            _loopResultLiteralElement,
            _loopResultNestedCell,
            _constrainedCallArgument,
            _constructorFieldType);

    private static readonly ExpressionPosition NoExpressionPosition =
        new(false, null, null, null, null, null, null, null, false, null, null, null, null, null, null, null, null);

    private ExpressionPosition EnterNestedBodyPosition()
    {
        ExpressionPosition saved = CurrentExpressionPosition();
        if (NestedBodyPositionCleared)
        {
            SetExpressionPosition(NoExpressionPosition);
        }

        return saved;
    }

    private void SetExpressionPosition(ExpressionPosition position)
    {
        _loweringTcoBackEdgeArguments = position.BackEdgeArguments;
        _backEdgeArgumentPosition = position.BackEdgeArgumentPosition;
        _tcoArgumentExpression = position.TcoArgumentExpression;
        _arenaSuccessorJoin = position.ArenaSuccessorJoin;
        _arenaSuccessorLetLoop = position.ArenaSuccessorLetLoop;
        _arenaKeptSuccessorLetLoop = position.ArenaKeptSuccessorLetLoop;
        _callArgumentRetainFrame = position.CallArgumentRetainFrame;
        _callArgumentCell = position.CallArgumentCell;
        _loweringCallArgumentInsideSuccessor = position.CallArgumentInsideSuccessor;
        _successorCallResultType = position.SuccessorCallResultType;
        _accumulatedLet = position.AccumulatedLet;
        _constructorFieldArgument = position.ConstructorFieldArgument;
        _loopResultConstructorField = position.LoopResultConstructorField;
        _loopResultLiteralElement = position.LoopResultLiteralElement;
        _loopResultNestedCell = position.LoopResultNestedCell;
        _constrainedCallArgument = position.ConstrainedCallArgument;
        _constructorFieldType = position.ConstructorFieldType;
    }
}
