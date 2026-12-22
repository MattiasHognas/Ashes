using Ashes.Frontend;

namespace Ashes.Semantics;

// A loop that stores a value bound out of an arena parameter in a reference-counted tuple copies
// that value onto the reference-counted heap, cell by cell, once per tuple. Arena values that share
// a subtree (each element's type holding the previous element's) are then copied whole every time,
// which is quadratic in a list the loop only walks.
//
// Within one loop the copy keeps the sharing instead: a table from an arena cell's address to the
// counted copy already made of it, created at the first such copy, holding one reference per entry,
// and released at the loop's return (GRC_NO_SHAREDNORMALIZER). The copying helper of each type has a
// second form that takes the table as its environment word, looks a cell up before copying it and
// hands the table on to the helpers of its fields.
//
// An address names the same cell only while the cell lives, so the table is used only for a value a
// pattern binds out of a loop parameter, read directly from the binding: a part of the value the
// parameter held when the loop was entered, or of whatever a back edge last stored there. A back
// edge that passes that parameter anything but itself or one of its own pattern bindings, or that
// stores a copy of it, empties the table: until then every cell looked up is a part of one live
// immutable value, which nothing reclaims or overwrites.
//
// Cells are entered sparsely: a cell is entered once the cells copied beneath it since the last
// entry reach a threshold, so a value nothing shares costs a lookup per cell and no entry, and a
// shared one is copied again only up to the threshold before a lookup finds the rest.
public sealed partial class Lowering
{
    private static bool SharedNormalizerEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SHAREDNORMALIZER") is null;

    private const string SharedNormalizerNewLabel = "__rcmemo_new";
    private const string SharedNormalizerFindLabel = "__rcmemo_find";
    private const string SharedNormalizerPutLabel = "__rcmemo_put";
    private const string SharedNormalizerFreeLabel = "__rcmemo_free";
    private const string SharedNormalizerDropLabel = "__rcmemo_drop";

    // The table is a byte block (length word, then these words) and a second one of entries.
    private const int MemoEntriesOffset = 8;
    private const int MemoCapacityOffset = 16;
    private const int MemoCountOffset = 24;
    private const int MemoFreshOffset = 32;
    private const int MemoPendingKeyOffset = 40;
    private const int MemoPendingValueOffset = 48;
    private const int MemoHeaderBytes = 48;

    // An entry is the cell's address, complemented so the block never holds an arena pointer, and
    // the counted copy with the index of its type in the bits above an address.
    private const int MemoEntryBytes = 16;
    private const long MemoInitialCapacity = 64;
    private const long MemoMaximumCapacity = 1L << 24;
    private const long MemoEntryThreshold = 8;
    private const int MemoTypeShift = 48;
    private const long MemoValueMask = (1L << MemoTypeShift) - 1;
    private const int MemoMaximumTypes = 30000;

    // Emits the table a copying helper is handed, while a copy that may use one is emitted.
    private Func<int>? _sharedNormalizerEnv;
    private readonly Dictionary<string, string> _sharedNormalizerLabels = new(StringComparer.Ordinal);
    private readonly List<TypeRef.TNamedType> _sharedNormalizerTypes = [];
    private bool _sharedNormalizerHelpersNeeded;

    private bool SharesNormalizerCopies(TypeRef.TNamedType named)
        => _sharedNormalizerEnv is not null
            && (_sharedNormalizerLabels.ContainsKey(Pretty(named)) || _sharedNormalizerTypes.Count < MemoMaximumTypes);

    /// <summary>
    /// The table a tuple element's copy may use, or null: the element is a pattern binding out of a
    /// loop parameter, read directly, in the loop's own frame.
    /// </summary>
    private Func<int>? SharedNormalizerSiteEnv(Expr? source, LoweredValue element)
    {
        if (!SharedNormalizerEnabled
            || _inCoroutineBody
            || _tcoCtx is not { BodyLabel.Length: > 0 } tco
            || source is not Expr.Var variable
            || Lookup(variable.Name) is not Binding.Local local
            || !tco.TryGetPatternBindingOwnership(local.Slot, out PatternBindingOwnershipFact? fact)
            || fact is not { RootParameterOrdinal: >= 0 }
            || fact.RootParameterOrdinal >= tco.ParamSlots.Count
            || !IsDirectReadOfSlot(element.Temp, local.Slot))
        {
            return null;
        }

        int root = fact.RootParameterOrdinal;
        return () =>
        {
            tco.SharedNormalizerRoots.Add(root);
            return EmitSharedNormalizerTable(tco);
        };
    }

