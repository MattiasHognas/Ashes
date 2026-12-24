using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A let-scoped settlement declines when the function's result can reach the let's value (a
    // returned element of the taken-over record). When the function copies its result into one
    // holding its own references before it returns, the settlement can run behind that copy instead:
    // the copy retains every part of the record it reaches, so releasing the record's references
    // there leaves the result valid (`GRC_NO_LETSETTLEBEHINDRESULTCOPY`).
    private static bool LetSettleBehindResultCopyEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LETSETTLEBEHINDRESULTCOPY") is null;

    private sealed record LetSettleAwaitingResultCopy(int Id, int Temp, IrInst Anchor, List<IrInst> Body, string Label);

    private readonly List<LetSettleAwaitingResultCopy> _letSettlesAwaitingResultCopy = [];

    private void NoteLetSettleAwaitingResultCopy(int id, int temp, IrInst? anchor, string label)
    {
        if ((LetSettleBehindResultCopyEnabled || LetHolderClosureDemoteEnabled) && anchor is not null)
        {
            _letSettlesAwaitingResultCopy.Add(new LetSettleAwaitingResultCopy(id, temp, anchor, _inst, label));
        }
    }

    // Called once the function's result is a copy holding its own references (or with -1 when it is
    // not): each let settlement of this function whose end is on every path to the return gets a
    // second anchor behind the copy, which runs only where the let's own anchor declines.
    private void AnchorLetSettlesBehindResultCopy(string label, (int Body, int Copy) result, TypeRef resultType, bool loop)
    {
        NoteLetHolderClosureDemotes(label, result.Body, loop);
        ReleaseKeptOwnersBehindResultCopy(loop ? -1 : result.Copy, loop ? -1 : result.Body, resultType);
        int copyTemp = result.Copy;
        List<LetSettleAwaitingResultCopy> awaiting = _letSettlesAwaitingResultCopy.FindAll(entry => string.Equals(entry.Label, label, StringComparison.Ordinal));
        _ = _letSettlesAwaitingResultCopy.RemoveAll(entry => string.Equals(entry.Label, label, StringComparison.Ordinal));
        if (!LetSettleBehindResultCopyEnabled || copyTemp < 0 || loop || _inst.Count == 0 || !(ResultCopyHoldsNoClosure(resultType, []) || _resultCopyOwnsClosureCaptures))
        {
            return;
        }

        foreach (LetSettleAwaitingResultCopy entry in awaiting)
        {
            int anchorIndex = _inst.FindIndex(instruction => ReferenceEquals(instruction, entry.Anchor));
            if (!ReferenceEquals(entry.Body, _inst)
                || anchorIndex < 0
                || !BranchesClosedBetween(_inst, 0, anchorIndex + 1)
                || !_pendingTakenOverSettles.TryGetValue(entry.Id, out PendingTakenOverSettle? settle))
            {
                continue;
            }

            int id = _nextTakenOverSettleId++;
            _pendingTakenOverSettles[id] = settle with { BehindResultCopy = true };
            AnchorTakenOverSettle(_inst[^1], id, entry.Temp);
        }
    }

    // The let's own anchor runs where the function's result is out of the let value's reach; the
    // anchor behind the result copy runs exactly where it does not.
    private bool LetSettleRunsAtAnchor(PendingTakenOverSettle settle)
        => settle.BehindResultCopy ? !LetScopedSettleOutOfReach(settle) : LetScopedSettleOutOfReach(settle);

    // Whether a copy of a value of this type holds its own references to everything it reaches: a
    // closure's copy may still borrow its captures, so a type that can hold one (or a type not known
    // yet) does not qualify.
    private bool ResultCopyHoldsNoClosure(TypeRef type, HashSet<string> visiting)
        => visiting.Count == 0
            ? RememberedTypeAnswer(TypeQuestion.ResultCopyHoldsNoClosure, type, static (lowering, asked) =>
                lowering.WalkResultCopyHoldsNoClosure(asked, new HashSet<string>(StringComparer.Ordinal)))
            : WalkResultCopyHoldsNoClosure(type, visiting);

    private bool WalkResultCopyHoldsNoClosure(TypeRef type, HashSet<string> visiting)
    {
        return Prune(type) switch
        {
            TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TRune or TypeRef.TBool => true,
            TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt => true,
            TypeRef.TList list => ResultCopyHoldsNoClosure(list.Element, visiting),
            TypeRef.TTuple tuple => tuple.Elements.All(element => ResultCopyHoldsNoClosure(element, visiting)),
            TypeRef.TNamedType named => !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && named.TypeArgs.All(argument => ResultCopyHoldsNoClosure(argument, visiting))
                && ConstructorFieldsHoldNoClosure(named.Symbol, visiting),
            _ => false,
        };
    }

    // The declared fields, with the type's own parameters standing for the arguments checked above.
    private bool ConstructorFieldsHoldNoClosure(TypeSymbol symbol, HashSet<string> visiting)
    {
        if (!visiting.Add(symbol.Name))
        {
            return true;
        }

        return symbol.Constructors.All(constructor => constructor.ParameterTypes.All(field => FieldHoldsNoClosure(field, visiting)));
    }

    private bool FieldHoldsNoClosure(TypeRef field, HashSet<string> visiting)
    {
        return Prune(field) switch
        {
            TypeRef.TTypeParam => true,
            TypeRef.TList list => FieldHoldsNoClosure(list.Element, visiting),
            TypeRef.TTuple tuple => tuple.Elements.All(element => FieldHoldsNoClosure(element, visiting)),
            TypeRef.TNamedType named => !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && named.TypeArgs.All(argument => FieldHoldsNoClosure(argument, visiting))
                && ConstructorFieldsHoldNoClosure(named.Symbol, visiting),
            TypeRef pruned => ResultCopyHoldsNoClosure(pruned, visiting),
        };
    }
}
