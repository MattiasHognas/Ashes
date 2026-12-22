using Ashes.Frontend;

namespace Ashes.Semantics;

// A constrained value whose definition is a tuple or list literal (`let p = (pairUp, 1)`, `let fs =
// [pairUp]` over a function generalized over a trait) is lowered as a function of its evidence
// building the literal at every read. An element reading a constrained function is the closure its
// evidence application built, which the dictionary stage hands over counted; the literal is an
// arena aggregate of a type still abstract in the evidence, so it stored that closure with a
// reference nothing released (GRC_NO_EVIDENCEAGGREGATETHUNK).
//
// A read at known evidence asks the value with the tuple-parts request. The value asks each such
// element's stage for its whole result and, when the stage hands it over and its own caller asked,
// writes bit i of the caller's mask for element i. The caller keeps every closure element in an
// owned slot of its own, taking the reference a set bit names and retaining any other counted
// closure, and reads the aggregate rebuilt in the arena over those slots, so the slots' releases
// follow the aggregate's uses as they follow a closure the function applied to its evidence itself.
public sealed partial class Lowering
{
    private static bool EvidenceAggregateThunkEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCEAGGREGATETHUNK") is null;

    // The mask's bits below the list-head and whole-result bits name the elements.
    private const int MaxEvidenceAggregateThunkElements = 32;

    private sealed record EvidenceThunkLiteral(Expr Literal, int Count, bool IsList, HashSet<int> HandedParts);

    // By the constrained value's definition: its name, file and offset.
    private readonly Dictionary<(string Name, string Path, int Offset), EvidenceThunkLiteral> _evidenceThunkLiteralByInfo = [];

    private static (string Name, string Path, int Offset) EvidenceThunkKey(TraitDictionaryFunctionInfo info)
        => (info.Name, info.SourcePath, info.SourceOffset);
    private readonly Dictionary<Expr, EvidenceThunkLiteral> _evidenceThunkLiterals = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expr> _settledEvidenceThunkLiterals = new(ReferenceEqualityComparer.Instance);

    // The literal and index of the element being lowered when it is a constrained value's literal.
    private (Expr? Literal, int Index) _elementEvidenceThunkElement = (null, -1);

    private void NoteEvidenceThunkLiteral(Expr body, TraitDictionaryFunctionInfo info)
    {
        (int count, bool isList) = body switch
        {
            Expr.TupleLit tuple => (tuple.Elements.Count, false),
            Expr.ListLit list => (list.Elements.Count, true),
            _ => (0, false),
        };
        if (!EvidenceAggregateThunkEnabled || count == 0 || count > MaxEvidenceAggregateThunkElements)
        {
            return;
        }

        var literal = new EvidenceThunkLiteral(body, count, isList, []);
        _evidenceThunkLiterals[body] = literal;
        _evidenceThunkLiteralByInfo[EvidenceThunkKey(info)] = literal;
        _settledEvidenceThunkLiterals.Remove(body);
    }

    private (Expr? Literal, int Index) EvidenceThunkElement(Expr? aggregate, int index)
        => aggregate is not null && index >= 0 && _evidenceThunkLiterals.ContainsKey(aggregate)
            ? (aggregate, index)
            : (null, -1);

