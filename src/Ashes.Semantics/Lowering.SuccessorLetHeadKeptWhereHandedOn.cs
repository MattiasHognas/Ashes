using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A successor `let` whose body hands the binding to the loop on some of its tail self calls only
/// (<c>let a = match x with | h :: _ -> h :: st | [] -> st in if c then loop(i + 1)(n)(a) else
/// loop(i + 1)(n)(st)</c>): its arena cell took an arena copy of the counted text it holds where it
/// was built, so every round left a copy in an arena the loop never resets, also the rounds that
/// hand on something else. The cell holds the counted text itself instead, by a reference parked in
/// a slot of its own until the round knows where the binding goes: a tail self call no argument of
/// which names the binding, or a name bound from it, releases the reference; one that does puts it
/// on a list kept until the function returns, as the end of the `let` does on a path that leaves
/// without a tail self call (<c>GRC_NO_LETHEADKEPTWHEREHANDEDON</c>).
/// </summary>
public sealed partial class Lowering
{
    private sealed record LetParkingHeads(
        Expr.Let Let,
        TcoContext Loop,
        List<IrInst> Body,
        HashSet<string> Carried,
        List<int> Slots,
        HashSet<int> Parked);

    // The `let` whose value is being lowered, when its cells park the references of their heads.
    private LetParkingHeads? _letValueParkingHeads;

    // The lets with parked references whose body is being lowered, innermost last.
    private readonly List<LetParkingHeads> _letsParkingHeads = [];

    private (int Temp, TypeRef Type) LowerLetParkingHeads(Expr.Let let, Func<(int Temp, TypeRef Type)> lower)
    {
        LetParkingHeads? outerValue = _letValueParkingHeads;
        _ = EnterLetParkingHeads(let);
        try
        {
            return lower();
        }
        finally
        {
            _letValueParkingHeads = outerValue;
        }
    }

    private LetParkingHeads? EnterLetParkingHeads(Expr.Let let)
    {
        _letValueParkingHeads = null;
        if (Environment.GetEnvironmentVariable("GRC_NO_LETHEADKEPTWHEREHANDEDON") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _tcoCtx is not { } loop
            || !IsArenaLoopSuccessorLet(let)
            || InstallsHandlerOrPerforms(let.Body))
        {
            return null;
        }

        HashSet<string> carried = NamesCarrying(let.Name, AllNodesOf(let.Body));
        if (!HasTailSelfCallNamingNone(let.Body, carried, loop))
        {
            return null;
        }

        LetParkingHeads parking = new(let, loop, _inst, carried, [], []);
        _letValueParkingHeads = parking;
        _letsParkingHeads.Add(parking);
        return parking;
    }

    // The value is bound: the cells of the body are not the binding's.
    private void EndLetValueParkingHeads(Expr.Let let)
    {
        if (_letValueParkingHeads is { } parking && ReferenceEquals(parking.Let, let))
        {
            _letValueParkingHeads = null;
        }
    }

    private static bool HasTailSelfCallNamingNone(Expr body, HashSet<string> carried, TcoContext loop)
    {
        switch (body)
        {
            case Expr.If iff:
                return HasTailSelfCallNamingNone(iff.Then, carried, loop) || HasTailSelfCallNamingNone(iff.Else, carried, loop);
            case Expr.Match match:
                return match.Cases.Any(matchCase => HasTailSelfCallNamingNone(matchCase.Body, carried, loop));
            case Expr.Let inner:
                return HasTailSelfCallNamingNone(inner.Body, carried, loop);
            case Expr.Call call:
                List<Expr> arguments = [];
                return CollectCallArgs(call, arguments) is Expr.Var root
                    && string.Equals(root.Name, loop.SelfName, StringComparison.Ordinal)
                    && arguments.Count == loop.ParamCount
                    && !arguments.Exists(argument => MentionsAnyName(argument, carried));
            default:
                return false;
        }
    }

    // The references parked, per function body: each is released or kept by this rule alone.
    private readonly HashSet<(List<IrInst> Body, int Temp)> _parkedHeadsOfSuccessorLetCells = [];

    private bool IsParkedHeadOfSuccessorLetCell(int temp) => _parkedHeadsOfSuccessorLetCells.Contains((_inst, temp));

    // The reference a cell of the value took of its counted head is parked instead of replaced by
    // an arena copy.
    private bool TryParkRetainedHeadOfSuccessorLetCell(int retainedTemp)
    {
        if (_letValueParkingHeads is not { } parking
            || !ReferenceEquals(parking.Loop, _tcoCtx)
            || !ReferenceEquals(parking.Body, _inst))
        {
            return false;
        }

        if (!parking.Parked.Add(retainedTemp))
        {
            return true;
        }

        int slot = NewLocal();
        Emit(new IrInst.StoreLocal(slot, retainedTemp));
        parking.Slots.Add(slot);
        _ = _parkedHeadsOfSuccessorLetCells.Add((_inst, retainedTemp));
        ForgetCallArgumentArenaRetain(retainedTemp);
        return true;
    }

    // The same for a text a later binding keeps (`let a = .. h :: st .. in let b = "b" :: a in if c
    // then loop(b) else loop(st)`), whose cell would store an arena copy made where it is read.
    private int? RetainParkedForKeptSuccessor(int valueTemp, TypeRef type)
    {
        if (Prune(type) is not TypeRef.TStr
            || _letValueParkingHeads is not { } parking
            || !ReferenceEquals(parking.Loop, _tcoCtx)
            || !ReferenceEquals(parking.Body, _inst))
        {
            return null;
        }

        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, valueTemp, RuntimeManaged: true));
        MarkRuntimeManagedTemp(retainedTemp);
        return TryParkRetainedHeadOfSuccessorLetCell(retainedTemp) ? retainedTemp : null;
    }

    // At a tail self call inside such a let's body.
    private void SettleParkedHeadsAtTailSelfCall(TcoContext tco, List<Expr> arguments)
    {
        foreach (LetParkingHeads parking in _letsParkingHeads)
        {
            if (ReferenceEquals(parking.Loop, tco) && ReferenceEquals(parking.Body, _inst))
            {
                SettleParkedHeads(parking, keep: arguments.Exists(argument => MentionsAnyName(argument, parking.Carried)));
            }
        }
    }

    // Behind the let's body, on the paths that leave it with a value.
    private void LeaveLetParkingHeads(Expr.Let let)
    {
        int index = _letsParkingHeads.FindLastIndex(parking => ReferenceEquals(parking.Let, let));
        if (index < 0)
        {
            return;
        }

        LetParkingHeads left = _letsParkingHeads[index];
        _letsParkingHeads.RemoveAt(index);
        if (ReferenceEquals(left.Body, _inst))
        {
            SettleParkedHeads(left, keep: true);
        }
    }

    private void SettleParkedHeads(LetParkingHeads parking, bool keep)
    {
        foreach (int slot in parking.Slots)
        {
            int parkedTemp = NewTemp();
            Emit(new IrInst.LoadLocal(parkedTemp, slot));
            if (keep)
            {
                KeepOwnerBehindArenaValue(parkedTemp, new TypeRef.TStr(), parkedTemp);
            }
            else
            {
                string doneLabel = NewLabel("parked_head_none");
                EmitSkipUnlessReferenceCounted(parkedTemp, doneLabel);
                Emit(new IrInst.RcDrop(parkedTemp, "String", RuntimeManaged: true));
                Emit(new IrInst.Label(doneLabel));
            }

            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(slot, zeroTemp));
        }
    }
}