    private bool IsDirectReadOfSlot(int temp, int slot)
    {
        for (int index = _inst.Count - 1; index >= 0; index--)
        {
            switch (_inst[index])
            {
                case IrInst.LoadLocal load when load.Target == temp:
                    return load.Slot == slot;
                case IrInst.Borrow borrow when borrow.Target == temp:
                    temp = borrow.SourceTemp;
                    break;
                case IrInst.RcDup duplicate when duplicate.Target == temp:
                    temp = duplicate.SourceTemp;
                    break;
            }
        }

        return false;
    }

    // The loop's table, created at the first copy that asks for it.
    private int EmitSharedNormalizerTable(TcoContext tco)
    {
        if (tco.SharedNormalizerSlot < 0)
        {
            tco.SharedNormalizerSlot = NewLocal();
        }

        _sharedNormalizerHelpersNeeded = true;
        int currentTemp = NewTemp();
        Emit(new IrInst.LoadLocal(currentTemp, tco.SharedNormalizerSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int absentTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(absentTemp, currentTemp, zeroTemp));
        string readyLabel = NewLabel("rcmemo_ready");
        Emit(new IrInst.JumpIfFalse(absentTemp, readyLabel));
        int createdTemp = NewTemp();
        Emit(new IrInst.CallKnown(createdTemp, SharedNormalizerNewLabel, zeroTemp, zeroTemp));
        Emit(new IrInst.StoreLocal(tco.SharedNormalizerSlot, createdTemp));
        Emit(new IrInst.Label(readyLabel));
        int tableTemp = NewTemp();
        Emit(new IrInst.LoadLocal(tableTemp, tco.SharedNormalizerSlot));
        return tableTemp;
    }

    // Releases the loop's table, if one was created, and leaves the slot empty.
    private void EmitSharedNormalizerTableRelease(TcoContext? tco)
    {
        if (tco is null || tco.SharedNormalizerSlot < 0)
        {
            return;
        }

        int tableTemp = NewTemp();
        Emit(new IrInst.LoadLocal(tableTemp, tco.SharedNormalizerSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, tableTemp, zeroTemp));
        string skipLabel = NewLabel("rcmemo_absent");
        Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
        Emit(new IrInst.CallKnown(NewTemp(), SharedNormalizerFreeLabel, zeroTemp, tableTemp));
        Emit(new IrInst.StoreLocal(tco.SharedNormalizerSlot, zeroTemp));
        Emit(new IrInst.Label(skipLabel));
    }

    // The slot starts empty, before the loop's label.
    private void SpliceSharedNormalizerTableEntry(TcoContext? tco, int insertIndex)
    {
        if (tco is null || tco.SharedNormalizerSlot < 0)
        {
            return;
        }

        int zeroTemp = NewTemp();
        _inst.InsertRange(Math.Max(insertIndex, 0),
        [
            new IrInst.LoadConstInt(zeroTemp, 0),
            new IrInst.StoreLocal(tco.SharedNormalizerSlot, zeroTemp),
        ]);
    }

    // Per self-call argument: the parameter itself, or one of its own pattern bindings.
    private bool[] SharedNormalizerStableParts(TcoContext tco, IReadOnlyList<Expr> arguments)
    {
        bool[] stable = new bool[arguments.Count];
        for (int index = 0; index < arguments.Count && index < tco.ParamSlots.Count; index++)
        {
            stable[index] = arguments[index] is Expr.Var variable
                && Lookup(variable.Name) is Binding.Local local
                && (local.Slot == tco.ParamSlots[index]
                    || (tco.TryGetPatternBindingOwnership(local.Slot, out PatternBindingOwnershipFact? fact)
                        && fact is not null
                        && fact.RootParameterOrdinal == index));
        }

        return stable;
    }

    // Behind a back edge's arena block, emitted from `blockStart` on: the table is emptied unless
    // every parameter a copy read its cells from went round unchanged or as a part of itself.
    private void FlushSharedNormalizerTableBehindBackEdge(PendingTcoReset info, int blockStart)
    {
        TcoContext tco = info.Tco;
        if (tco.SharedNormalizerSlot < 0)
        {
            return;
        }

        bool keeps = true;
        foreach (int root in tco.SharedNormalizerRoots)
        {
            keeps &= root < info.SharedNormalizerStableParts.Length
                && info.SharedNormalizerStableParts[root]
                && root < info.ParamSlots.Length
                && !StoresLocalSince(blockStart, info.ParamSlots[root]);
        }

        if (!keeps)
        {
            EmitSharedNormalizerTableRelease(tco);
        }
    }

    private bool StoresLocalSince(int start, int slot)
    {
        for (int index = Math.Max(start, 0); index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.StoreLocal store && store.Slot == slot)
            {
                return true;
            }
        }

        return false;
    }