    // The element's evidence application asking its stage for the whole result when this value's
    // own caller asked for the parts, and the caller's mask bit for the element written when the
    // stage handed it over. Asked otherwise, a stage handing over a copy of its closure left one
    // more closure to an aggregate nothing releases.
    private int ApplyHandingOverEvidenceThunkElement(int functionTemp, List<int> evidenceTemps, Expr literal, int index)
    {
        int applied = ApplyStaticEvidenceArguments(functionTemp, evidenceTemps.Take(evidenceTemps.Count - 1));
        int maskCellTemp = NewTemp();
        Emit(new IrInst.Alloc(maskCellTemp, 8));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreMemOffset(maskCellTemp, 0, zeroTemp));
        int requestTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(requestTemp, TupleResultPartsRequestBit));
        int requestWordTemp = NewTemp();
        Emit(new IrInst.OrInt(requestWordTemp, requestTemp, maskCellTemp));
        int ownWordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(ownWordTemp));
        int shiftTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(shiftTemp, 2));
        int shiftedTemp = NewTemp();
        Emit(new IrInst.ShrInt(shiftedTemp, ownWordTemp, shiftTemp));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        int askedTemp = NewTemp();
        Emit(new IrInst.AndInt(askedTemp, shiftedTemp, oneTemp));
        int wordTemp = NewTemp();
        Emit(new IrInst.MulInt(wordTemp, requestWordTemp, askedTemp));
        int resultTemp = NewTemp();
        Emit(new IrInst.CallClosure(resultTemp, applied, evidenceTemps[^1], wordTemp));
        EmitEvidenceThunkElementBit(maskCellTemp, index);
        _evidenceThunkLiterals[literal].HandedParts.Add(index);
        return resultTemp;
    }

    private void EmitEvidenceThunkElementBit(int maskCellTemp, int index)
    {
        string keptLabel = NewLabel("evidence_thunk_element_kept");
        int maskTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(maskTemp, maskCellTemp, 0));
        EmitJumpUnlessMaskBit(maskTemp, WholeResultHandedOverBit, keptLabel);
        int wordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(wordTemp));
        EmitJumpUnlessMaskBit(wordTemp, TupleResultPartsRequestBit, keptLabel);
        int addressBitsTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(addressBitsTemp, TupleResultPartsMaskAddressBits));
        int addressTemp = NewTemp();
        Emit(new IrInst.AndInt(addressTemp, wordTemp, addressBitsTemp));
        int oldTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(oldTemp, addressTemp, 0));
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, 1L << index));
        int newTemp = NewTemp();
        Emit(new IrInst.OrInt(newTemp, oldTemp, bitTemp));
        Emit(new IrInst.StoreMemOffset(addressTemp, 0, newTemp));
        Emit(new IrInst.Label(keptLabel));
    }

    private void EmitJumpUnlessMaskBit(int wordTemp, long bit, string label)
    {
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, bit));
        int andTemp = NewTemp();
        Emit(new IrInst.AndInt(andTemp, wordTemp, bitTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int setTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(setTemp, andTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(setTemp, label));
    }

    // A literal whose elements report their hand-over is the caller's to ask only when it was built
    // as arena cells holding the elements as they were lowered: a counted aggregate releases its
    // elements itself.
    private (int, TypeRef) SettleEvidenceThunkLiteral(Expr literal, (int Temp, TypeRef Type) lowered)
    {
        if (_evidenceThunkLiterals.TryGetValue(literal, out EvidenceThunkLiteral? noted)
            && noted.HandedParts.Count > 0
            && ArenaLiteralCellCount(lowered.Temp, noted.IsList) == (noted.IsList ? noted.Count : 1))
        {
            _settledEvidenceThunkLiterals.Add(literal);
        }
        else
        {
            _settledEvidenceThunkLiterals.Remove(literal);
        }

        return lowered;
    }

    // The arena cells a literal's value is, following a list's tails; -1 when one is not an arena cell.
    private int ArenaLiteralCellCount(int temp, bool isList)
    {
        int count = 0;
        int current = temp;
        while (DefinitionOf(current) is IrInst.Alloc alloc)
        {
            if (alloc.RuntimeManaged)
            {
                return -1;
            }

            count++;
            if (!isList)
            {
                return count;
            }

            List<IrInst.StoreMemOffset> tails = [.. _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == current && store.OffsetBytes == 8)];
            if (tails.Count != 1)
            {
                return -1;
            }

            current = tails[0].Source;
        }

        return isList && DefinitionOf(current) is IrInst.LoadConstInt { Value: 0 } ? count : -1;
    }

    // The constrained value's literal a read at known evidence can ask, with the closure elements
    // its literal reports on; null when the read's type is not the literal's.
    private EvidenceThunkLiteral? EvidenceThunkLiteralParts(TraitDictionaryFunctionInfo? info, TypeRef resultType)
    {
        if (info is null
            || !EvidenceAggregateThunkEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || IsGeneralRcValueType(resultType)
            || !_evidenceThunkLiteralByInfo.TryGetValue(EvidenceThunkKey(info), out EvidenceThunkLiteral? literal)
            || !_settledEvidenceThunkLiterals.Contains(literal.Literal))
        {
            return null;
        }

        return Prune(resultType) switch
        {
            TypeRef.TTuple tuple when !literal.IsList && tuple.Elements.Count == literal.Count
                && literal.HandedParts.All(part => Prune(tuple.Elements[part]) is TypeRef.TFun) => literal,
            TypeRef.TList list when literal.IsList && Prune(list.Element) is TypeRef.TFun => literal,
            _ => null,
        };
    }

    private int ApplyEvidenceAggregateThunk(int functionTemp, List<int> evidenceTemps, TypeRef resultType, EvidenceThunkLiteral literal)
    {
        int applied = ApplyStaticEvidenceArguments(functionTemp, evidenceTemps, requestLastHandOver: true, out int maskCellTemp);
        int maskTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(maskTemp, maskCellTemp, 0));
        return Prune(resultType) is TypeRef.TTuple tuple
            ? RebuildEvidenceThunkTuple(applied, tuple, maskTemp, literal.HandedParts)
            : RebuildEvidenceThunkList(applied, Prune(((TypeRef.TList)Prune(resultType)).Element), literal, maskTemp);
    }

    private int RebuildEvidenceThunkTuple(int resultTemp, TypeRef.TTuple tuple, int maskTemp, HashSet<int> parts)
    {
        int[] elementTemps = new int[tuple.Elements.Count];
        for (int i = 0; i < elementTemps.Length; i++)
        {
            int elementTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(elementTemp, resultTemp, i * 8));
            elementTemps[i] = parts.Contains(i) ? OwnEvidenceThunkElement(elementTemp, maskTemp, i, Prune(tuple.Elements[i])) : elementTemp;
        }

        int rebuiltTemp = NewTemp();
        Emit(new IrInst.Alloc(rebuiltTemp, elementTemps.Length * 8));
        for (int i = 0; i < elementTemps.Length; i++)
        {
            Emit(new IrInst.StoreMemOffset(rebuiltTemp, i * 8, elementTemps[i]));
        }

        return rebuiltTemp;
    }

    private int RebuildEvidenceThunkList(int resultTemp, TypeRef elementType, EvidenceThunkLiteral literal, int maskTemp)
    {
        int[] headTemps = new int[literal.Count];
        int cellTemp = resultTemp;
        for (int i = 0; i < headTemps.Length; i++)
        {
            int headTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(headTemp, cellTemp, 0));
            headTemps[i] = literal.HandedParts.Contains(i) ? OwnEvidenceThunkElement(headTemp, maskTemp, i, elementType) : headTemp;
            int tailTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(tailTemp, cellTemp, 8));
            cellTemp = tailTemp;
        }

        int rebuiltTemp = cellTemp;
        for (int i = headTemps.Length - 1; i >= 0; i--)
        {
            int consTemp = NewTemp();
            Emit(new IrInst.Alloc(consTemp, 16));
            Emit(new IrInst.StoreMemOffset(consTemp, 0, headTemps[i]));
            Emit(new IrInst.StoreMemOffset(consTemp, 8, rebuiltTemp));
            rebuiltTemp = consTemp;
        }

        return rebuiltTemp;
    }

    // The element kept in an owned slot of the caller's: the reference its mask bit hands over, or
    // a reference of the slot's own to any other counted closure.
    private int OwnEvidenceThunkElement(int elementTemp, int maskTemp, int index, TypeRef type)
    {
        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot);
        Emit(new IrInst.StoreLocal(ownedSlot, elementTemp));
        string takenLabel = NewLabel("evidence_thunk_element_taken");
        int shiftTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(shiftTemp, index));
        int shiftedTemp = NewTemp();
        Emit(new IrInst.ShrInt(shiftedTemp, maskTemp, shiftTemp));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        int bitTemp = NewTemp();
        Emit(new IrInst.AndInt(bitTemp, shiftedTemp, oneTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int notHandedTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(notHandedTemp, bitTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(notHandedTemp, takenLabel));
        EmitSkipUnlessReferenceCounted(elementTemp, takenLabel);
        Emit(new IrInst.RcDup(NewTemp(), elementTemp, RuntimeManaged: true));
        Emit(new IrInst.Label(takenLabel));
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, type);
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, type, owned.Binders, ownedSlot);
        int keptTemp = NewTemp();
        Emit(new IrInst.LoadLocal(keptTemp, ownedSlot));
        return keptTemp;
    }
}
