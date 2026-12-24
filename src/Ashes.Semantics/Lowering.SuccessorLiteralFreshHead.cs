using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A list literal inside a self call's argument whose parameter is on the reference-counted heap: at
/// an arm of the successor (<c>loop(i + 1)(if c then [] else [cell(i)])</c>), bound or matched on the
/// way to it (<c>match ([cell(i)], i) with | (x, _) -> x</c>), or in the body of a helper inlined there
/// (<c>loop(i + 1)(cells(i))</c>). The back edge takes references of its own for whatever of the
/// literal the successor holds, so a head produced right there was released by nobody. It goes to an
/// owned slot the back edge releases behind the copy, as the head of a literal written as the whole
/// argument does (<c>GRC_NO_SUCCESSORLITERALFRESHHEAD</c>). A literal that is a part of a value the
/// successor is built as (<c>loop(Registry(names = [s]))</c>) is left out: the back edge's copy of that
/// value releases what its cells hold.
/// </summary>
public sealed partial class Lowering
{
    private enum SuccessorPlace
    {
        // The argument as written, and the fields of the constructor or the record it is: the back
        // edge's copy releases a closure standing in a literal there.
        Argument,
        ArgumentField,

        // Read on the way to the successor: a scrutinee, a let's value, an operand.
        Elsewhere,

        // The successor itself, or an arm of it.
        Result,

        // Inside a value the successor is built as.
        Part,
    }

    // The literals of the argument being lowered that are such parts, and the place of each call in
    // it, whose body is searched in turn when the call is inlined.
    private Dictionary<Expr, SuccessorPlace> _successorPartLiterals = new(ReferenceEqualityComparer.Instance);
    private Dictionary<Expr, SuccessorPlace> _successorCallPlaces = new(ReferenceEqualityComparer.Instance);

    private (Dictionary<Expr, SuccessorPlace> Literals, Dictionary<Expr, SuccessorPlace> Calls) EnterSuccessorPlaces(Expr argument)
    {
        (Dictionary<Expr, SuccessorPlace>, Dictionary<Expr, SuccessorPlace>) outer = (_successorPartLiterals, _successorCallPlaces);
        _successorPartLiterals = new(ReferenceEqualityComparer.Instance);
        _successorCallPlaces = new(ReferenceEqualityComparer.Instance);
        CollectSuccessorPlaces(argument, SuccessorPlace.Argument);
        return outer;
    }

    private void LeaveSuccessorPlaces((Dictionary<Expr, SuccessorPlace> Literals, Dictionary<Expr, SuccessorPlace> Calls) outer)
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
        SuccessorPlace partPlace = place is SuccessorPlace.Elsewhere or SuccessorPlace.ArgumentField ? place : SuccessorPlace.Part;
        SuccessorPlace armPlace = place == SuccessorPlace.Argument ? SuccessorPlace.Result : place;
        switch (expression)
        {
            case Expr.Lambda:
                return;
            case Expr.If conditional:
                CollectSuccessorPlaces(conditional.Cond, SuccessorPlace.Elsewhere);
                CollectSuccessorPlaces(conditional.Then, armPlace);
                CollectSuccessorPlaces(conditional.Else, armPlace);
                return;
            case Expr.Match match:
                CollectSuccessorPlaces(match.Value, SuccessorPlace.Elsewhere);
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectSuccessorPlaces(matchCase.Body, armPlace);
                }

                return;
            case Expr.Let let:
                CollectSuccessorPlaces(let.Value, SuccessorPlace.Elsewhere);
                CollectSuccessorPlaces(let.Body, armPlace);
                return;
            case Expr.LetRecursive let:
                CollectSuccessorPlaces(let.Body, armPlace);
                return;
            case Expr.Cons cons:
                if (place is SuccessorPlace.Part or SuccessorPlace.ArgumentField)
                {
                    _successorPartLiterals[cons] = place;
                }

