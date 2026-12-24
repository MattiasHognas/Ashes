using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A list literal inside a self call's argument whose parameter is on the reference-counted heap: at
/// an arm of the successor (<c>loop(i + 1)(if c then [] else [cell(i)])</c>), bound or matched on the
/// way to it (<c>match ([cell(i)], i) with | (x, _) -> x</c>), or in the body of a helper inlined there
/// (<c>loop(i + 1)(cells(i))</c>). The back edge takes references of its own for whatever of the
/// literal the successor holds, so a head produced right there was released by nobody. It goes to an
/// owned slot the back edge releases behind the copy, as the head of a literal written as the whole
/// argument does (<c>GRC_NO_SUCCESSORLITERALFRESHHEAD</c>). A literal that is a field of a constructor
/// or a record, or a part of a value the successor is built as (<c>loop(Registry(names = [s]))</c>), is
/// left out: the back edge's copy of that value releases what its cells hold.
/// </summary>
public sealed partial class Lowering
{
    private enum SuccessorPlace
    {
        // Read on the way to the successor: a scrutinee, a let's value, an operand.
        Elsewhere,

        // The successor itself, or an arm of it.
        Result,

        // Inside a value the successor is built as, or a constructor's or a record's field.
        Part,
    }

    // The literals of the argument being lowered that are such parts, and the place of each call in
    // it, whose body is searched in turn when the call is inlined.
    private HashSet<Expr> _successorPartLiterals = new(ReferenceEqualityComparer.Instance);
    private Dictionary<Expr, SuccessorPlace> _successorCallPlaces = new(ReferenceEqualityComparer.Instance);

    private (HashSet<Expr> Literals, Dictionary<Expr, SuccessorPlace> Calls) EnterSuccessorPlaces(Expr argument)
    {
        (HashSet<Expr>, Dictionary<Expr, SuccessorPlace>) outer = (_successorPartLiterals, _successorCallPlaces);
        _successorPartLiterals = new(ReferenceEqualityComparer.Instance);
        _successorCallPlaces = new(ReferenceEqualityComparer.Instance);
        CollectSuccessorPlaces(argument, SuccessorPlace.Result);
        return outer;
    }

    private void LeaveSuccessorPlaces((HashSet<Expr> Literals, Dictionary<Expr, SuccessorPlace> Calls) outer)
        => (_successorPartLiterals, _successorCallPlaces) = outer;

    private LoweredValue LowerInlinedBody(Expr? rootExpression, Expr body, LoweredValueRequest request)
    {
        if (_tcoArgumentDestination is not null)
        {
            CollectSuccessorPlaces(
                body,
                rootExpression is not null ? _successorCallPlaces.GetValueOrDefault(rootExpression, SuccessorPlace.Elsewhere) : SuccessorPlace.Elsewhere);
        }

        return LowerExpr(body, request);
    }

    private void CollectSuccessorPlaces(Expr expression, SuccessorPlace place)
    {
        SuccessorPlace partPlace = place == SuccessorPlace.Elsewhere ? place : SuccessorPlace.Part;
        switch (expression)
        {
            case Expr.Lambda:
                return;
            case Expr.If conditional:
                CollectSuccessorPlaces(conditional.Cond, SuccessorPlace.Elsewhere);
                CollectSuccessorPlaces(conditional.Then, place);
                CollectSuccessorPlaces(conditional.Else, place);
                return;
            case Expr.Match match:
                CollectSuccessorPlaces(match.Value, SuccessorPlace.Elsewhere);
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectSuccessorPlaces(matchCase.Body, place);
                }

                return;
            case Expr.Let let:
                CollectSuccessorPlaces(let.Value, SuccessorPlace.Elsewhere);
                CollectSuccessorPlaces(let.Body, place);
                return;
            case Expr.LetRecursive let:
                CollectSuccessorPlaces(let.Body, place);
                return;
            case Expr.Cons cons:
                CollectSuccessorPlaces(cons.Head, partPlace);
                CollectSuccessorPlaces(cons.Tail, place);
                return;
            case Expr.ListLit when place == SuccessorPlace.Part:
                _ = _successorPartLiterals.Add(expression);
                break;
            case Expr.RecordLit or Expr.RecordUpdate:
                partPlace = SuccessorPlace.Part;
                break;
            case Expr.Call call:
                CollectSuccessorCallPlaces(call, place);
                return;
        }

        SuccessorPlace childPlace = expression is Expr.ListLit or Expr.TupleLit or Expr.RecordLit or Expr.RecordUpdate ? partPlace : SuccessorPlace.Elsewhere;
        foreach (Expr child in EnumerateChildren(expression))
        {
            CollectSuccessorPlaces(child, childPlace);
        }
    }

    private void CollectSuccessorCallPlaces(Expr.Call call, SuccessorPlace place)
    {
        List<Expr> arguments = [];
        Expr root = CollectCallArgs(call, arguments);
        bool constructor = IsConstructorExpression(call);
        if (!constructor)
        {
            _successorCallPlaces[root] = place;
            CollectSuccessorPlaces(root, SuccessorPlace.Elsewhere);
        }

        foreach (Expr argument in arguments)
        {
            CollectSuccessorPlaces(argument, constructor ? SuccessorPlace.Part : SuccessorPlace.Elsewhere);
        }
    }

    // A literal placed on the reference-counted heap owns its heads itself, and one that is a call's
    // argument keeps them in owned slots of its own.
    private bool IsSuccessorArenaLiteral(Expr.ListLit list, LoweredValueRequest request, bool countedParameter)
        => GeneralRcEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLITERALFRESHHEAD") is null
            && _tcoArgumentDestination is { } destination
            && ReferenceEquals(destination.Loop, _tcoCtx)
            && destination.Loop.IsRuntimeManagedSlot(destination.Slot) == countedParameter
            && !_tcoArgumentCallLiterals.Contains(list)
            && !_successorPartLiterals.Contains(list)
            && !request.EmitsRuntime(LoweredValueRuntimeRepresentation.List);

    // For a parameter left in the arena the literal may be the parameter's value for any number of
    // rounds, so no back edge can release the head: the cell holds an arena copy and the head is
    // released behind it, as in the literal of a successor's join.
    private LoweredValue CopyFreshHeadIntoArenaSuccessorLiteral(Expr.ListLit list, LoweredValue head, LoweredValueRequest request)
    {
        TypeRef type = Prune(head.Type);
        return IsSuccessorArenaLiteral(list, request, countedParameter: false)
            && !_inCoroutineBody
            && IsNewlyProducedRcTemp(head.Temp)
            && !IsNotedFunctionTemp(_freshHeadsOwnedBySlot, head.Temp)
            && !CollectsCallArgumentRetain(head.Temp)
            && type is not TypeRef.TFun
            && !CanArenaReset(type)
            && !ContainsUnresolvedLayoutType(type, [])
            && EmitDeepCopyIsComplete(type)
                ? CreateLoweredValue(EmitArenaCopyOfReferenceCounted(head.Temp, type, releasesSource: true), head.Type)
                : head;
    }
}