    private string SynthesizeSharedNormalizer(TypeRef.TNamedType named)
    {
        RequireRegularType(named, "reference-counted helper");
        string key = Pretty(named);
        if (_sharedNormalizerLabels.TryGetValue(key, out string? existing))
        {
            return existing;
        }

        string label = $"__rcnorm_shared_{_nextLambdaId++}";
        // Registered before the body, so a field of the same type calls this helper.
        _sharedNormalizerLabels[key] = label;
        _sharedNormalizerTypes.Add(named);
        int typeIndex = _sharedNormalizerTypes.Count;

        SynthesizedBodyState saved = BeginSynthesizedBody();
        Dictionary<int, List<GeneralRcOwnedSlot>>? enclosingLiteralHeads = TakeEnclosingLiteralHeadOwners();
        _sharedNormalizerEnv = () =>
        {
            int tableTemp = NewTemp();
            Emit(new IrInst.LoadLocal(tableTemp, 0));
            return tableTemp;
        };
        NewLocal(); // slot 0: the table
        int argSlot = NewLocal(); // slot 1: the value
        int sourceTemp = NewTemp();
        Emit(new IrInst.LoadLocal(sourceTemp, argSlot));
        int resultTemp = EmitReferenceOrCopy(sourceTemp, () => EmitSharedAdtCopy(sourceTemp, named, typeIndex));
        Emit(new IrInst.Return(resultTemp));
        AddSharedNormalizerFunction(label, key + " shared", CompilerFunctionOwnerKind.Type, key);
        RestoreEnclosingLiteralHeadOwners(enclosingLiteralHeads);
        RestoreEnclosingBodyState(saved);
        return label;
    }

    // The owners of a list literal's heads are kept per instruction list and temp, and a
    // synthesized body shares the list of the function it is synthesized from and numbers its
    // temps from zero: the body is emitted with none, so no copy in it releases, or forgets, an
    // owner of that function's frame.
    private Dictionary<int, List<GeneralRcOwnedSlot>>? TakeEnclosingLiteralHeadOwners()
    {
        _literalHeadOwnersByBody.Remove(_inst, out Dictionary<int, List<GeneralRcOwnedSlot>>? enclosing);
        return enclosing;
    }

    private void RestoreEnclosingLiteralHeadOwners(Dictionary<int, List<GeneralRcOwnedSlot>>? enclosing)
    {
        _literalHeadOwnersByBody.Remove(_inst);
        if (enclosing is not null)
        {
            _literalHeadOwnersByBody[_inst] = enclosing;
        }
    }

    private void AddSharedNormalizerFunction(string label, string discriminator, CompilerFunctionOwnerKind ownerKind, string owner)
        => AddFunction(
            new IrFunction(
                Label: label,
                Instructions: new List<IrInst>(_inst),
                LocalCount: _nextLocalSlot,
                TempCount: _nextTempSlot,
                HasEnvAndArgParams: true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.RuntimeManagedAdtNormalizer,
                CompilerOwner: new CompilerFunctionOwner(ownerKind, owner),
                StableDiscriminator: discriminator));

    private int EmitSharedAdtCopy(int sourceTemp, TypeRef.TNamedType named, int typeIndex)
    {
        TypeSymbol symbol = named.Symbol;
        if (symbol.Constructors.Count == 1 && IsImmortalNullaryNormalizationType(named))
        {
            return EmitRuntimeManagedAdtCopy(sourceTemp, named);
        }

        int resultSlot = NewLocal();
        if (symbol.Constructors.Count == 1)
        {
            EmitSharedConstructorCopy(sourceTemp, named, symbol.Constructors[0], typeIndex, resultSlot);
        }
        else
        {
            int tagTemp = EmitAdtTag(sourceTemp, symbol);
            List<(long Tag, string Label)> cases = symbol.Constructors
                .Select(constructor => ((long)GetConstructorTag(constructor), NewLabel("rcnorm_shared_ctor")))
                .ToList();
            string endLabel = NewLabel("rcnorm_shared_end");
            Emit(new IrInst.SwitchTag(tagTemp, cases, cases[0].Label));
            for (int i = 0; i < symbol.Constructors.Count; i++)
            {
                Emit(new IrInst.Label(cases[i].Label));
                EmitSharedConstructorCopy(sourceTemp, named, symbol.Constructors[i], typeIndex, resultSlot);
                Emit(new IrInst.Jump(endLabel));
            }

            Emit(new IrInst.Label(endLabel));
        }

        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        MarkRuntimeManagedTemp(resultTemp);
        return resultTemp;
    }

