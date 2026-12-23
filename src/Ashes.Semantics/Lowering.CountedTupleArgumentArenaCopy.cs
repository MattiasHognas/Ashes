using Ashes.Frontend;

namespace Ashes.Semantics;

// A tuple literal of closures built on the reference-counted heap (`capturePair((a, b))`, a and b
// lets bound to counted closures) and handed to a call whose result is, or holds, a closure of a type
// the closure data gate declines: the arena closure keeps the tuple as it is, so the caller's only
// reference to it was in reach of the result and never released, with a reference to each closure in
// it. The call is handed an arena tuple instead, each closure in it an arena copy running the twin of
// its label and each other part a copy sharing nothing, and the counted tuple is released with its
// parts, as an arena tuple's owners are left to their own scopes
// (Lowering.TupleArgumentClosureOwnerArenaCopy.cs; GRC_NO_COUNTEDTUPLEARGUMENTARENACOPY).
public sealed partial class Lowering
{
    private bool TryCopyCountedTupleOfClosures(Expr argument, int argumentTemp, TypeRef argumentType, TypeRef finalResultType, out int copyTemp)
    {
        copyTemp = argumentTemp;
        if (Environment.GetEnvironmentVariable("GRC_NO_COUNTEDTUPLEARGUMENTARENACOPY") is not null
            || !ArenaClosureOwnerKeptEnabled
            || !ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _collectInferredTraitElaboration
            || _closureLabelFacts is null
            || argument is not Expr.TupleLit literal
            || Prune(argumentType) is not TypeRef.TTuple tuple
            || DefinitionOf(argumentTemp) is not IrInst.Alloc { RuntimeManaged: true }
            || !ResultIsKnownToHoldClosure(finalResultType)
            || CountedResultOwnsItsClosures(finalResultType, new HashSet<string>(StringComparer.Ordinal))
            || !tuple.Elements.Any(element => Prune(element) is TypeRef.TFun)
            || !tuple.Elements.All(IsArenaCopiedTuplePart))
        {
            return false;
        }

        copyTemp = NewTemp();
        Emit(new IrInst.Alloc(copyTemp, tuple.Elements.Count * 8));
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            TypeRef partType = Prune(tuple.Elements[index]);
            int partTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(partTemp, argumentTemp, index * 8));
            if (partType is TypeRef.TFun)
            {
                // The counted tuple is released below with its parts: a closure it took straight
                // from a call that handed it over whole has that one release, not the slot's too.
                TakeClosureFromHandedOverResultSlot(TempStoredInField(argumentTemp, index * 8));
                partTemp = EmitDemotedClosureArenaCopy(partTemp, partType, copyTemp);
            }
            else if (!CanArenaReset(partType))
            {
                partTemp = EmitSharesNothingArenaCopy(partTemp, partType);
            }

            Emit(new IrInst.StoreMemOffset(copyTemp, index * 8, partTemp));
            _arenaCopiedClosureArguments.Add(literal.Elements[index]);
        }

        EmitRuntimeManagedChildDrop(argumentTemp, tuple);
        return true;
    }

    private bool IsArenaCopiedTuplePart(TypeRef element)
    {
        TypeRef type = Prune(element);
        return !ContainsUnresolvedLayoutType(type, [])
            && (type is TypeRef.TFun ? !HasFreeTypeVariables(type) : CanArenaReset(type) || ArgumentArenaCopySharesNothing(type));
    }
}