                CollectSuccessorPlaces(cons.Head, partPlace);
                CollectSuccessorPlaces(cons.Tail, place);
                return;
            case Expr.ListLit when place is SuccessorPlace.Part or SuccessorPlace.ArgumentField:
                _successorPartLiterals[expression] = place;
                break;
            case Expr.RecordLit or Expr.RecordUpdate:
                partPlace = FieldPlace(place);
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
            CollectSuccessorPlaces(argument, constructor ? FieldPlace(place) : SuccessorPlace.Elsewhere);
        }
    }

    private static SuccessorPlace FieldPlace(SuccessorPlace holder)
        => holder switch
        {
            SuccessorPlace.Elsewhere => SuccessorPlace.Elsewhere,
            SuccessorPlace.Result or SuccessorPlace.Part => SuccessorPlace.Part,
            _ => SuccessorPlace.ArgumentField,
        };

    // The copy's release of what a copied value's cells hold passes a closure by unless the literal
    // is a field of the argument's own constructor (`if c then st else Box([made(i)])`, `[[made(i)]]`,
    // `([made(i)], i)` all kept it): such a head goes to an owned slot like that of a literal which
    // is no part (GRC_NO_SUCCESSORPARTLITERALCLOSUREHEAD).
    private bool CopyReleasesHeadOfSuccessorPart(Expr.ListLit list, TypeRef elementType)
        => _successorPartLiterals.TryGetValue(list, out SuccessorPlace place)
            && !((place == SuccessorPlace.Part || CopiedByHelperForItsType())
                && Prune(elementType) is TypeRef.TFun
                && Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORPARTLITERALCLOSUREHEAD") is null)
            && !(Environment.GetEnvironmentVariable("GRC_NO_HELPERCOPIEDSUCCESSORHEAD") is null
                && CopiedByHelperForItsType());

    // Such a helper passes every other counted head by as well: it takes references of its own and
    // the text of `loop(P([name(i)])(Some(s)))`, with a field of the type `P` itself, or the pair of
    // `loop(P([(name(i), s)]))` was nobody's (GRC_NO_HELPERCOPIEDSUCCESSORHEAD).
    //
    // The copy of a value of a type inside itself (`Maybe(Maybe(List(Int -> Int)))`, a constructor with
    // a field of its own type) is a helper's, which walks the value by its type and knows nothing of
    // the literal it came from: it passes the closures of `loop(Some(Some([made(i)])))` by, though the
    // literal is a field of the argument's own constructor (GRC_NO_HELPERCOPIEDSUCCESSORCLOSUREHEAD).
    private bool CopiedByHelperForItsType()
        => Environment.GetEnvironmentVariable("GRC_NO_HELPERCOPIEDSUCCESSORCLOSUREHEAD") is null
            && _tcoArgumentDestination is { } destination
            && destination.Loop.IsRuntimeManagedSlot(destination.Slot)
            && !destination.Loop.IsRuntimeManagedClosureSlot(destination.Slot)
            && Prune(destination.Loop.GetRuntimeManagedType(destination.Slot)) is TypeRef.TNamedType named
            && NeedsRuntimeManagedAdtNormalizer(named);

    // The same list written with cells (`if c then st else Box(made(i) :: [])`): the copy passes the
    // closure by as well, and nothing kept it (GRC_NO_SUCCESSORPARTCONSCLOSUREHEAD).
    private bool KeepsClosureHeadOfSuccessorPartCell(Expr.Cons cons, TypeRef headType)
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORPARTCONSCLOSUREHEAD") is null
            && Prune(headType) is TypeRef.TFun
            && _successorPartLiterals.TryGetValue(cons, out SuccessorPlace place)
            && (place == SuccessorPlace.Part || CopiedByHelperForItsType())
            && _tcoArgumentDestination is { } destination
            && ReferenceEquals(destination.Loop, _tcoCtx)
            && destination.Loop.IsRuntimeManagedSlot(destination.Slot);

    // A parameter left in the arena takes the successor as it is: no copy at the back edge reads the
    // literal in a field of its constructor (`loop(i - 1)(Bx(made(i))([f(Unit)]))`), so nothing
    // released the text that head is (GRC_NO_UNCOPIEDSUCCESSORFIELDLITERAL).
    private static bool UncopiedSuccessorFieldLiteralRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNCOPIEDSUCCESSORFIELDLITERAL") is null;

    // A literal placed on the reference-counted heap owns its heads itself, and one that is a call's
    // argument keeps them in owned slots of its own.
    private bool IsSuccessorArenaLiteral(Expr.ListLit list, TypeRef elementType, LoweredValueRequest request, bool countedParameter)
        => GeneralRcEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLITERALFRESHHEAD") is null
            && _tcoArgumentDestination is { } destination
            && ReferenceEquals(destination.Loop, _tcoCtx)
            && destination.Loop.IsRuntimeManagedSlot(destination.Slot) == countedParameter
            && !_tcoArgumentCallLiterals.Contains(list)
            && ((!countedParameter && UncopiedSuccessorFieldLiteralRuleEnabled) || !CopyReleasesHeadOfSuccessorPart(list, elementType))
            && !request.EmitsRuntime(LoweredValueRuntimeRepresentation.List);

    // For a parameter left in the arena the literal may be the parameter's value for any number of
    // rounds, so no back edge can release the head: the cell holds an arena copy and the head is
    // released behind it, as in the literal of a successor's join.
    private LoweredValue CopyFreshHeadIntoArenaSuccessorLiteral(Expr.ListLit list, Expr element, LoweredValue head, LoweredValueRequest request)
    {
        TypeRef type = Prune(head.Type);
        if (KeepsLetHeadBesideLoop(list, element, head, request))
        {
            ForgetCallArgumentArenaRetain(head.Temp);
            KeepOwnerBehindArenaValue(head.Temp, type, head.Temp);
            _ = _parkedSuccessorLists.Add((_inst, _generalRcOwnedSlots[^1].Slot));
            NoteFreshHeadOwnedBySlot(head.Temp);
            return head;
        }

        if (KeepsClosureHeadBesideLoop(list, head, request))
        {
            KeepOwnerBehindArenaValue(head.Temp, type, head.Temp);
            _ = _closureListsBehindHolder.Add((_inst, _generalRcOwnedSlots[^1].Slot));
            NoteFreshHeadOwnedBySlot(head.Temp);
            return head;
        }

        return IsSuccessorArenaLiteral(list, head.Type, request, countedParameter: false)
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

    // A counted value a let of the round owns, named in such a literal (`let t = f(Unit) in
    // loop(i - 1)(Bx(wrapOf(i))([t, t]))`): the let releases its own reference at the back edge and
    // the one the arena cell took was nobody's. It goes onto a list beside the loop, released when
    // the loop returns or handed on with a result that reaches it; the value is not copied, since the
    // let may name one that earlier rounds hold as well (GRC_NO_SUCCESSORLITERALLETHEAD).
    private bool KeepsLetHeadBesideLoop(Expr.ListLit list, Expr element, LoweredValue head, LoweredValueRequest request)
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLITERALLETHEAD") is null
            && Prune(head.Type) is not TypeRef.TFun
            && IsSuccessorArenaLiteral(list, head.Type, request, countedParameter: false)
            && !_inCoroutineBody
            && IsCellReferenceOfCountedLet(element, head.Temp)
            && !CanArenaReset(Prune(head.Type))
            && !ContainsUnresolvedLayoutType(Prune(head.Type), [])
            && !ReachesNonRegularType(Prune(head.Type));

    // A closure has no arena copy that leaves its environment behind, so for such a parameter it goes
    // onto a list beside the loop (`loop(i + 1)(match Registry(names = [cell(i)]) with | Registry(xs)
    // -> xs)`), released when the loop returns or handed on with a result that reaches it. The cells
    // holding it stay in the arena as long (GRC_NO_SUCCESSORLITERALCLOSUREBESIDELOOP).
    private bool KeepsClosureHeadBesideLoop(Expr.ListLit list, LoweredValue head, LoweredValueRequest request)
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLITERALCLOSUREBESIDELOOP") is null
            && Prune(head.Type) is TypeRef.TFun function
            && IsSuccessorArenaLiteral(list, function, request, countedParameter: false)
            && !_inCoroutineBody
            && IsNewlyProducedRcTemp(head.Temp)
            && !IsFreshHeadOwnedBySlot(head.Temp)
            && !CollectsCallArgumentRetain(head.Temp)
            && !ContainsUnresolvedLayoutType(function, [])
            && !HasFreeTypeVariables(function);
}