    // A constructor with a field the copy descends into is looked up first; one without is a leaf,
    // copied in constant time however often it is shared. A constructor whose every such field is
    // itself copied by a sharing helper costs a constant beside what those helpers count, and is
    // entered at the threshold; any other holds a string, a list or another value of unbounded
    // size, and is entered whenever it is copied.
    private void EmitSharedConstructorCopy(int sourceTemp, TypeRef.TNamedType named, ConstructorSymbol constructor, int typeIndex, int resultSlot)
    {
        List<TypeRef> deepFields = Enumerable.Range(0, constructor.Arity)
            .Select(index => Prune(InstantiateConstructorParameterType(constructor, index, named)))
            .Where(field => !CanArenaReset(field))
            .ToList();
        bool descends = deepFields.Count > 0;
        bool counted = deepFields.All(field => field is TypeRef.TNamedType fieldType && NeedsRuntimeManagedAdtNormalizer(fieldType) && SharesNormalizerCopies(fieldType));
        if (!descends)
        {
            Emit(new IrInst.StoreLocal(resultSlot, EmitRuntimeManagedConstructorCopy(sourceTemp, named, constructor)));
            return;
        }

        int tableTemp = _sharedNormalizerEnv!();
        int foundTemp = NewTemp();
        Emit(new IrInst.CallKnown(foundTemp, SharedNormalizerFindLabel, tableTemp, sourceTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int hitTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(hitTemp, foundTemp, zeroTemp));
        string missLabel = NewLabel("rcnorm_shared_miss");
        string doneLabel = NewLabel("rcnorm_shared_done");
        Emit(new IrInst.JumpIfFalse(hitTemp, missLabel));
        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, EmitMemoValueOf(foundTemp), RuntimeManaged: true));
        Emit(new IrInst.StoreLocal(resultSlot, retainedTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(missLabel));
        int beforeTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(beforeTemp, tableTemp, MemoFreshOffset));
        int copiedTemp = EmitRuntimeManagedConstructorCopy(sourceTemp, named, constructor);
        EmitSharedCopyEntry(tableTemp, sourceTemp, copiedTemp, beforeTemp, typeIndex, counted ? MemoEntryThreshold : 1);
        Emit(new IrInst.StoreLocal(resultSlot, copiedTemp));
        Emit(new IrInst.Label(doneLabel));
    }

    // Counts the cell just copied; with the threshold reached, enters it and starts the count again
    // from where it stood before the cell's fields were copied.
    private void EmitSharedCopyEntry(int tableTemp, int sourceTemp, int copiedTemp, int beforeTemp, int typeIndex, long threshold)
    {
        int freshTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(freshTemp, tableTemp, MemoFreshOffset));
        int countedTemp = EmitMemoAdd(freshTemp, 1);
        int grownTemp = NewTemp();
        Emit(new IrInst.SubInt(grownTemp, countedTemp, beforeTemp));
        int reachedTemp = NewTemp();
        Emit(new IrInst.CmpIntGe(reachedTemp, grownTemp, EmitMemoConst(threshold)));
        string belowLabel = NewLabel("rcnorm_shared_below");
        string countedLabel = NewLabel("rcnorm_shared_counted");
        Emit(new IrInst.JumpIfFalse(reachedTemp, belowLabel));
        int keyTemp = NewTemp();
        Emit(new IrInst.XorInt(keyTemp, sourceTemp, EmitMemoConst(-1)));
        Emit(new IrInst.StoreMemOffset(tableTemp, MemoPendingKeyOffset, keyTemp));
        int taggedTemp = NewTemp();
        Emit(new IrInst.OrInt(taggedTemp, copiedTemp, EmitMemoConst((long)typeIndex << MemoTypeShift)));
        Emit(new IrInst.StoreMemOffset(tableTemp, MemoPendingValueOffset, taggedTemp));
        Emit(new IrInst.CallKnown(NewTemp(), SharedNormalizerPutLabel, tableTemp, EmitMemoConst(0)));
        Emit(new IrInst.StoreMemOffset(tableTemp, MemoFreshOffset, beforeTemp));
        Emit(new IrInst.Jump(countedLabel));
        Emit(new IrInst.Label(belowLabel));
        Emit(new IrInst.StoreMemOffset(tableTemp, MemoFreshOffset, countedTemp));
        Emit(new IrInst.Label(countedLabel));
    }

    private int EmitMemoConst(long value)
    {
        int temp = NewTemp();
        Emit(new IrInst.LoadConstInt(temp, value));
        return temp;
    }

    private int EmitMemoAdd(int valueTemp, long amount)
    {
        int temp = NewTemp();
        Emit(new IrInst.AddInt(temp, valueTemp, EmitMemoConst(amount)));
        return temp;
    }

    private int EmitMemoLoad(int baseTemp, int offsetBytes)
    {
        int temp = NewTemp();
        Emit(new IrInst.LoadMemOffset(temp, baseTemp, offsetBytes));
        return temp;
    }

    private int EmitMemoValueOf(int wordTemp)
    {
        int temp = NewTemp();
        Emit(new IrInst.AndInt(temp, wordTemp, EmitMemoConst(MemoValueMask)));
        return temp;
    }

    // The address of entry `indexTemp` in the entries block.
    private int EmitMemoEntryAddress(int entriesTemp, int indexTemp)
    {
        int scaledTemp = NewTemp();
        Emit(new IrInst.MulInt(scaledTemp, indexTemp, EmitMemoConst(MemoEntryBytes)));
        int offsetTemp = EmitMemoAdd(scaledTemp, HeapLayouts.WordSizeBytes);
        int addressTemp = NewTemp();
        Emit(new IrInst.AddInt(addressTemp, entriesTemp, offsetTemp));
        return addressTemp;
    }

    // Leaves in `addressSlot` the entry holding the complemented key, or the first empty entry of
    // its probe sequence. The table is never full, so the sequence ends.
    private void EmitMemoProbe(int entriesTemp, int capacityTemp, int complementedKeyTemp, int addressSlot)
    {
        int maskTemp = EmitMemoAdd(capacityTemp, -1);
        int keyTemp = NewTemp();
        Emit(new IrInst.XorInt(keyTemp, complementedKeyTemp, EmitMemoConst(-1)));
        int shiftedTemp = NewTemp();
        Emit(new IrInst.ShrInt(shiftedTemp, keyTemp, EmitMemoConst(4)));
        int productTemp = NewTemp();
        Emit(new IrInst.MulInt(productTemp, shiftedTemp, EmitMemoConst(unchecked((long)0x9E3779B97F4A7C15UL))));
        int highTemp = NewTemp();
        Emit(new IrInst.ShrInt(highTemp, productTemp, EmitMemoConst(40)));
        int startTemp = NewTemp();
        Emit(new IrInst.AndInt(startTemp, highTemp, maskTemp));
        int indexSlot = NewLocal();
        Emit(new IrInst.StoreLocal(indexSlot, startTemp));
        string loopLabel = NewLabel("rcmemo_probe");
        string nextLabel = NewLabel("rcmemo_probe_next");
        string foundLabel = NewLabel("rcmemo_probe_found");
        Emit(new IrInst.Label(loopLabel));
        int indexTemp = NewTemp();
        Emit(new IrInst.LoadLocal(indexTemp, indexSlot));
        int addressTemp = EmitMemoEntryAddress(entriesTemp, indexTemp);
        Emit(new IrInst.StoreLocal(addressSlot, addressTemp));
        int heldTemp = EmitMemoLoad(addressTemp, 0);
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, heldTemp, complementedKeyTemp));
        int emptyTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(emptyTemp, heldTemp, EmitMemoConst(0)));
        int stopTemp = NewTemp();
        Emit(new IrInst.OrInt(stopTemp, sameTemp, emptyTemp));
        Emit(new IrInst.JumpIfFalse(stopTemp, nextLabel));
        Emit(new IrInst.Jump(foundLabel));
        Emit(new IrInst.Label(nextLabel));
        int advancedTemp = NewTemp();
        Emit(new IrInst.AndInt(advancedTemp, EmitMemoAdd(indexTemp, 1), maskTemp));
        Emit(new IrInst.StoreLocal(indexSlot, advancedTemp));
        Emit(new IrInst.Jump(loopLabel));
        Emit(new IrInst.Label(foundLabel));
    }

    /// <summary>
    /// The table's own functions, synthesized once the program's copies are all lowered: by then
    /// every type a table can hold is known, which the release of an entry dispatches on.
    /// </summary>
    private void SynthesizeSharedNormalizerHelpers()
    {
        if (!_sharedNormalizerHelpersNeeded)
        {
            return;
        }

        _sharedNormalizerHelpersNeeded = false;
        SynthesizeSharedNormalizerHelper(SharedNormalizerNewLabel, EmitMemoNewBody);
        SynthesizeSharedNormalizerHelper(SharedNormalizerFindLabel, EmitMemoFindBody);
        SynthesizeSharedNormalizerHelper(SharedNormalizerPutLabel, EmitMemoPutBody);
        SynthesizeSharedNormalizerHelper(SharedNormalizerFreeLabel, EmitMemoFreeBody);
        SynthesizeSharedNormalizerHelper(SharedNormalizerDropLabel, EmitMemoDropBody);
    }

    private void SynthesizeSharedNormalizerHelper(string label, Action emitBody)
    {
        SynthesizedBodyState saved = BeginSynthesizedBody();
        Dictionary<int, List<GeneralRcOwnedSlot>>? enclosingLiteralHeads = TakeEnclosingLiteralHeadOwners();
        NewLocal(); // slot 0: env
        NewLocal(); // slot 1: argument
        emitBody();
        AddSharedNormalizerFunction(label, label, CompilerFunctionOwnerKind.Program, "shared normalizer table");
        RestoreEnclosingLiteralHeadOwners(enclosingLiteralHeads);
        RestoreEnclosingBodyState(saved);
    }

    private void EmitMemoNewBody()
    {
        int headerTemp = NewTemp();
        Emit(new IrInst.BytesAllocate(headerTemp, EmitMemoConst(MemoHeaderBytes)));
        int entriesTemp = NewTemp();
        Emit(new IrInst.BytesAllocate(entriesTemp, EmitMemoConst(MemoInitialCapacity * MemoEntryBytes)));
        Emit(new IrInst.StoreMemOffset(headerTemp, MemoEntriesOffset, entriesTemp));
        Emit(new IrInst.StoreMemOffset(headerTemp, MemoCapacityOffset, EmitMemoConst(MemoInitialCapacity)));
        Emit(new IrInst.Return(headerTemp));
    }

    // env: the table; argument: the arena cell. The entry's value word, or zero.
    private void EmitMemoFindBody()
    {
        int tableTemp = NewTemp();
        Emit(new IrInst.LoadLocal(tableTemp, 0));
        int cellTemp = NewTemp();
        Emit(new IrInst.LoadLocal(cellTemp, 1));
        int keyTemp = NewTemp();
        Emit(new IrInst.XorInt(keyTemp, cellTemp, EmitMemoConst(-1)));
        int addressSlot = NewLocal();
        EmitMemoProbe(EmitMemoLoad(tableTemp, MemoEntriesOffset), EmitMemoLoad(tableTemp, MemoCapacityOffset), keyTemp, addressSlot);
        int addressTemp = NewTemp();
        Emit(new IrInst.LoadLocal(addressTemp, addressSlot));
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, EmitMemoConst(0)));
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, EmitMemoLoad(addressTemp, 0), keyTemp));
        string missLabel = NewLabel("rcmemo_find_miss");
        Emit(new IrInst.JumpIfFalse(sameTemp, missLabel));
        Emit(new IrInst.StoreLocal(resultSlot, EmitMemoLoad(addressTemp, HeapLayouts.WordSizeBytes)));
        Emit(new IrInst.Label(missLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        Emit(new IrInst.Return(resultTemp));
    }

    // env: the table, whose pending words hold the complemented key and the tagged copy. The
    // table takes a reference to the copy. At its largest size and three quarters full, the table
    // enters nothing more.
    private void EmitMemoPutBody()
    {
        int tableTemp = NewTemp();
        Emit(new IrInst.LoadLocal(tableTemp, 0));
        int zeroTemp = EmitMemoConst(0);
        int capacityTemp = EmitMemoLoad(tableTemp, MemoCapacityOffset);
        int quadrupledTemp = NewTemp();
        Emit(new IrInst.MulInt(quadrupledTemp, EmitMemoLoad(tableTemp, MemoCountOffset), EmitMemoConst(4)));
        int tripledTemp = NewTemp();
        Emit(new IrInst.MulInt(tripledTemp, capacityTemp, EmitMemoConst(3)));
        int roomyTemp = NewTemp();
        Emit(new IrInst.CmpIntLt(roomyTemp, quadrupledTemp, tripledTemp));
        string growLabel = NewLabel("rcmemo_put_grow");
        string insertLabel = NewLabel("rcmemo_put_insert");
        string doneLabel = NewLabel("rcmemo_put_done");
        Emit(new IrInst.JumpIfFalse(roomyTemp, growLabel));
        Emit(new IrInst.Jump(insertLabel));
        Emit(new IrInst.Label(growLabel));
        int growableTemp = NewTemp();
        Emit(new IrInst.CmpIntLt(growableTemp, capacityTemp, EmitMemoConst(MemoMaximumCapacity)));
        Emit(new IrInst.JumpIfFalse(growableTemp, doneLabel));
        EmitMemoGrow(tableTemp);
        Emit(new IrInst.Label(insertLabel));
        int keyTemp = EmitMemoLoad(tableTemp, MemoPendingKeyOffset);
        int addressSlot = NewLocal();
        EmitMemoProbe(EmitMemoLoad(tableTemp, MemoEntriesOffset), EmitMemoLoad(tableTemp, MemoCapacityOffset), keyTemp, addressSlot);
        int addressTemp = NewTemp();
        Emit(new IrInst.LoadLocal(addressTemp, addressSlot));
        int vacantTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(vacantTemp, EmitMemoLoad(addressTemp, 0), zeroTemp));
        Emit(new IrInst.JumpIfFalse(vacantTemp, doneLabel));
        int valueTemp = EmitMemoLoad(tableTemp, MemoPendingValueOffset);
        Emit(new IrInst.StoreMemOffset(addressTemp, 0, keyTemp));
        Emit(new IrInst.StoreMemOffset(addressTemp, HeapLayouts.WordSizeBytes, valueTemp));
        Emit(new IrInst.StoreMemOffset(tableTemp, MemoCountOffset, EmitMemoAdd(EmitMemoLoad(tableTemp, MemoCountOffset), 1)));
        Emit(new IrInst.RcDup(NewTemp(), EmitMemoValueOf(valueTemp), RuntimeManaged: true));
        Emit(new IrInst.Label(doneLabel));
        Emit(new IrInst.Return(zeroTemp));
    }

    // Doubles the entries block, re-entering every entry, and releases the old block.
    private void EmitMemoGrow(int tableTemp)
    {
        int oldEntriesTemp = EmitMemoLoad(tableTemp, MemoEntriesOffset);
        int oldCapacityTemp = EmitMemoLoad(tableTemp, MemoCapacityOffset);
        int newCapacityTemp = NewTemp();
        Emit(new IrInst.MulInt(newCapacityTemp, oldCapacityTemp, EmitMemoConst(2)));
        int lengthTemp = NewTemp();
        Emit(new IrInst.MulInt(lengthTemp, newCapacityTemp, EmitMemoConst(MemoEntryBytes)));
        int newEntriesTemp = NewTemp();
        Emit(new IrInst.BytesAllocate(newEntriesTemp, lengthTemp));
        int indexSlot = NewLocal();
        int addressSlot = NewLocal();
        Emit(new IrInst.StoreLocal(indexSlot, EmitMemoConst(0)));
        string loopLabel = NewLabel("rcmemo_grow");
        string nextLabel = NewLabel("rcmemo_grow_next");
        string endLabel = NewLabel("rcmemo_grow_end");
        Emit(new IrInst.Label(loopLabel));
        int indexTemp = NewTemp();
        Emit(new IrInst.LoadLocal(indexTemp, indexSlot));
        int moreTemp = NewTemp();
        Emit(new IrInst.CmpIntLt(moreTemp, indexTemp, oldCapacityTemp));
        Emit(new IrInst.JumpIfFalse(moreTemp, endLabel));
        int sourceTemp = EmitMemoEntryAddress(oldEntriesTemp, indexTemp);
        int keyTemp = EmitMemoLoad(sourceTemp, 0);
        int heldTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(heldTemp, keyTemp, EmitMemoConst(0)));
        Emit(new IrInst.JumpIfFalse(heldTemp, nextLabel));
        EmitMemoProbe(newEntriesTemp, newCapacityTemp, keyTemp, addressSlot);
        int targetTemp = NewTemp();
        Emit(new IrInst.LoadLocal(targetTemp, addressSlot));
        Emit(new IrInst.StoreMemOffset(targetTemp, 0, keyTemp));
        Emit(new IrInst.StoreMemOffset(targetTemp, HeapLayouts.WordSizeBytes, EmitMemoLoad(sourceTemp, HeapLayouts.WordSizeBytes)));
        Emit(new IrInst.Label(nextLabel));
        Emit(new IrInst.StoreLocal(indexSlot, EmitMemoAdd(indexTemp, 1)));
        Emit(new IrInst.Jump(loopLabel));
        Emit(new IrInst.Label(endLabel));
        Emit(new IrInst.StoreMemOffset(tableTemp, MemoEntriesOffset, newEntriesTemp));
        Emit(new IrInst.StoreMemOffset(tableTemp, MemoCapacityOffset, newCapacityTemp));
        Emit(new IrInst.RcDrop(oldEntriesTemp, "Bytes", RuntimeManaged: true));
    }

    // argument: the table. Releases each entry's reference, then both blocks.
    private void EmitMemoFreeBody()
    {
        int tableTemp = NewTemp();
        Emit(new IrInst.LoadLocal(tableTemp, 1));
        int entriesTemp = EmitMemoLoad(tableTemp, MemoEntriesOffset);
        int capacityTemp = EmitMemoLoad(tableTemp, MemoCapacityOffset);
        int zeroTemp = EmitMemoConst(0);
        int indexSlot = NewLocal();
        Emit(new IrInst.StoreLocal(indexSlot, zeroTemp));
        string loopLabel = NewLabel("rcmemo_free");
        string nextLabel = NewLabel("rcmemo_free_next");
        string endLabel = NewLabel("rcmemo_free_end");
        Emit(new IrInst.Label(loopLabel));
        int indexTemp = NewTemp();
        Emit(new IrInst.LoadLocal(indexTemp, indexSlot));
        int moreTemp = NewTemp();
        Emit(new IrInst.CmpIntLt(moreTemp, indexTemp, capacityTemp));
        Emit(new IrInst.JumpIfFalse(moreTemp, endLabel));
        int addressTemp = EmitMemoEntryAddress(entriesTemp, indexTemp);
        int heldTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(heldTemp, EmitMemoLoad(addressTemp, 0), zeroTemp));
        Emit(new IrInst.JumpIfFalse(heldTemp, nextLabel));
        int wordTemp = EmitMemoLoad(addressTemp, HeapLayouts.WordSizeBytes);
        int typeTemp = NewTemp();
        Emit(new IrInst.ShrInt(typeTemp, wordTemp, EmitMemoConst(MemoTypeShift)));
        Emit(new IrInst.CallKnown(NewTemp(), SharedNormalizerDropLabel, typeTemp, EmitMemoValueOf(wordTemp)));
        Emit(new IrInst.Label(nextLabel));
        Emit(new IrInst.StoreLocal(indexSlot, EmitMemoAdd(indexTemp, 1)));
        Emit(new IrInst.Jump(loopLabel));
        Emit(new IrInst.Label(endLabel));
        Emit(new IrInst.RcDrop(entriesTemp, "Bytes", RuntimeManaged: true));
        Emit(new IrInst.RcDrop(tableTemp, "Bytes", RuntimeManaged: true));
        Emit(new IrInst.Return(zeroTemp));
    }

    // env: the index of the value's type; argument: the value. Releases one reference to it.
    private void EmitMemoDropBody()
    {
        int typeTemp = NewTemp();
        Emit(new IrInst.LoadLocal(typeTemp, 0));
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, 1));
        string endLabel = NewLabel("rcmemo_drop_end");
        List<(long Tag, string Label)> cases = _sharedNormalizerTypes
            .Select((_, index) => ((long)index + 1, NewLabel("rcmemo_drop_type")))
            .ToList();
        Emit(new IrInst.SwitchTag(typeTemp, cases, endLabel));
        for (int index = 0; index < _sharedNormalizerTypes.Count; index++)
        {
            Emit(new IrInst.Label(cases[index].Label));
            EmitRuntimeManagedChildDrop(valueTemp, _sharedNormalizerTypes[index]);
            Emit(new IrInst.Jump(endLabel));
        }

        Emit(new IrInst.Label(endLabel));
        Emit(new IrInst.Return(EmitMemoConst(0)));
    }
}
