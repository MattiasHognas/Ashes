using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

// A call whose result type has no copy-out strategy (a recursive or generic ADT, or an aggregate
// reaching one) leaves its result in the arena, so the call's window can never be reset: every
// allocation the callee made, garbage included, stays until the caller's own window ends. A
// state-threading program whose state reaches such a type therefore keeps everything it ever
// allocated.
//
// Such a result is normalized into the reference-counted heap instead, by a helper synthesized
// once per concrete type. The helper copies the arena cells of the result and takes a reference
// to every reference-counted part it reaches, so a result built mostly from an older
// reference-counted value copies only its new cells. After the copy the call's window is reset.
public sealed partial class Lowering
{
    private readonly Dictionary<string, string> _runtimeManagedAdtNormalizerLabels = new(StringComparer.Ordinal);

    private readonly Dictionary<TypeRef, bool> _generalRcAdmissibleByResolvedType =
        new(ConcreteTypeRefEqualityComparer.Instance);

    /// <summary>
    /// True when a value of <paramref name="type"/> can be normalized whole into the
    /// reference-counted heap: a resolved graph of inline values, strings, byte buffers, big
    /// integers, lists, tuples and algebraic data types, including recursive and generic ones.
    /// Closures are admitted as parts of such a graph when their type is admitted to
    /// reference-counted data; other closures, resources, tasks and unresolved types are excluded.
    /// </summary>
    private bool IsGeneralRcAdmissible(TypeRef type)
    {
        TypeRef pruned = Prune(type);
        if (ValueTypeRemainsAbstract(pruned) || pruned is TypeRef.TFun)
        {
            return false;
        }

        if (_generalRcAdmissibleByResolvedType.TryGetValue(pruned, out bool cached))
        {
            return cached;
        }

        bool result = IsGeneralRcAdmissible(pruned, new HashSet<string>(StringComparer.Ordinal));
        _generalRcAdmissibleByResolvedType[pruned] = result;
        return result;
    }

    private bool IsGeneralRcAdmissible(TypeRef type, HashSet<string> path)
    {
        TypeRef pruned = Prune(type);
        if (CanArenaReset(pruned))
        {
            return true;
        }

        return pruned switch
        {
            TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt => true,
            TypeRef.TList list => IsGeneralRcAdmissible(list.Element, path),
            TypeRef.TTuple tuple => tuple.Elements.All(element => IsGeneralRcAdmissible(element, path)),
            TypeRef.TNamedType named => IsGeneralRcAdmissibleNamed(named, path),
            TypeRef.TFun => ClosureFieldRuleEnabled && IsClosureDataAdmissible(pruned),
            _ => false,
        };
    }

    // A closure is a reference-counted child of a tuple, record, variant or list when its type is
    // admitted to reference-counted data: every closure of the type carries the
    // environment-owned-when-copied bit, so the aggregate's copy holds the closure's own references
    // and its release drops it. A closure on its own keeps its own representation rules.
    private static bool ClosureFieldRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSUREFIELD") is null;

    private bool IsGeneralRcAdmissibleNamed(TypeRef.TNamedType named, HashSet<string> path)
    {
        TypeSymbol symbol = named.Symbol;
        if (symbol.Constructors.Count == 0
            || BuiltinRegistry.IsResourceTypeName(symbol.Name)
            || string.Equals(symbol.Name, "Task", StringComparison.Ordinal)
            || named.TypeArgs.Count != symbol.TypeParameters.Count
            || IsNonRegularRecursiveType(named))
        {
            return false;
        }

        string key = Pretty(named);
        if (!path.Add(key))
        {
            return true;
        }

        bool admissible = symbol.Constructors.All(constructor =>
            Enumerable.Range(0, constructor.Arity).All(index =>
                IsGeneralRcAdmissible(InstantiateConstructorParameterType(constructor, index, named), path)));
        path.Remove(key);
        return admissible;
    }

    /// <summary>
    /// The named type a call-result normalization reaches only through the synthesized helper:
    /// admissible, and not one the inline normalization already expresses.
    /// </summary>
    private bool NeedsRuntimeManagedAdtNormalizer(TypeRef.TNamedType named) =>
        !CanCopyOutAdt(named, out _)
        && !CanRuntimeManageTcoAdt(named)
        && IsGeneralRcAdmissible(named);

    // Values of these types follow one ownership contract of their own, kept apart from the
    // placement of the other runtime-managed values: they are passed borrowed and returned owned.
    // A function returning one normalizes its result itself; every owned value a function holds
    // (a call result) sits in a slot of its own, released once the function's result, or the
    // loop's successor state, holds its own references.
    private bool GeneralRcEnabled =>
        !string.Equals(Environment.GetEnvironmentVariable("ASHES_NO_GENERAL_RC"), "1", StringComparison.Ordinal)
        && CanTestRepresentation
        && AllowsOrdinaryRcPlacement
        && AllowsAsyncIndependentRcPlacement
        && !ProgramMayRunUnderLiveHandlerPost
        && (!_inCoroutineBody || _asyncBodyContract)
        && !InReuseSpecializationBody;

    // The contract is one calling convention for the whole program, and a function that may run
    // while a one-shot handler's post is pending keeps its values in the arena the post captures
    // (see AllowsOrdinaryRcPlacement): a program where any function may do so keeps the contract
    // off everywhere. Declared capabilities alone (a `provide`, an operation no `handle` catches)
    // leave nothing pending. The inferred-trait discovery pass runs before the handler analysis and
    // keeps the conservative answer. This holds for the first lowering only: a program a handle
    // can leave a post in is lowered a second time with every post owning its captures
    // (LowerWithOwnedPosts), where no handle seeds the analysis and the contract is on, and that
    // lowering is the one kept unless some post could not be made to own what it captures.
    private bool ProgramMayRunUnderLiveHandlerPost =>
        CapabilityGlobalCount > 0
        && (_collectInferredTraitElaboration
            || !_maAnalyzed
            || _maEntryMayExecuteUnderLiveHandlerPost
            || _maFunctionsMayExecuteUnderLiveHandlerPost.Count > 0);

    // A reuse specialization builds its result in the persistent region, and the loop calling it
    // keeps that parameter there: nothing in its body takes or hands over an owned value, or each
    // update would copy the structure onto the reference-counted heap for no one to release.
    private bool InReuseSpecializationBody =>
        _inSpecialization && !_inTraitOperatorSpecialization && _specFreshInputNames is not null;

    // FreshSlot, inside a loop, holds 1 once this iteration stored the slot's value and 0 once a back
    // edge left the value to a successor: only a value this iteration produced can be proven out of
    // its successors' reach by their being the loop's own parameters.
    // Predecessor marks the slot holding what a call's owned slot held before this iteration stored
    // it again: an earlier iteration's value, left to a successor, that the loop still owns.
    // Branches names the match arms and if branches the slot was stored inside, outermost first.
    // Binders are the source names bound to the value or to its parts (the let it is bound by, the
    // pattern bindings of a match on it), shared between the slot and its predecessor slot.
    // Origin, on a predecessor, is the owned slot whose earlier value it holds. AliasTemp, on the
    // reference an escaping arena alias keeps of an owner it borrows, is the alias as it was stored.
    // KeptOf, on the list keeping a call's results until the function returns, is the slot each of
    // them was stored in. HandedOwnersOf, on the owners a callee handed over for its arena result,
    // is that result, and BehindHolderTuple tells a tuple holding closure cells from a value of a
    // non-regular type. UnstartedTask marks the slot keeping an operation task nothing may have
    // started, whose release is the task's teardown (Lowering.UnstartedOperationTask.cs), and
    // SpawnedTask one that keeps any task a name uses after its spawn (Lowering.SpawnedTaskKept.cs).
    private sealed record GeneralRcOwnedSlot(int Slot, TypeRef Type, TcoContext? Loop, int FreshSlot = -1, bool Predecessor = false, GeneralRcBranch[]? Branches = null, HashSet<string>? Binders = null, int Origin = -1, bool HandedOverParts = false, bool PartDuplicate = false, int AliasTemp = -1, int KeptOf = -1, int HandedOwnersOf = -1, bool BehindHolderTuple = false, bool UnstartedTask = false, IterationClosureSlots? AppliedClosure = null, bool SpawnedTask = false);

    // Of a slot keeping a closure for one iteration of a loop: the local the closure is read out of
    // besides, and the slot of the list keeping the closures a successor borrows from. It sits on
    // the owned slot itself, since slots are numbered per function: noted by its number, a slot
    // answered for the unrelated slot of the same number in every function lowered after it, whose
    // value a back edge then moved onto a slot no return releases.
    private sealed record IterationClosureSlots(int ClosureSlot, int KeptSlot);

    // One arm of a match or branch of an if, by the join it belongs to.
    private readonly record struct GeneralRcBranch(string Join, int Arm);

    // The arms and branches being lowered, outermost first.
    private readonly List<GeneralRcBranch> _generalRcBranches = [];

    private void EnterGeneralRcBranch(string join, int arm, bool settlesMoves = false)
    {
        _generalRcBranches.Add(new GeneralRcBranch(join, arm));
        _branchScopeCounts.Add((_ownershipScopes.Count, settlesMoves));
    }

    private void LeaveGeneralRcBranch()
    {
        _generalRcBranches.RemoveAt(_generalRcBranches.Count - 1);
        _branchScopeCounts.RemoveAt(_branchScopeCounts.Count - 1);
    }

    // Whether a slot stored inside these branches can hold this iteration's value where the current
    // branches are: not when the two sit in different arms of the same join, which one iteration
    // never both runs. A value an earlier iteration left there is released at its own arm's back
    // edge or at the loop's exit.
    private bool SharesIterationWith(GeneralRcBranch[]? branches)
    {
        if (branches is null)
        {
            return true;
        }

        for (int i = 0; i < branches.Length && i < _generalRcBranches.Count; i++)
        {
            if (branches[i] != _generalRcBranches[i])
            {
                return !string.Equals(branches[i].Join, _generalRcBranches[i].Join, StringComparison.Ordinal);
            }
        }

        return true;
    }

    // Registers the owned slot just stored, marking it this iteration's when it sits in a loop.
    private GeneralRcOwnedSlot RegisterGeneralRcOwnedSlot(int slot, TypeRef type)
    {
        TcoContext? loop = _tcoCtx ?? _generalRcBackEdgeLoop;
        int freshSlot = -1;
        if (loop is not null)
        {
            freshSlot = NewLocal();
            int oneTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(oneTemp, 1));
            Emit(new IrInst.StoreLocal(freshSlot, oneTemp));
        }

        var owned = new GeneralRcOwnedSlot(slot, type, loop, freshSlot, Branches: [.. _generalRcBranches], Binders: new HashSet<string>(StringComparer.Ordinal));
        _generalRcOwnedSlots.Add(owned);
        return owned;
    }

    // Records the names a `let` or a match's patterns bind from a value just lowered, when that
    // value is the read of an owned slot of the loop being lowered: the names through which the
    // slot's value, or a part of it, can reach a successor.
    private void NoteGeneralRcOwnedSlotBinders(int valueTemp, IEnumerable<string> names)
    {
        TcoContext? loop = _tcoCtx ?? _generalRcBackEdgeLoop;
        if (loop is null)
        {
            return;
        }

        List<GeneralRcOwnedSlot> loopSlots = _generalRcOwnedSlots
            .Where(owned => !owned.Predecessor && ReferenceEquals(owned.Loop, loop))
            .ToList();
        NoteBindersOfJoinedHandOvers(valueTemp, loopSlots, names);
        int slot = OwnedSlotReadInto(valueTemp, loopSlots, parts: false);
        if (slot < 0)
        {
            slot = OwnedSlotStoredFrom(valueTemp, loopSlots);
        }

        if (slot < 0)
        {
            return;
        }

        for (int i = loopSlots.Count - 1; i >= 0; i--)
        {
            if (loopSlots[i].Slot == slot)
            {
                loopSlots[i].Binders?.UnionWith(names);
                return;
            }
        }
    }

    // A value a slot keeps as it is (a call's result the callee handed over, stored into the slot only
    // when the mask says so) is bound by the names of the value itself, not of a read of the slot: the
    // names hold the slot's value as much as a read would (GRC_NO_KEPTSLOTVALUEBINDERS).
    private int OwnedSlotStoredFrom(int valueTemp, List<GeneralRcOwnedSlot> loopSlots)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_KEPTSLOTVALUEBINDERS") is not null)
        {
            return -1;
        }

        for (int i = _inst.Count - 1; i >= 0; i--)
        {
            if (_inst[i] is IrInst.StoreLocal store
                && store.Source == valueTemp
                && loopSlots.Exists(owned => owned.Slot == store.Slot))
            {
                return store.Slot;
            }
        }

        return -1;
    }

    private static bool ResolvedMatchBindersRuleEnabled =>
        string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GRC_NO_RESOLVEDMATCHBINDERS"));

    private void NoteResolvedMatchBinders(int valueTemp, IEnumerable<string> names)
    {
        if (ResolvedMatchBindersRuleEnabled)
        {
            NoteGeneralRcOwnedSlotBinders(valueTemp, names);
        }
    }

    // The names every arm of a match binds from its value, noted as binders of the owned slot the
    // value reads.
    private void NoteMatchScrutineeBinders(Expr.Match match, int valueTemp)
    {
        NoteMatchedCellBinders(match);
        if (ResolvedMatchBindersRuleEnabled)
        {
            return;
        }

        HashSet<string> binders = new(StringComparer.Ordinal);
        foreach (MatchCase matchCase in match.Cases)
        {
            CollectPatternBinders(matchCase.Pattern, binders);
        }

        NoteGeneralRcOwnedSlotBinders(valueTemp, binders);
    }

    // Inside a loop, moves what the owned slot about to be stored still holds into a slot of its own:
    // a value an earlier iteration left to a successor (a parameter threaded through a call) that
    // no back edge released. Returns that slot, or -1 outside a loop. With the value's type given, a
    // loop over a non-regular type keeps what that slot still holds itself.
    private int SaveGeneralRcOwnedPredecessor(int ownedSlot, TypeRef? type = null, bool parksClosure = false, TypeRef? replacedFieldType = null, TypeRef? parkedArgumentType = null, bool movesClosureResult = false)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_PREDECESSOR") is not null
            || (_tcoCtx ?? _generalRcBackEdgeLoop) is null)
        {
            return -1;
        }

        int predecessorSlot = NewLocal();
        if (type is not null)
        {
            KeepUnreleasedPredecessorOfNonRegularLoop(predecessorSlot, ownedSlot, type);
            KeepUnreleasedPredecessorOfClosureLoop(predecessorSlot, ownedSlot, type);
            KeepUnreleasedPredecessorOfClosureHolderLoop(predecessorSlot, ownedSlot, type);
        }

        if (parksClosure)
        {
            KeepUnreleasedParkedClosureLink(predecessorSlot);
        }

        if (movesClosureResult)
        {
            KeepOverwrittenClosureResult(predecessorSlot);
        }

        if (replacedFieldType is not null)
        {
            KeepUnreleasedReplacedCellField(predecessorSlot, ownedSlot, replacedFieldType);
        }

        if (parkedArgumentType is not null)
        {
            KeepOverwrittenPredecessor(predecessorSlot, ownedSlot, parkedArgumentType);
        }

        int previousTemp = NewTemp();
        Emit(new IrInst.LoadLocal(previousTemp, ownedSlot));
        Emit(new IrInst.StoreLocal(predecessorSlot, previousTemp));
        return predecessorSlot;
    }

    private void RegisterGeneralRcOwnedPredecessor(int predecessorSlot, TypeRef type, HashSet<string>? binders = null, int origin = -1)
    {
        if (predecessorSlot >= 0)
        {
            _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(predecessorSlot, type, _tcoCtx ?? _generalRcBackEdgeLoop, Predecessor: true, Branches: [.. _generalRcBranches], Binders: binders, Origin: origin));
        }
    }

    // The functions whose compiled result is owned under the contract, and the ones being lowered.
    private readonly HashSet<string> _generalRcOwnedResultLabels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypeRef> _generalRcLabelsInProgress = new(StringComparer.Ordinal);

    // Records a function about to be lowered with its result type, which decides at the function's
    // return whether it normalizes its result; returns the label.
    private string MarkGeneralRcInProgress(string label, TypeRef resultType)
    {
        _generalRcLabelsInProgress[label] = resultType;
        _loweringFunctionLabels.Push(label);
        return label;
    }

    private void LeaveGeneralRcFunction(string label)
    {
        _generalRcLabelsInProgress.Remove(label);
        if (_loweringFunctionLabels.TryPeek(out string? innermost) && string.Equals(innermost, label, StringComparison.Ordinal))
        {
            _loweringFunctionLabels.Pop();
        }
    }

    // The functions being lowered, innermost last.
    private readonly Stack<string> _loweringFunctionLabels = new();

    // The functions whose result join retained a parameter it returns as it is: a caller keeps its
    // own reference to the argument it passes instead of transferring it to the result.
    private readonly HashSet<string> _joinRetainsParameterLabels = new(StringComparer.Ordinal);

    private void RecordJoinRetainsParameter()
    {
        if (_loweringFunctionLabels.TryPeek(out string? label))
        {
            _joinRetainsParameterLabels.Add(label);
        }
    }

    private bool CalleeJoinRetainsParameter(Expr rootExpr)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_NOTRANSFER") is not null
            || !TryResolveKnownFunctionLabel(rootExpr, out string label))
        {
            return false;
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        while (seen.Add(label))
        {
            if (_joinRetainsParameterLabels.Contains(label))
            {
                return true;
            }

            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? nextLabel))
            {
                break;
            }

            label = nextLabel;
        }

        return false;
    }

    /// <summary>
    /// Whether a call of such a result type receives its result owned: from a function compiled
    /// under the contract, or from one still being lowered, since a function of this result type
    /// normalizes its result at its return. A mutually recursive sibling not lowered yet may still
    /// turn out generic and is not assumed.
    /// </summary>
    private bool CalleeReturnsGeneralRcOwned(Expr rootExpr, int argumentCount, TypeRef callResultType)
    {
        if (argumentCount == 0 || !TryResolveKnownFunctionLabel(rootExpr, out string label))
        {
            return false;
        }

        for (int i = 1; i < argumentCount; i++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? nextLabel))
            {
                return false;
            }

            label = nextLabel;
        }

        if (_generalRcOwnedResultLabels.Contains(label))
        {
            return true;
        }

        // A function still being lowered: its own result type may only resolve later, so this call
        // site's concrete one is recorded as a commitment its return keeps (the recursion is
        // monomorphic, so the two are the same type).
        if (!_generalRcLabelsInProgress.ContainsKey(label))
        {
            return false;
        }

        _generalRcCommittedResultTypes[label] = callResultType;
        return true;
    }

    private readonly Dictionary<string, TypeRef> _generalRcCommittedResultTypes = new(StringComparer.Ordinal);

    // The result temp the function being finished retained or copied at its return (temps are
    // numbered per function, so only the current one is kept): it holds its own reference, so the
    // loop's exit that follows releases its parameters instead of transferring one as the result.
    private int _generalRcIndependentResultTemp = -1;

    // The result temp of the function being finished that reads its entry-normalized parameter: the
    // entry adopted or copied that value, so the function owns it and its return hands it over as it
    // is, where a borrowed parameter's read would be retained.
    private int _generalRcOwnedParameterResultTemp = -1;

    private static bool TopLevelReferenceAdoptionRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_TOPREFADOPTION") is null;

    private static bool OwnedParameterResultRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNEDPARAMRESULT") is null;

    private int TakeOwnedParameterResultTemp()
    {
        int temp = _generalRcOwnedParameterResultTemp;
        _generalRcOwnedParameterResultTemp = -1;
        return temp;
    }

    /// <summary>
    /// Marks every closure over a function that normalizes its result at its return, once the whole
    /// program is lowered (a recursive function's own closure is built before its body is done), so
    /// a caller that cannot name the callee takes such a result over owned instead of retaining it.
    /// </summary>
    private void MarkGeneralRcOwnedResultClosures(IrFunction entry)
    {
        foreach (List<IrInst> instructions in _funcs.Select(function => function.Instructions).Append(entry.Instructions))
        {
            for (int i = 0; i < instructions.Count; i++)
            {
                instructions[i] = MarkStageTakeOver(MarkClosureAdoption(instructions[i] switch
                {
                    IrInst.MakeClosure closure when _generalRcOwnedResultLabels.Contains(closure.FuncLabel) || _retainedResultLabels.Contains(closure.FuncLabel) =>
                        closure with { ReturnsGeneralRcOwned = true },
                    IrInst.MakeClosureStack closure when _generalRcOwnedResultLabels.Contains(closure.FuncLabel) || _retainedResultLabels.Contains(closure.FuncLabel) =>
                        closure with { ReturnsGeneralRcOwned = true },
                    IrInst other => other,
                }));
            }
        }
    }

    // A closure built before its function's entry normalization was decided carries a stale
    // adoption bit; the function adopts a handed-over argument all the same.
    private IrInst MarkClosureAdoption(IrInst instruction)
        => instruction switch
        {
            IrInst.MakeClosure closure when OwnsKeptPiece(4) && _runtimeNormalizedFunctionArgumentLabels.Contains(closure.FuncLabel) =>
                closure with { AcceptsRuntimeManagedArgument = true },
            IrInst.MakeClosureStack closure when OwnsKeptPiece(4) && _runtimeNormalizedFunctionArgumentLabels.Contains(closure.FuncLabel) =>
                closure with { AcceptsRuntimeManagedArgument = true },
            _ => instruction,
        };

    /// <summary>
    /// For a call result an indirect closure application produced, the flag its closure's header
    /// carries (1 when the callee returns it owned under the contract); -1 for any other call.
    /// </summary>
    private int TryEmitClosureReturnsGeneralRcOwnedFlag(int resultTemp)
    {
        for (int i = _inst.Count - 1; i >= 0 && i >= _inst.Count - 64; i--)
        {
            if (_inst[i] is IrInst.CallClosure call && call.Target == resultTemp)
            {
                return OrAdoptionOwnedResultFlag(resultTemp, EmitClosureReturnsGeneralRcOwnedFlag(call.ClosureTemp));
            }
        }

        return OrAdoptionOwnedResultFlag(resultTemp, -1);
    }

    private int EmitClosureReturnsGeneralRcOwnedFlag(int closureTemp)
    {
        int packedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(packedTemp, closureTemp, 16));
        int shiftTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(shiftTemp, 60));
        int shiftedTemp = NewTemp();
        Emit(new IrInst.ShrInt(shiftedTemp, packedTemp, shiftTemp));
        int maskTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(maskTemp, 1));
        int flagTemp = NewTemp();
        Emit(new IrInst.AndInt(flagTemp, shiftedTemp, maskTemp));
        return flagTemp;
    }

    // The loop whose back-edge arguments are being lowered, which run with no loop context of their own.
    private TcoContext? _generalRcBackEdgeLoop;

    // The owned slots each back edge releases, captured from the function's own frame when the tail
    // call is lowered (the back edge is emitted later, once the function is finished), by the
    // pending reset's id; and the id of the back edge being emitted.
    private readonly Dictionary<int, List<GeneralRcOwnedSlot>> _generalRcBackEdgeSlots = [];
    private int _generalRcBackEdgeId = -1;

    private void RecordGeneralRcBackEdgeSlots(int pendingId, TcoContext tco, IReadOnlyList<Expr> arguments, IReadOnlyList<int> argumentTemps, IReadOnlyList<TypeRef> argumentTypes)
    {
        NoteSuccessorsOfKeptParts(pendingId, tco, argumentTemps, argumentTypes);
        List<GeneralRcOwnedSlot> loopSlots = _generalRcOwnedSlots
            .Where(owned => ReferenceEquals(owned.Loop, tco) && SharesIterationWith(owned.Branches))
            .ToList();
        _generalRcBackEdgeSlots[pendingId] = loopSlots;
        NoteBackEdgeScope(pendingId);
        _generalRcBackEdgeParameterParts[pendingId] = arguments
            .Select(argument => IsLoopParameterPart(argument, tco))
            .ToArray();
        _generalRcBackEdgeStrictParameterParts[pendingId] = arguments
            .Select(argument => IsStrictLoopParameterPart(argument, tco))
            .ToArray();
        _generalRcBackEdgeArgumentSlots[pendingId] = argumentTemps
            .Select(temp => OwnedSlotReadInto(temp, loopSlots, parts: false))
            .ToArray();
        _generalRcBackEdgeArgumentPartSlots[pendingId] = argumentTemps
            .Select(temp => OwnedSlotReadInto(temp, loopSlots, parts: true))
            .ToArray();
        _generalRcBackEdgeHandedOnPredecessors[pendingId] = loopSlots
            .Where(owned => owned.Predecessor && OnlyHandedToOwnedResults(owned, loopSlots))
            .Select(owned => owned.Slot)
            .ToHashSet();
    }

    // Per back edge, the earlier iteration's values whose only use is to be handed to calls.
    private readonly Dictionary<int, HashSet<int>> _generalRcBackEdgeHandedOnPredecessors = [];

    // Whether the value an earlier iteration left in a predecessor's slot was never bound to a name
    // and every read of it is the argument of a call whose result is kept in an owned slot (a step
    // of a pipeline): no successor can hold a part of it but through such a result, which holds
    // references of its own. Reads by the slot's own release and by the save into its predecessor
    // are no uses.
    private bool OnlyHandedToOwnedResults(GeneralRcOwnedSlot predecessor, List<GeneralRcOwnedSlot> loopSlots)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_HANDEDONPREDECESSOR") is not null
            || predecessor.Origin < 0
            || predecessor.Binders is not { Count: 0 })
        {
            return false;
        }

        return HandedOnCallTargets(predecessor.Origin, SavedInto(predecessor, loopSlots)) is { Count: > 0 } callTargets
            && AllStoredIntoOwnedResults(callTargets, loopSlots);
    }

    private static HashSet<int> SavedInto(GeneralRcOwnedSlot predecessor, List<GeneralRcOwnedSlot> loopSlots)
        => loopSlots.Where(owned => owned.Predecessor && owned.Origin == predecessor.Origin).Select(owned => owned.Slot).ToHashSet();

    private bool AllStoredIntoOwnedResults(HashSet<int> callTargets, List<GeneralRcOwnedSlot> loopSlots)
    {
        HashSet<int> ownedResultSlots = loopSlots.Where(owned => !owned.Predecessor && !HoldsClosureOnlyWhenHandedOver(owned)).Select(owned => owned.Slot).ToHashSet();
        HashSet<int> pending = CurriedChainEnabled ? [.. callTargets.Select(CurriedChainResult)] : [.. callTargets];
        foreach (IrInst inst in _inst)
        {
            if (inst is IrInst.StoreLocal store && pending.Contains(store.Source) && ownedResultSlots.Contains(store.Slot))
            {
                pending.Remove(store.Source);
            }
        }

        return pending.Count == 0;
    }

    // A closure result asked for whole goes to its slot only when the callee's mask says it was handed
    // over. Otherwise it stays an arena closure that borrows its captures, so the slot does not prove
    // that the result holds references of its own: what the closure was built from must outlive
    // every successor holding it (GRC_NO_CONDITIONALLYOWNEDCLOSURERESULT).
    private bool HoldsClosureOnlyWhenHandedOver(GeneralRcOwnedSlot owned)
        => Prune(owned.Type) is TypeRef.TFun
            && Environment.GetEnvironmentVariable("GRC_NO_CONDITIONALLYOWNEDCLOSURERESULT") is null;

    private static bool CurriedChainEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CURRIEDCHAINRESULT") is null;

    // The result a curried call ends in: a call's result that is only ever the closure of the next
    // call of the chain (or has its header read for that call's flags) is a partial application,
    // which holds the argument only until the chain's last call returns.
    private int CurriedChainResult(int callTarget)
    {
        int current = callTarget;
        for (int hop = 0; hop < 64; hop++)
        {
            int next = -1;
            foreach (IrInst inst in _inst)
            {
                switch (inst)
                {
                    case IrInst.CallClosure call when call.ClosureTemp == current && call.ArgTemp != current && call.RuntimeManagedArgumentFlagTemp != current:
                        if (next >= 0)
                        {
                            return current;
                        }

                        next = call.Target;
                        break;
                    case IrInst.LoadMemOffset read when read.BasePtr == current:
                        break;
                    default:
                        if (StateMachineTransform.GetUsedTemps(inst).Contains(current))
                        {
                            return current;
                        }

                        break;
                }
            }

            if (next < 0)
            {
                return current;
            }

            current = next;
        }

        return current;
    }

    // The loop parameter positions an earlier iteration's value no name was bound to was handed to
    // as a successor, when every other read of it is the argument of a call whose result is kept in
    // an owned slot; null when it is read any other way. Those parameters are the only names that
    // can hold it, or a part of it, without a reference of their own.
    private HashSet<int>? UnnamedPredecessorParameterPositions(PendingTcoReset info, GeneralRcOwnedSlot predecessor, bool successorsNormalized)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_UNNAMEDPREDECESSORFLOW") is not null
            || predecessor.Origin < 0
            || predecessor.Binders is not { Count: 0 }
            || !_generalRcBackEdgeSlots.TryGetValue(_generalRcBackEdgeId, out List<GeneralRcOwnedSlot>? loopSlots))
        {
            return null;
        }

        HashSet<int> positions = [];
        if (HandedOnCallTargets(predecessor.Origin, SavedInto(predecessor, loopSlots), info.ParamSlots, positions) is not { } callTargets
            || !AllStoredIntoOwnedResults(callTargets, loopSlots))
        {
            return null;
        }

        AddCallResultSuccessorPositions(predecessor.Origin, callTargets, info.ParamSlots, positions);
        AddKeptResultSuccessorPositions(predecessor, predecessor.Origin, info, positions);
        AddPositionsMadeFromSlot(info, predecessor.Origin, successorsNormalized, positions);
        return positions;
    }

    // The loop parameters a call's result is handed to as a successor: the result may keep the
    // argument it was given (a key stored into an association list), so those parameters can hold
    // the earlier iteration's value as much as a parameter it was handed to directly. The calls are
    // the ones reading the owned slot and the ones given the value the slot was stored from.
    private void AddCallResultSuccessorPositions(int ownedSlot, HashSet<int> callTargets, int[] parameterSlots, HashSet<int> positions)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CHAINRESULTSUCCESSOR") is not null)
        {
            return;
        }

        HashSet<int> storedValues = _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == ownedSlot).Select(store => store.Source).ToHashSet();
        HashSet<int> targets = [.. callTargets];
        foreach (IrInst inst in _inst)
        {
            if (inst is IrInst.CallClosure call && storedValues.Contains(call.ArgTemp) && !storedValues.Contains(call.ClosureTemp))
            {
                targets.Add(call.Target);
            }
            else if (inst is IrInst.CallKnown known && storedValues.Contains(known.ArgTemp) && !storedValues.Contains(known.EnvTemp))
            {
                targets.Add(known.Target);
            }
        }

        HashSet<int> results = CurriedChainEnabled ? [.. targets.Select(CurriedChainResult)] : targets;
        results.UnionWith(ResultsOfStagesKeptInSlots(results));
        foreach (IrInst inst in _inst)
        {
            if (inst is IrInst.StoreLocal store
                && results.Contains(store.Source)
                && Array.IndexOf(parameterSlots, store.Slot) is >= 0 and var position)
            {
                positions.Add(position);
            }
        }
    }

    // The results of the calls an owned slot's value is the argument of, or null when it is read
    // any other way. With parameter slots, a read stored into one of them as a successor is allowed
    // too, and its position added to the positions.
    private HashSet<int>? HandedOnCallTargets(int slot, HashSet<int> savedInto, int[]? parameterSlots = null, HashSet<int>? positions = null)
    {
        HashSet<int> reads = _inst.OfType<IrInst.LoadLocal>().Where(load => load.Slot == slot).Select(load => load.Target).ToHashSet();
        HashSet<int> callTargets = [];
        foreach (IrInst inst in _inst)
        {
            foreach (int used in StateMachineTransform.GetUsedTemps(inst).Where(reads.Contains))
            {
                switch (inst)
                {
                    case IrInst.StoreLocal store when savedInto.Contains(store.Slot):
                    case IrInst.CmpIntNe:
                    case IrInst.IsReferenceCounted:
                    case IrInst.CallKnown dropCall when dropCall.FuncLabel.StartsWith("__rcdrop", StringComparison.Ordinal):
                        break;
                    case IrInst.StoreLocal successor when parameterSlots is not null && Array.IndexOf(parameterSlots, successor.Slot) is >= 0 and var position:
                        positions?.Add(position);
                        break;
                    case IrInst.CallClosure call when call.ArgTemp == used && call.ClosureTemp != used && call.RuntimeManagedArgumentFlagTemp != used:
                        callTargets.Add(call.Target);
                        break;
                    case IrInst.CallKnown call when call.ArgTemp == used && call.EnvTemp != used && call.RuntimeManagedArgumentFlagTemp != used:
                        callTargets.Add(call.Target);
                        break;
                    default:
                        return null;
                }
            }
        }

        return callTargets;
    }

    // Per back edge, the owned slot each successor argument is a plain read of, or -1; and the owned
    // slot each is a plain read of or a part of.
    private readonly Dictionary<int, int[]> _generalRcBackEdgeArgumentSlots = [];
    private readonly Dictionary<int, int[]> _generalRcBackEdgeArgumentPartSlots = [];

    private int OwnedSlotReadInto(int temp, List<GeneralRcOwnedSlot> ownedSlots, bool parts)
    {
        for (int i = _inst.Count - 1; i >= 0; i--)
        {
            if (_inst[i] is IrInst.LoadLocal load && load.Target == temp)
            {
                return ownedSlots.Any(owned => owned.Slot == load.Slot) ? load.Slot
                    : parts ? OwnedSlotPartBoundInto(load.Slot, ownedSlots)
                    : -1;
            }

            if (parts && _inst[i] is IrInst.Borrow borrow && borrow.Target == temp)
            {
                temp = borrow.SourceTemp;
            }
        }

        return -1;
    }

    // A binding stored once with a field read out of an owned slot's value (a pattern binding of a
    // call's owned result): a part of a value holding its own references, which stays alive with it.
    // A binding stored once with the owned slot's value itself (`let next = f(x)`) is that value.
    private static bool OwnedSlotAliasesEnabled => Environment.GetEnvironmentVariable("GRC_NO_OWNEDSLOTALIAS") is null;

    private int OwnedSlotPartBoundInto(int slot, List<GeneralRcOwnedSlot> ownedSlots)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_OWNEDSLOTPART") is not null)
        {
            return -1;
        }

        int storeIndex = -1;
        for (int i = 0; i < _inst.Count; i++)
        {
            if (_inst[i] is IrInst.StoreLocal store && store.Slot == slot)
            {
                if (storeIndex >= 0)
                {
                    return -1;
                }

                storeIndex = i;
            }
        }

        if (storeIndex < 0 || _inst[storeIndex] is not IrInst.StoreLocal { Source: int partTemp })
        {
            return -1;
        }

        int baseTemp = -1;
        for (int i = storeIndex - 1; i >= 0; i--)
        {
            if (StateMachineTransform.GetDefinedTemps(_inst[i]).Contains(partTemp))
            {
                if (_inst[i] is IrInst.LoadLocal alias && OwnedSlotAliasesEnabled)
                {
                    return ownedSlots.Any(owned => owned.Slot == alias.Slot) ? alias.Slot : -1;
                }

                baseTemp = _inst[i] switch
                {
                    IrInst.LoadMemOffset read => read.BasePtr,
                    IrInst.GetAdtField field => field.Ptr,
                    _ => -1,
                };
                break;
            }
        }

        for (int i = storeIndex - 1; i >= 0 && baseTemp >= 0; i--)
        {
            if (_inst[i] is IrInst.LoadLocal load && load.Target == baseTemp)
            {
                return ownedSlots.Any(owned => owned.Slot == load.Slot) ? load.Slot : -1;
            }
        }

        return -1;
    }

    // Per back edge, which successor arguments are a loop parameter or a part of one (a pattern
    // binding destructured out of it): values the iteration received, not ones it owns.
    private readonly Dictionary<int, bool[]> _generalRcBackEdgeParameterParts = [];

    // Per back edge, the successor arguments that are a loop parameter or a pattern binding read out
    // of one, read straight from their slots: never a value a call produced.
    private readonly Dictionary<int, bool[]> _generalRcBackEdgeStrictParameterParts = [];

    private bool IsStrictLoopParameterPart(Expr argument, TcoContext tco)
        => (argument is Expr.Var variable
                && Lookup(variable.Name) is Binding.Local local
                && (tco.ParamSlots.Contains(local.Slot) || IsLoopParameterPartSlot(local.Slot)))
            || IsInlineConsOverLoopParameterPart(argument, tco);

    // Inline heads consed onto a loop parameter (`loadPosition :: removed` over a `List(Int)`): the
    // new cells hold only scalars and the tail is the parameter's value from before this iteration,
    // so the successor holds no part of a value this iteration produced, whatever its type allows.
    private bool IsInlineConsOverLoopParameterPart(Expr argument, TcoContext tco)
        => Environment.GetEnvironmentVariable("GRC_NO_INLINECONSPARAMETERPART") is null
            && argument is Expr.Cons cons
            && InnermostConsTail(cons) is Expr.Var tail
            && Lookup(tail.Name) is Binding.Local local
            && Prune(local.T) is TypeRef.TList list
            && CanArenaReset(Prune(list.Element))
            && IsStrictLoopParameterPart(tail, tco);

    private static Expr InnermostConsTail(Expr.Cons cons)
    {
        Expr tail = cons.Tail;
        while (tail is Expr.Cons inner)
        {
            tail = inner.Tail;
        }

        return tail;
    }

    private bool IsLoopParameterPart(Expr argument, TcoContext tco)
        => argument is Expr.Var variable
            && ((Lookup(variable.Name) is Binding.Local local
                    && (tco.ParamSlots.Contains(local.Slot) || IsLoopParameterPartSlot(local.Slot)))
                || LookupOwnedValue(variable.Name) is { PerceusRootParameterSlot: >= 0 });

    // The pattern-binding slots, per function body, whose value was read out of a loop parameter
    // (directly, through field reads, or out of another such binding).
    private readonly Dictionary<List<IrInst>, HashSet<int>> _loopParameterPartSlotsByBody =
        new(ReferenceEqualityComparer.Instance);

    private bool IsLoopParameterPartSlot(int slot)
        => _loopParameterPartSlotsByBody.TryGetValue(_inst, out HashSet<int>? slots) && slots.Contains(slot);

    private void RecordLoopParameterPartSlot(int slot, int valueTemp)
    {
        if (_tcoCtx is not { } tco || !IsLoopParameterDerivedTemp(tco, valueTemp, 0))
        {
            return;
        }

        if (!_loopParameterPartSlotsByBody.TryGetValue(_inst, out HashSet<int>? slots))
        {
            slots = [];
            _loopParameterPartSlotsByBody[_inst] = slots;
        }

        slots.Add(slot);
    }

    private bool IsLoopParameterDerivedTemp(TcoContext tco, int temp, int depth)
    {
        if (depth > 8)
        {
            return false;
        }

        int index = DefinitionIndexOf(temp);
        return index >= 0 && _inst[index] switch
        {
            IrInst.LoadLocal load => tco.ParamSlots.Contains(load.Slot) || IsLoopParameterPartSlot(load.Slot),
            IrInst.LoadMemOffset field => IsLoopParameterDerivedTemp(
                tco,
                TryGetLocalAggregateFieldSource(field.BasePtr, field.OffsetBytes, index, out int storedTemp) ? storedTemp : field.BasePtr,
                depth + 1),
            IrInst.GetAdtField field => IsLoopParameterDerivedTemp(tco, field.Ptr, depth + 1),
            IrInst.Borrow borrow => IsLoopParameterDerivedTemp(tco, borrow.SourceTemp, depth + 1),
            _ => false,
        };
    }

    // The instruction defining each temp of a function body that a derivation follows (a local
    // load, a field read, a borrow, an allocation), recorded as the body grows, so a binding is
    // traced to its parameter however far back the read lies: a window of recent instructions lost
    // it behind a long earlier match arm, and the back edge then kept an iteration's owned value
    // that it could release.
    private sealed class TempDefinitions
    {
        public Dictionary<int, IrInst> Definitions { get; } = [];
        public Dictionary<int, int> Positions { get; } = [];
        public int Scanned { get; set; }
    }

    private readonly Dictionary<List<IrInst>, TempDefinitions> _tempDefinitionsByBody =
        new(ReferenceEqualityComparer.Instance);

    private static bool TempDefinitionsAreTracked
        => Environment.GetEnvironmentVariable("GRC_NO_FULLDERIVATION") is null;

    // The current position of the instruction defining `temp`, or -1. An instruction spliced in
    // earlier only moves a definition later, so a recorded position is where the search starts.
    private int DefinitionIndexOf(int temp)
    {
        if (!TempDefinitionsAreTracked)
        {
            return DefinitionIndexInWindow(temp);
        }

        if (!_tempDefinitionsByBody.TryGetValue(_inst, out TempDefinitions? definitions))
        {
            definitions = new TempDefinitions();
            _tempDefinitionsByBody[_inst] = definitions;
        }

        for (int i = Math.Min(definitions.Scanned, _inst.Count); i < _inst.Count; i++)
        {
            if (DerivationTarget(_inst[i]) is int target)
            {
                definitions.Definitions[target] = _inst[i];
                definitions.Positions[target] = i;
            }
        }

        definitions.Scanned = _inst.Count;
        if (!definitions.Definitions.TryGetValue(temp, out IrInst? definition))
        {
            return -1;
        }

        for (int i = definitions.Positions[temp]; i < _inst.Count; i++)
        {
            if (ReferenceEquals(_inst[i], definition))
            {
                definitions.Positions[temp] = i;
                return i;
            }
        }

        return -1;
    }

    private int DefinitionIndexInWindow(int temp)
    {
        for (int i = _inst.Count - 1; i >= 0 && i >= _inst.Count - 256; i--)
        {
            if (DerivationTarget(_inst[i]) == temp)
            {
                return i;
            }
        }

        return -1;
    }

    private static int? DerivationTarget(IrInst instruction)
        => instruction switch
        {
            IrInst.LoadLocal load => load.Target,
            IrInst.LoadMemOffset field => field.Target,
            IrInst.GetAdtField field => field.Target,
            IrInst.Borrow borrow => borrow.Target,
            IrInst.Alloc alloc => alloc.Target,
            _ => null,
        };

    // A read of a field of an aggregate this function built itself (the tuple a `match (a, b) with`
    // scrutinizes) is the value stored into that field: the read stands for the stored temp, so a
    // binding matched out of such a tuple is traced to the parameter the tuple was built from.
    private bool TryGetLocalAggregateFieldSource(int aggregateTemp, int offsetBytes, int beforeIndex, out int storedTemp)
    {
        storedTemp = -1;
        if (Environment.GetEnvironmentVariable("GRC_NO_TUPLEPARTS") is not null)
        {
            return false;
        }

        // The aggregate's stores follow its allocation, which may lie far behind the read.
        if (TempDefinitionsAreTracked
            && DefinitionIndexOf(aggregateTemp) is var allocation and >= 0
            && allocation < beforeIndex
            && _inst[allocation] is IrInst.Alloc)
        {
            for (int i = allocation + 1; i < beforeIndex && i <= allocation + 256; i++)
            {
                if (_inst[i] is IrInst.StoreMemOffset store && store.BasePtr == aggregateTemp && store.OffsetBytes == offsetBytes)
                {
                    storedTemp = store.Source;
                }
            }

            return storedTemp >= 0;
        }

        for (int i = beforeIndex - 1; i >= 0 && i >= beforeIndex - 256; i--)
        {
            switch (_inst[i])
            {
                case IrInst.StoreMemOffset store when store.BasePtr == aggregateTemp && store.OffsetBytes == offsetBytes && storedTemp < 0:
                    storedTemp = store.Source;
                    break;
                case IrInst.Alloc alloc when alloc.Target == aggregateTemp:
                    return storedTemp >= 0;
            }
        }

        return false;
    }

    // The owned slots of the function being lowered; saved and restored around a nested one.
    private List<GeneralRcOwnedSlot> _generalRcOwnedSlots
    {
        get
        {
            // Keyed by the instruction list of the function the slots are emitted into, which is
            // where their release belongs, whatever lowering frame is current.
            if (!_generalRcSlotsByBody.TryGetValue(_inst, out List<GeneralRcOwnedSlot>? slots))
            {
                slots = [];
                _generalRcSlotsByBody[_inst] = slots;
            }

            return slots;
        }
    }

    private readonly Dictionary<List<IrInst>, List<GeneralRcOwnedSlot>> _generalRcSlotsByBody =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// True when a resolved type reaches a named type only the normalization helper expresses and
    /// has no fixed copy-out, so a value of it follows the contract above.
    /// </summary>
    private bool IsGeneralRcValueType(TypeRef type)
    {
        TypeRef pruned = Prune(type);
        return GeneralRcEnabled
            && !CanArenaReset(pruned)
            && GetCallCopyOutKind(pruned, out _, out _) == CopyOutKind.None
            && !ContainsUnresolvedLayoutType(pruned, [])
            && IsGeneralRcAdmissible(pruned)
            && ReachesGeneralRcNamedType(pruned, new HashSet<string>(StringComparer.Ordinal));
    }

    // A record the contract admits although its copy could be written inline: it is copied by the
    // synthesized normalizer all the same, one call per site instead of its whole graph.
    private bool IsInlineCopiedContractRecord(TypeRef.TNamedType named)
        => GeneralRcEnabled
            && !NeedsRuntimeManagedAdtNormalizer(named)
            && IsNormalizableUncoveredRecord(named)
            && IsGeneralRcNamedType(named);

    private readonly Dictionary<string, string> _contractRecordDropperLabels = new(StringComparer.Ordinal);
    private readonly HashSet<string> _contractRecordDroppersInProgress = new(StringComparer.Ordinal);

    // A loop threading such a record releases it at every back edge and exit, so its release is
    // one call to a dropper synthesized once per type, whose body is the release written inline.
    private bool TryEmitContractRecordDropCall(int valueTemp, TypeRef.TNamedType named)
    {
        string key = Pretty(named);
        if (!IsInlineCopiedContractRecord(named) || _contractRecordDroppersInProgress.Contains(key))
        {
            return false;
        }

        if (!_contractRecordDropperLabels.TryGetValue(key, out string? label))
        {
            label = $"__rcdrop_record_{_nextLambdaId++}";
            _contractRecordDropperLabels[key] = label;
            _contractRecordDroppersInProgress.Add(key);
            SynthesizedBodyState saved = BeginSynthesizedBody();
            NewLocal(); // slot 0: env (implicit)
            int argSlot = NewLocal(); // slot 1: value (implicit)
            int argTemp = NewTemp();
            Emit(new IrInst.LoadLocal(argTemp, argSlot));
            EmitRuntimeManagedAdtDrop(argTemp, named);
            int returnTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(returnTemp, 0));
            Emit(new IrInst.Return(returnTemp));
            AddFunction(
                new IrFunction(
                    Label: label,
                    Instructions: new List<IrInst>(_inst),
                    LocalCount: _nextLocalSlot,
                    TempCount: _nextTempSlot,
                    HasEnvAndArgParams: true),
                new IrFunctionOrigin(
                    label,
                    IrFunctionOriginKind.RuntimeManagedAdtDropper,
                    CompilerOwner: new CompilerFunctionOwner(CompilerFunctionOwnerKind.Type, key),
                    StableDiscriminator: key));
            RestoreEnclosingBodyState(saved);
            _contractRecordDroppersInProgress.Remove(key);
        }

        int envTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(envTemp, 0));
        Emit(new IrInst.CallKnown(NewTemp(), label, envTemp, valueTemp));
        return true;
    }

    /// <summary>
    /// A named type the contract governs: one only the normalization helper expresses, or a record
    /// the entry normalization re-establishes, that owns a heap child, and that the recursive and
    /// owned-child reference-counted paths do not already manage on their own terms.
    /// </summary>
    private bool IsGeneralRcNamedType(TypeRef.TNamedType named) =>
        (NeedsRuntimeManagedAdtNormalizer(named) || IsNormalizableUncoveredRecord(named))
        && !CanRuntimeManageRecursiveCopyAdt(named)
        && !CanRuntimeManageOwnedChildAdt(named)
        && named.Symbol.Constructors.Any(constructor =>
            Enumerable.Range(0, constructor.Arity).Any(index =>
                !CanArenaReset(Prune(InstantiateConstructorParameterType(constructor, index, named)))));

    private bool ReachesGeneralRcNamedType(TypeRef type, HashSet<string> path) => Prune(type) switch
    {
        TypeRef.TList list => ReachesGeneralRcNamedType(list.Element, path),
        TypeRef.TTuple tuple => tuple.Elements.Any(element => ReachesGeneralRcNamedType(element, path)),
        TypeRef.TNamedType named => !IsNonRegularRecursiveType(named) && (IsGeneralRcNamedType(named)
            || (path.Add(Pretty(named))
                && named.Symbol.Constructors.Any(constructor =>
                    Enumerable.Range(0, constructor.Arity).Any(index =>
                        ReachesGeneralRcNamedType(InstantiateConstructorParameterType(constructor, index, named), path))))),
        _ => false,
    };

    // A call whose result type was unresolved when it was emitted requests an arena result, for a
    // caller that cannot own it. A result of the contract's types is owned by the caller once the
    // call is lowered, so the request word is rewritten to ask for nothing: the callee then hands
    // over its reference-counted result instead of deep-copying it into the arena.
    private void CancelArenaResultRequest(int resultTemp)
    {
        int callIndex = _inst.Count - 1;
        while (callIndex >= 0 && callIndex >= _inst.Count - 64 && !(_inst[callIndex] is IrInst.CallClosure { } candidate && candidate.Target == resultTemp))
        {
            callIndex--;
        }

        if (callIndex >= 0)
        {
            _ = CancelArenaResultRequestOfCall(callIndex, resultTemp);
        }
    }

    // The request of the call at this index, cleared; false where that call is not known to make one.
    private bool CancelArenaResultRequestOfCall(int callIndex, int resultTemp)
    {
        if (_inst[callIndex] is not IrInst.CallClosure call || call.Target != resultTemp || !_arenaResultRequestingCalls.Contains(call))
        {
            return false;
        }

        int requestTemp = call.RuntimeManagedArgumentFlagTemp;
        for (int i = callIndex - 1; i >= 0 && i >= callIndex - 64; i--)
        {
            switch (_inst[i])
            {
                case IrInst.OrInt word when word.Target == requestTemp:
                    requestTemp = word.Right;
                    break;
                case IrInst.AndInt gated when gated.Target == requestTemp:
                    requestTemp = gated.Left;
                    break;
                case IrInst.LoadConstInt request when request.Target == requestTemp:
                    _inst[i] = request with { Value = 0 };
                    _arenaResultRequestingCalls.Remove(call);
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A call result of such a type, owned by the caller once the call's window is reset: taken
    /// over as it is from a callee known to return it owned (<paramref name="calleeReturnsOwned"/>),
    /// normalized otherwise: another callee's claim of a reference-counted result is not taken as
    /// the contract's, since a generic callee's result may borrow its arguments' parts. The value
    /// is kept in an owned slot and handed on without a runtime-managed fact.
    /// </summary>
    private int LowerGeneralRcCallResult(
        int callWmCursorSlot,
        int callWmEndSlot,
        int currentTemp,
        TypeRef callResultType,
        bool calleeReturnsOwned,
        bool keptUntilExit = false)
    {
        CancelArenaResultRequest(currentTemp);
        TupleResultPartsRequest? handedParts = TakeTupleResultPartsRequest(currentTemp, withdraw: calleeReturnsOwned);
        int ownedFlagTemp = calleeReturnsOwned ? -1 : TryEmitClosureReturnsGeneralRcOwnedFlag(currentTemp);
        int callPreRestoreEndSlot = NewLocal();
        int ownedSlot = NewLocal();
        int predecessorSlot = keptUntilExit ? -1 : SaveGeneralRcOwnedPredecessor(ownedSlot, callResultType);
        Emit(new IrInst.StoreLocal(ownedSlot, currentTemp));
        EmitPostGuardedArenaRestore(callWmCursorSlot, callWmEndSlot, callPreRestoreEndSlot);
        if (!calleeReturnsOwned)
        {
            // A closure whose header says its function returns the result owned hands it over.
            string ownedLabel = NewLabel("general_rc_result_owned");
            if (ownedFlagTemp >= 0)
            {
                string normalizeLabel = NewLabel("general_rc_result_normalize");
                Emit(new IrInst.JumpIfFalse(ownedFlagTemp, normalizeLabel));
                Emit(new IrInst.Jump(ownedLabel));
                Emit(new IrInst.Label(normalizeLabel));
            }

            (int MaskTemp, int[] PartTemps) partTemps = LoadHandedOverTupleParts(currentTemp, handedParts);
            EmitJumpIfWholeResultHandedOver(partTemps.MaskTemp, ownedLabel);
            EmitJumpIfIndependentCountedResult(partTemps.MaskTemp, currentTemp, callResultType, handedParts, ownedLabel);
            Emit(new IrInst.StoreLocal(ownedSlot, EmitRuntimeManagedTcoDeepCopy(currentTemp, callResultType)));
            ReleaseHandedOverTupleParts(callResultType, handedParts, partTemps);
            ReleaseHandedOverListHeads(callResultType, partTemps.MaskTemp, currentTemp);
            TrySettleTakenOverBehindCopy(callResultType, currentTemp);

            Emit(new IrInst.Label(ownedLabel));
        }

        EmitPostGuardedArenaReclaim(callWmEndSlot, callPreRestoreEndSlot);
        return keptUntilExit
            ? KeepGeneralRcCallResultUntilExit(ownedSlot, callResultType)
            : TakeGeneralRcCallResultSlot(ownedSlot, predecessorSlot, callResultType);
    }

    // The owned call result kept in its slot, released at the back edge or the function's exit.
    private int TakeGeneralRcCallResultSlot(int ownedSlot, int predecessorSlot, TypeRef callResultType)
    {
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(callResultType));
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, Prune(callResultType), owned.Binders, ownedSlot);
        NoteLoopOwnedSlotCall();
        if (predecessorSlot >= 0)
        {
            TakeRefreshLet(ownedSlot);
        }

        NoteTakenOverOwnedSlotSource(owned);
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, ownedSlot));
        return resultTemp;
    }

    // The owned call result kept until the function returns: a successor the loop keeps in the
    // arena can borrow a part of it, so no back edge may release it. Each iteration's value is
    // pushed onto a list of its own, an owned slot of the function released at its exit behind the
    // result, which holds its own references by then.
    private int KeepGeneralRcCallResultUntilExit(int ownedSlot, TypeRef callResultType)
    {
        int keptSlot = NewLocal();
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, ownedSlot));
        string skipLabel = NewLabel("general_rc_kept_done");
        EmitKeepLatestNullaryScrutinee(valueTemp, Prune(callResultType), skipLabel);
        if (Environment.GetEnvironmentVariable("GRC_NO_KEPTCOUNTEDONLY") is null)
        {
            // A value with no counted cell (an empty list, a constant) holds nothing a successor
            // could borrow, and the list keeping it would only grow with the loop.
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int presentTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, valueTemp));
            Emit(new IrInst.JumpIfFalse(countedTemp, skipLabel));
        }

        int previousTemp = NewTemp();
        Emit(new IrInst.LoadLocal(previousTemp, keptSlot));
        int cellTemp = NewTemp();
        Emit(new IrInst.Alloc(cellTemp, 16, RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(cellTemp, 0, valueTemp));
        Emit(new IrInst.StoreMemOffset(cellTemp, 8, previousTemp));
        Emit(new IrInst.StoreLocal(keptSlot, cellTemp));
        Emit(new IrInst.Label(skipLabel));
        _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(keptSlot, new TypeRef.TList(Prune(callResultType)), Loop: null, Branches: [], KeptOf: ownedSlot));
        NoteKeptResultList(_generalRcOwnedSlots[^1]);
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, ownedSlot));
        return resultTemp;
    }

    // Whether the match on the call result being kept binds no arm's whole scrutinee (no variable
    // or `as` pattern): a successor then reaches the result only through constructor fields.
    private bool _keptScrutineeUnbound;

    private static bool KeptNullaryRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_KEPTNULLARY") is null;

    // A nullary constructor's cell holds no field a successor could borrow, and with no arm binding
    // the scrutinee whole no successor holds the cell itself: only the latest such value is kept,
    // in a slot of its own released at the function's exit, which releases the one it replaces.
    // A loop meeting the constructor at every iteration then keeps one cell, not one per iteration.
    private void EmitKeepLatestNullaryScrutinee(int valueTemp, TypeRef type, string doneLabel)
    {
        bool unbound = _keptScrutineeUnbound;
        _keptScrutineeUnbound = false;
        if (!KeptNullaryRuleEnabled
            || !unbound
            || type is not TypeRef.TNamedType named
            || !named.Symbol.Constructors.Any(constructor => constructor.Arity == 0)
            || !named.Symbol.Constructors.Any(constructor => constructor.Arity > 0))
        {
            return;
        }

        string fieldedLabel = NewLabel("general_rc_kept_fielded");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, fieldedLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, fieldedLabel));
        int tagTemp = EmitAdtTag(valueTemp, named.Symbol);
        string nullaryLabel = NewLabel("general_rc_kept_nullary");
        List<(long Tag, string Label)> cases = named.Symbol.Constructors
            .Where(constructor => constructor.Arity == 0)
            .Select(constructor => ((long)GetConstructorTag(constructor), nullaryLabel))
            .ToList();
        Emit(new IrInst.SwitchTag(tagTemp, cases, fieldedLabel));
        Emit(new IrInst.Label(nullaryLabel));
        GeneralRcOwnedSlot latest = new(NewLocal(), type, Loop: null, Branches: []);
        EmitGeneralRcOwnedSlotDrops([latest]);
        Emit(new IrInst.StoreLocal(latest.Slot, valueTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(fieldedLabel));
        _generalRcOwnedSlots.Add(latest);
    }

    /// <summary>
    /// The result a function returns, made to hold its own references so the function's owned
    /// slots can be released after it: a result of the contract's types is retained or normalized
    /// here, and so is any other result the reference-counted heap can own outright (a string, a
    /// list of scalars or strings) when the function holds owned values it might point into.
    /// Returns the temp to return.
    /// </summary>
    private int FinishGeneralRcFunctionResult(string label, int bodyTemp, TypeRef bodyType, bool closesProducerChain = false, TcoContext? loopTco = null)
    {
        LeaveGeneralRcFunction(label);
        _generalRcIndependentResultTemp = -1;
        _resultCopyOwnsClosureCaptures = false;
        int ownedParameterTemp = TakeOwnedParameterResultTemp();
        if (_generalRcCommittedResultTypes.Remove(label, out TypeRef? committed))
        {
            Unify(bodyType, committed);
        }

        TypeRef pruned = KeepOwnedCallArmsBesideKeptResults(bodyTemp, SettleFunctionKeptTupleParts(ResolvePhantomNormalizedResultLayout(label, ResolvePhantomResultLayout(label, bodyType))), loopTco is not null);
        _enclosingScopesByLabel.Remove(label);
        if (!GeneralRcEnabled)
        {
            return bodyTemp;
        }

        bool contractResult = DropPartDuplicateSlotsWhenTheResultCopiesAnyway(bodyTemp, ActivateProvisionalWrappedRequests(pruned), IsGeneralRcValueType(pruned));
        bool handsStringTuple = LeavesStringTupleToItsReturn(pruned);
        bool normalizesOwnedResult = !contractResult && !handsStringTuple && NormalizesResultBesideOwnedSlots(bodyTemp, pruned, loopTco);
        int resultTemp = bodyTemp;
        // Any other result is copied into the arena, where the caller takes it like any fresh
        // result: a copy on the reference-counted heap would be owned by a caller that does not
        // know it (a join with an arm's static value hides it), and leak there.
        int arenaCopyTemp = contractResult || !normalizesOwnedResult || IsRuntimeManagedResultTemp(bodyTemp)
            ? -1
            : EmitGeneralRcArenaResultCopy(bodyTemp, pruned);
        if (arenaCopyTemp >= 0)
        {
            SettleReferencesOfCopiedExitCells(bodyTemp, loopTco);
            resultTemp = arenaCopyTemp;
            _generalRcIndependentResultTemp = resultTemp;
        }
        // The other placement's runtime-managed fact is not trusted for the contract's own types: a
        // join of a recursive producer's arms carries it while an arm's cells stay in the arena.
        else if (contractResult || (normalizesOwnedResult && !IsRuntimeManagedResultTemp(bodyTemp)))
        {
            resultTemp = EmitGeneralRcOwnedFunctionResult(bodyTemp, pruned, contractResult, closesProducerChain || bodyTemp == ownedParameterTemp, loopTco);
            NoteRetainedResultTemp(resultTemp);
            _generalRcIndependentResultTemp = resultTemp;
        }
        else if (!handsStringTuple && OwnedCopyOfReachingResult(bodyTemp, pruned, loopTco) is int ownedCopyTemp and >= 0)
        {
            resultTemp = ownedCopyTemp;
            _generalRcIndependentResultTemp = resultTemp;
        }
        if (_generalRcIndependentResultTemp < 0)
        {
            DemoteOwnedValuesOfReturnedResult(bodyTemp, pruned, loopTco is not null);
        }

        KeepCapturedCellRetainsBehindIndependentResult(loopTco, resultTemp, pruned);
        AnchorLetSettlesBehindResultCopy(label, (bodyTemp, _generalRcIndependentResultTemp), pruned, loopTco is not null);
        if (contractResult)
        {
            NoteOwnedContractResult(label, pruned);
        }

        bool resultIndependent = ReleaseKeptNamedSuccessors(loopTco, contractResult || normalizesOwnedResult || CanArenaReset(pruned) || IsRuntimeManagedResultTemp(resultTemp));
        return HandOverReturnedResult(label, bodyTemp, resultTemp, pruned, resultIndependent, loopTco is not null);
    }

    // Whether a result outside the contract's own types is copied free of the owned slots it may
    // have been read from.
    private bool NormalizesResultBesideOwnedSlots(int bodyTemp, TypeRef resultType, TcoContext? loopTco)
        => !CanArenaReset(resultType)
            && !ContainsUnresolvedLayoutType(resultType, [])
            && (CanNormalizeIntoOwnedRuntimeValue(resultType) || HasFixedArenaCopyOut(resultType))
            && ((_generalRcOwnedSlots.Count > 0 && !KeepsUnreachedResultInPlace(bodyTemp, resultType))
                || (CanNormalizeIntoOwnedRuntimeValue(resultType)
                    && (!HasFixedArenaCopyOut(resultType) || CopiesFixedResultOverLoopParameters(resultType))
                    && CopiesExitCellsOverLoopParameters(bodyTemp, loopTco))
                || (CanNormalizeIntoOwnedRuntimeValue(resultType)
                    && CallResultBorrowsCountedLoopParameter(bodyTemp, resultType, loopTco)));

    // The functions returning a scalar, for lifetime placement (IrFunction.ReturnsScalar).
    private readonly HashSet<string> _scalarResultLabels = new(StringComparer.Ordinal);

    private int HandOverReturnedResult(string label, int bodyTemp, int resultTemp, TypeRef resultType, bool resultIndependent, bool inLoop)
    {
        if (CanArenaReset(resultType))
        {
            _scalarResultLabels.Add(label);
        }

        int returnedTemp = HandOverListBuilderHeads(label, ReleaseOwnedSlotsHandingOverResult(label, resultTemp, resultType, resultIndependent, inLoop), resultType);
        NoteStageOwnedLiteralCopy(label, bodyTemp, resultTemp, returnedTemp, inLoop);
        AnswerCallerWithLetStageCopy(returnedTemp, resultType, inLoop);
        int answeredTemp = ReturnStageToUnknownCaller(returnedTemp, resultType, inLoop);
        PushOwnedCopyToUnknownCaller(returnedTemp, answeredTemp, resultType);
        ReleaseStagesOwnedHere(answeredTemp, resultType, resultIndependent, inLoop);
        return answeredTemp;
    }

    private int ReleaseOwnedSlotsHandingOverResult(string label, int resultTemp, TypeRef resultType, bool resultIndependent, bool inLoop)
    {
        int unreleasedResultTemp = resultTemp;
        SettleParkedClosurePredecessorsAtReturn(resultTemp, resultType);
        if (resultIndependent && ForwardsClosureHolderRequest(resultType))
        {
            ForwardTupleResultPartsRequestThroughGenericResult(label, resultTemp, resultType, inLoop);
        }

        GiveMixedJoinSlotsUpToLoopResult(label, resultTemp, resultType, inLoop);
        HandLoopExitRetainsToOwnedSlots(resultTemp, resultType, inLoop && !resultIndependent);
        if (resultIndependent || !TryReleaseOwnedSlotsHandingOverTupleParts(label, resultTemp, resultType, inLoop))
        {
            resultTemp = ReleaseOwnedSlotsBehindResult(label, resultTemp, resultType, resultIndependent, inLoop);
        }

        if (resultTemp != unreleasedResultTemp || inLoop)
        {
            HandOverOwnedClosureListResultCopy(label, resultTemp, resultType);
            HandOverLoopHolderResult(label, resultTemp, resultType, inLoop);
            HandOverLoopExitCallClosure(label, resultTemp, resultType, inLoop);
            AnswerForClosureRetainedAtLoopExit(label, resultTemp, resultType, inLoop && resultTemp == unreleasedResultTemp);
            return resultTemp;
        }

        int handedTemp = HandOverClosureListCell(label, HandOverFreshClosureResult(resultTemp, resultType), resultType);
        NoteMadeArmAnswerLabel(label);
        HandOverFreshClosureHolderResult(label, handedTemp, resultType);
        NoteFreshClosureHandOverLabel(label, handedTemp, resultTemp);
        return handedTemp;
    }

    // A result the arena has no copy for, that no owned value reaches, stays where it is: normalized
    // onto the reference-counted heap it would be owned by callers that cannot know it, a self-call
    // lowered before this return among them, and leak there. The owned slots are released behind it
    // all the same, since none of them is in its reach.
    private bool KeepsUnreachedResultInPlace(int bodyTemp, TypeRef resultType)
        => UnreachedResultInPlaceRuleEnabled
            && !IsRuntimeManagedResultTemp(bodyTemp)
            && GetCallCopyOutKind(resultType, out _, out _) is not (CopyOutKind.Shallow or CopyOutKind.List or CopyOutKind.DeepAdt)
            && OwnedSlotsOutOfResultReach(bodyTemp, resultType, _generalRcOwnedSlots).Count == _generalRcOwnedSlots.Count;

    private static bool UnreachedResultInPlaceRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_UNREACHEDRESULTINPLACE") is null;

    // A result that holds its own references releases every owned slot behind it. Any other result
    // (a closure, a tuple) may still point into the owned values: only the ones no value flowing
    // into the result is read from, or whose type the result's cannot hold, are released, the rest
    // are left to leak, unless the result is one of them, or a cell wrapping one, and the caller asks
    // for it. The slots stay registered: loop back edges are emitted later. Returns the temp to
    // return.
    private int ReleaseOwnedSlotsBehindResult(string label, int resultTemp, TypeRef resultType, bool resultIndependent, bool inLoop)
    {
        if (resultIndependent)
        {
            EmitGeneralRcOwnedSlotDrops(_generalRcOwnedSlots);
            return resultTemp;
        }

        List<GeneralRcOwnedSlot> releasable = OwnedSlotsOutOfResultReach(resultTemp, resultType, _generalRcOwnedSlots);
        WithdrawKeptWrappedOwnFieldRequests(releasable, resultType);
        SwitchOffKeptTaskLoopFieldLists(releasable);
        if (_forwardedResultCallTemp < 0 || inLoop)
        {
            NoteKeptFreshFieldSlots(label, releasable);
        }

        _forwardedKeptOwnerCallTemp = _forwardedResultCallTemp;
        ReleaseOwnedSlotsBehindIndependentForwardedResult(resultTemp, resultType, releasable, inLoop);
        NoteOwnedSlotsKeptBehindAbstractResult(resultType, _generalRcOwnedSlots.Count - releasable.Count);
        resultTemp = CopyResultAheadOfItsOwners(resultTemp, resultType, [.. _generalRcOwnedSlots.Except(releasable)], inLoop);
        CopyOwnedFieldsOfReturnedConstructor(resultTemp, resultType, [.. _generalRcOwnedSlots.Except(releasable)], inLoop);
        resultTemp = HandOverStringTuple(label, resultTemp, resultType, [.. _generalRcOwnedSlots.Except(releasable)], inLoop);
        TryTakeOverAtReturn(label, resultType, [.. _generalRcOwnedSlots.Except(releasable)]);
        EmitKeptOwnedSlotChildPreservingDrops(resultType, [.. _generalRcOwnedSlots.Except(releasable)]);
        OfferLoopParametersBehindClosure(resultTemp, resultType);
        resultTemp = CopyPartResultAheadOfReceivedBags(resultTemp, resultType, [.. _generalRcOwnedSlots.Except(releasable)]);
        _keptOwnerHandOverResultTemp = resultTemp;
        HandOverKeptOwners(label, resultType, [.. _generalRcOwnedSlots.Except(releasable)], inLoop);
        _keptOwnerHandOverResultTemp = -1;
        HandOverLoopsCountedMixedResult(label, resultTemp, resultType, [.. _generalRcOwnedSlots.Except(releasable)], inLoop);
        PushKeptOwnersBesideUnknownStages(resultTemp, resultType, [.. _generalRcOwnedSlots.Except(releasable)], inLoop);
        int handedTemp = TryHandOverOwnedResultWhole(label, resultTemp, resultType, releasable, inLoop);
        if (handedTemp >= 0)
        {
            return handedTemp;
        }

        EmitGeneralRcOwnedSlotDrops(releasable);
        return resultTemp;
    }

    // A handed-over argument kept in an owned slot for its parts (KeepHandedOverArgumentInOwnedSlot
    // with handedOverParts), that the result reaches but whose type the result's has no place for:
    // the value's own cells are released here, child-preserving, as the call would have released
    // them had it not kept the value for the result. The parts keep the one reference the result
    // relies on. Any other owned slot is left as it is: its value may be a cell a reuse token already
    // took for the result.
    private void EmitKeptOwnedSlotChildPreservingDrops(TypeRef resultType, List<GeneralRcOwnedSlot> kept)
    {
        if (!HandedOverPartsSlotRuleEnabled)
        {
            return;
        }

        foreach (GeneralRcOwnedSlot owned in kept)
        {
            if (!owned.HandedOverParts
                || owned.Type is TypeRef.TFun
                || ContainsUnresolvedLayoutType(owned.Type, [])
                || CallResultMayContainArgumentType(resultType, owned.Type, new HashSet<string>(StringComparer.Ordinal)))
            {
                continue;
            }

            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int presentTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, zeroTemp));
            string skipLabel = NewLabel("general_rc_kept_absent");
            Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
            int referenceCountedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, valueTemp));
            Emit(new IrInst.JumpIfFalse(referenceCountedTemp, skipLabel));
            EmitRuntimeManagedChildPreservingDrop(valueTemp, owned.Type, resultType);
            Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
            Emit(new IrInst.Label(skipLabel));
        }
    }

    // A type variable of a function's result that is quantified by the function's scheme and occurs
    // in none of its parameter types is a phantom: no value of its type can reach the function, so
    // the `a` of a result's `Maybe(a)` only ever reads `None`. The result's layout is decided with
    // the variable read as `Never`, at the function's return and at every call of it alike, so a
    // result of the contract's types but for the phantom is owned like any other instead of staying
    // in the arena beside the owned values it holds. A variable under a trait constraint is not a
    // phantom: a method of the trait may produce a value of its type. An external function's types
    // are the foreign interface's, which have no variables, so no external produces one either.
    // The reading is taken only where it makes the result one of the contract's types; any other
    // result keeps its variables, and the copy-out they choose.
    private static bool PhantomResultRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_PHANTOM") is null;

    // The scopes each function being lowered was created in, by label: the environment its scheme
    // is generalized against, which its own scope no longer holds.
    private readonly Dictionary<string, ImmutableSortedDictionary<string, Binding>[]> _enclosingScopesByLabel =
        new(StringComparer.Ordinal);

    // The functions a `let` binds, with the curry stages each one returns: their types are
    // generalized once the binding is lowered, so a result variable no parameter and no binding in
    // scope names is quantified there. Any other function (a lambda handed to a call, a constructor
    // taken as a function) is typed by the context it meets afterwards, where such a variable may
    // still be unified with a value's type.
    private readonly HashSet<string> _letBoundFunctionLabels = new(StringComparer.Ordinal);

    private void NoteLetBoundFunction(string label)
    {
        if (_activeFunctionOrigin is { Kind: IrFunctionOriginKind.SourceFunction })
        {
            _letBoundFunctionLabels.Add(label);
        }
    }

    private void NoteLetBoundCurryStage(string stageLabel, string label)
    {
        if (_letBoundFunctionLabels.Contains(stageLabel))
        {
            _letBoundFunctionLabels.Add(label);
        }
    }

    // Whether the function `label` is `selfLabel` or one of the curry stages it returns.
    private bool CurryChainReaches(string selfLabel, string label)
    {
        string current = selfLabel;
        for (int depth = 0; depth < 64; depth++)
        {
            if (string.Equals(current, label, StringComparison.Ordinal))
            {
                return true;
            }

            if (!_functionReturnedClosureLabels.TryGetValue(current, out string? next))
            {
                return false;
            }

            current = next;
        }

        return false;
    }

    // The layout of a function's own result at its return: the body's type with the phantoms read
    // as `Never`, for a function a `let` binds. The function's scope and the scopes it was created
    // in hold every variable that is not a phantom, but for the function's own binding (its self
    // reference), which names the result's variables and is skipped.
    private TypeRef ResolvePhantomResultLayout(string label, TypeRef resultType)
    {
        TypeRef pruned = Prune(resultType);
        if (!PhantomResultRuleEnabled
            || pruned is TypeRef.TFun
            || !ResultPhantomsAreUnreachable(label)
            || !ContainsUnresolvedLayoutType(pruned, []))
        {
            return pruned;
        }

        TypeRef? substituted = SubstitutePhantomResultVariables(label, pruned);
        return substituted is null ? pruned : ContractLayoutOrSelf(substituted, pruned);
    }

    private static bool PhantomNormalizedResultRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_PHANTOMNORMALIZED") is null;

    // A result outside the contract's types whose phantoms, read as `Never`, leave a type the
    // reference-counted heap can own outright or the arena can copy out (a `Result(e, List(Int))`
    // only `Ok` builds) is normalized as that type, so the owned values its cells were read out of
    // are released behind it. The reading is taken at the return, where it also decides whether the
    // function returns a reference-counted result, which its callers take as such.
    private TypeRef ResolvePhantomNormalizedResultLayout(string label, TypeRef layout)
    {
        if (!PhantomNormalizedResultRuleEnabled
            || layout is TypeRef.TFun
            || !ResultPhantomsAreUnreachable(label)
            || !ContainsUnresolvedLayoutType(layout, [])
            || SubstitutePhantomResultVariables(label, layout) is not TypeRef substituted
            || ContainsUnresolvedLayoutType(substituted, []))
        {
            return layout;
        }

        return !CanArenaReset(substituted) && (CanNormalizeIntoOwnedRuntimeValue(substituted) || HasFixedArenaCopyOut(substituted))
            ? substituted
            : layout;
    }

    // The result type with its phantoms read as `Never`; null when it has none.
    private TypeRef? SubstitutePhantomResultVariables(string label, TypeRef pruned)
    {
        HashSet<int> phantoms = [];
        FtvType(pruned, phantoms);
        if (phantoms.Count == 0)
        {
            return null;
        }

        RemoveVariablesHeldBesideFunction(label, phantoms);
        return phantoms.Count == 0 ? null : SubstitutePhantomVariables(pruned, phantoms);
    }

    // Remove only variables that occur in this result. Bindings can carry many
    // unrelated variables, and once the last candidate is held no scope can change the answer.
    private void RemoveVariablesHeldBesideFunction(string label, HashSet<int> remaining)
    {
        if (_ambientRow is not null)
        {
            RemoveVariablesHeldByType(_ambientRow, remaining);
        }
        foreach (TraitConstraintScope scope in _traitConstraintScopes)
        {
            foreach (TraitConstraint constraint in scope.Constraints)
            {
                foreach (TypeRef argument in constraint.TypeArgs)
                {
                    if (remaining.Count == 0)
                    {
                        return;
                    }
                    RemoveVariablesHeldByType(argument, remaining);
                }
            }
        }

        HashSet<string>? selfNames = null;
        if (_scopes.Count > 0)
        {
            RemoveScopeVariablesBesideSelf(_scopes.Peek(), label, remaining, ref selfNames);
        }
        if (_enclosingScopesByLabel.TryGetValue(label, out ImmutableSortedDictionary<string, Binding>[]? enclosing))
        {
            foreach (ImmutableSortedDictionary<string, Binding> scope in enclosing)
            {
                if (remaining.Count == 0)
                {
                    return;
                }
                RemoveScopeVariablesBesideSelf(scope, label, remaining, ref selfNames);
            }
        }
    }

    private void RemoveVariablesHeldByType(TypeRef type, HashSet<int> remaining)
    {
        TypeRef resolved = Prune(type);
        if (resolved is TypeRef.TVar variable)
        {
            remaining.Remove(variable.Id);
        }
        else
        {
            remaining.RemoveWhere(id => Occurs(id, resolved));
        }
    }

    private static bool RecursivePhantomRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_RECURSIVEPHANTOM") is null;

    // The names the function `label` (or a curry stage returning it) is bound to as itself.
    private HashSet<string> SelfNamesReaching(string label)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        if (!RecursivePhantomRuleEnabled)
        {
            return names;
        }

        IEnumerable<ImmutableSortedDictionary<string, Binding>> scopes = _scopes.Count > 0 ? [_scopes.Peek()] : [];
        if (_enclosingScopesByLabel.TryGetValue(label, out ImmutableSortedDictionary<string, Binding>[]? enclosing))
        {
            scopes = scopes.Concat(enclosing);
        }

        foreach (ImmutableSortedDictionary<string, Binding> scope in scopes)
        {
            foreach ((string name, Binding binding) in OpenScopeBindings(scope))
            {
                if ((binding is Binding.Self self && CurryChainReaches(self.FuncLabel, label))
                    || (_selfCaptureLabels.TryGetValue(binding, out string? capturedLabel) && CurryChainReaches(capturedLabel, label)))
                {
                    names.Add(name);
                }
            }
        }

        return names;
    }

    // The locals `let recursive` binds its function's own name to while the function is lowered.
    private readonly HashSet<object> _letRecursiveSelfLocals = new(ReferenceEqualityComparer.Instance);

    // The captures of a function's self binding, with the function they capture.
    private readonly Dictionary<object, string> _selfCaptureLabels = new(ReferenceEqualityComparer.Instance);

    private TypeRef ContractLayoutOrSelf(TypeRef substituted, TypeRef original)
        => IsGeneralRcValueType(substituted) ? substituted : original;

    // The `let recursive` binding of one of `selfNames` (a name the function calls itself by, in
    // the scope the function was created in), or a closure's capture of it, holds the function itself, so its type names the
    // result's variables without holding a value of them, and is skipped like the function's own
    // self binding.
    private void RemoveScopeVariablesBesideSelf(
        ImmutableSortedDictionary<string, Binding> scope,
        string label,
        HashSet<int> remaining,
        ref HashSet<string>? selfNames)
    {
        foreach ((string name, Binding binding) in OpenScopeBindings(scope))
        {
            if (remaining.Count == 0)
            {
                return;
            }
            if ((binding is Binding.Self self && CurryChainReaches(self.FuncLabel, label))
                || (_letRecursiveSelfLocals.Contains(binding) && (selfNames ??= SelfNamesReaching(label)).Contains(name)))
            {
                continue;
            }

            TypeScheme? scheme = binding switch
            {
                Binding.Scheme local => local.S,
                Binding.EnvScheme environment => environment.S,
                Binding.Intrinsic intrinsic => intrinsic.S,
                Binding.PreludeValue prelude => prelude.S,
                _ => null,
            };
            if (scheme is not null)
            {
                IReadOnlySet<int> held = SchemeFreeVariables(scheme);
                if (held.Count > 0)
                {
                    remaining.RemoveWhere(held.Contains);
                }
                continue;
            }
            foreach (TypeRef.TVar variable in BindingTypeVariables(binding))
            {
                RemoveVariablesHeldByType(variable, remaining);
                if (remaining.Count == 0)
                {
                    return;
                }
            }
        }
    }

    private TypeRef SubstitutePhantomVariables(TypeRef type, HashSet<int> phantoms)
    {
        TypeRef pruned = Prune(type);
        return pruned switch
        {
            TypeRef.TVar variable when phantoms.Contains(variable.Id) => new TypeRef.TNever(),
            TypeRef.TList list => new TypeRef.TList(SubstitutePhantomVariables(list.Element, phantoms)),
            TypeRef.TTuple tuple => new TypeRef.TTuple(
                tuple.Elements.Select(element => SubstitutePhantomVariables(element, phantoms)).ToList()),
            TypeRef.TNamedType { TypeArgs.Count: > 0 } named => named with
            {
                TypeArgs = named.TypeArgs.Select(argument => SubstitutePhantomVariables(argument, phantoms)).ToList(),
            },
            _ => pruned,
        };
    }

    // The layout of a call's result: the callee's scheme names the phantoms, and each one still
    // unresolved at this call reads as `Never`. A call of a function being lowered (a self call)
    // reads them the way the function's return will.
    private TypeRef ResolveCallPhantomResultLayout(Expr rootExpr, int argumentCount, TypeRef callResultType)
    {
        if (!PhantomResultRuleEnabled || callResultType is TypeRef.TFun || !ContainsUnresolvedLayoutType(callResultType, []))
        {
            return callResultType;
        }

        Binding? binding = rootExpr switch
        {
            Expr.Var variable => Lookup(variable.Name),
            Expr.QualifiedVar qualified => LookupQualifiedValue(qualified),
            _ => null,
        };
        return binding switch
        {
            Binding.Scheme scheme => SubstituteSchemePhantoms(scheme.S, argumentCount, callResultType),
            Binding.EnvScheme environmentScheme => SubstituteSchemePhantoms(environmentScheme.S, argumentCount, callResultType),
            Binding.Self self => ResolvePhantomResultLayout(self.FuncLabel, callResultType),
            null when AppliedInPlaceLambdaLabel(rootExpr) is string appliedLabel
                => ResolvePhantomNormalizedResultLayout(appliedLabel, ResolvePhantomResultLayout(appliedLabel, callResultType)),
            Binding.Env captured when RecursivePhantomRuleEnabled && _selfCaptureLabels.TryGetValue(captured, out string? capturedLabel)
                => ResolvePhantomResultLayout(capturedLabel, callResultType),
            _ => callResultType,
        };
    }

    private TypeRef SubstituteSchemePhantoms(TypeScheme scheme, int argumentCount, TypeRef callResultType)
    {
        HashSet<int> held = [];
        TypeRef cursor = Prune(scheme.Body);
        for (int index = 0; index < argumentCount; index++)
        {
            if (cursor is not TypeRef.TFun function)
            {
                return callResultType;
            }

            FtvType(function.Arg, held);
            cursor = Prune(function.Ret);
        }

        foreach (TraitConstraint constraint in scheme.Constraints)
        {
            foreach (TypeRef argument in constraint.TypeArgs)
            {
                FtvType(argument, held);
            }
        }

        HashSet<int> phantoms = [];
        FtvType(cursor, phantoms);
        phantoms.IntersectWith(scheme.Quantified.Select(variable => variable.Id));
        phantoms.ExceptWith(held);
        return phantoms.Count == 0
            ? callResultType
            : ContractOrCopiedTupleLayout(SubstituteInstantiatedPhantoms(cursor, callResultType, phantoms), callResultType);
    }

    // A tuple outside the contract's types (`part x = match x with (k, s, _) -> (k, s, [])`, an
    // `(Int, Str, List(a))`) is taken as a call resolving the variable takes it. With the variable
    // open the caller had no copy of the result, so it gave up the outer cell of a consumed argument
    // alone and left the argument's other parts behind (GRC_NO_PHANTOMTUPLECALL).
    private TypeRef ContractOrCopiedTupleLayout(TypeRef substituted, TypeRef callResultType)
    {
        TypeRef layout = ContractLayoutOrSelf(substituted, callResultType);
        if (!ReferenceEquals(layout, callResultType)
            || Environment.GetEnvironmentVariable("GRC_NO_PHANTOMTUPLECALL") is not null
            || Prune(substituted) is not TypeRef.TTuple tuple
            || ContainsUnresolvedLayoutType(tuple, []))
        {
            return layout;
        }

        TypeRef copied = new TypeRef.TTuple([.. tuple.Elements.Select(EmptyListOfNoValueLayout)]);
        return CanNormalizeRuntimeManagedResultIntoArena(copied) ? copied : layout;
    }

    // A list of a type no value has is empty: any element layout describes it, and a list of
    // integers has every copy.
    private TypeRef EmptyListOfNoValueLayout(TypeRef type)
        => Prune(type) is TypeRef.TList list && Prune(list.Element) is TypeRef.TNever
            ? new TypeRef.TList(new TypeRef.TInt())
            : type;

    // The instantiated type is walked beside the scheme's: where the scheme has a phantom and the
    // instantiation still a variable, the variable reads as `Never`; a variable the call resolved
    // keeps its resolution, which is a layout of its own.
    private TypeRef SubstituteInstantiatedPhantoms(TypeRef schemeType, TypeRef instantiated, HashSet<int> phantoms)
    {
        TypeRef scheme = Prune(schemeType);
        TypeRef pruned = Prune(instantiated);
        return (scheme, pruned) switch
        {
            (TypeRef.TVar variable, TypeRef.TVar) when phantoms.Contains(variable.Id) => new TypeRef.TNever(),
            (TypeRef.TList schemeList, TypeRef.TList list) =>
                new TypeRef.TList(SubstituteInstantiatedPhantoms(schemeList.Element, list.Element, phantoms)),
            (TypeRef.TTuple schemeTuple, TypeRef.TTuple tuple) when schemeTuple.Elements.Count == tuple.Elements.Count =>
                new TypeRef.TTuple(tuple.Elements
                    .Select((element, index) => SubstituteInstantiatedPhantoms(schemeTuple.Elements[index], element, phantoms))
                    .ToList()),
            (TypeRef.TNamedType schemeNamed, TypeRef.TNamedType named)
                when ReferenceEquals(schemeNamed.Symbol, named.Symbol) && schemeNamed.TypeArgs.Count == named.TypeArgs.Count =>
                named with
                {
                    TypeArgs = named.TypeArgs
                        .Select((argument, index) => SubstituteInstantiatedPhantoms(schemeNamed.TypeArgs[index], argument, phantoms))
                        .ToList(),
                },
            _ => pruned,
        };
    }

    // A result the body produced owned (a fresh reference-counted value) is taken as it is when its
    // cells turn out reference-counted, and copied when they are still in the arena. The copy of an
    // arena result borrows its children ahead of the loop's exit releases.
    private int EmitGeneralRcOwnedFunctionResult(int bodyTemp, TypeRef pruned, bool contractResult, bool closesProducerChain, TcoContext? loopTco)
    {
        // A result copied only because the function owns values beside it is copied the same way: the
        // copy takes a reference to every counted part, and the exit's list or constructor over the
        // loop's parameters (`then [older, last]`) held one of its own to each
        // (GRC_NO_OWNEDSLOTCOPYRETAINS).
        if (loopTco is not null && (contractResult || Environment.GetEnvironmentVariable("GRC_NO_OWNEDSLOTCOPYRETAINS") is null))
        {
            WithdrawLoopParameterRetainsOfCopiedCells(bodyTemp, LoopParametersOf(loopTco), resultCopy: true);
            SettleReferencesOfCopiedExitCells(bodyTemp, loopTco);
        }

        NoteCopiedClosureEnvironments(bodyTemp, pruned, loopTco);
        bool keeps = contractResult && Environment.GetEnvironmentVariable("GRC_NO_KEEP") is null && (closesProducerChain || IsNewlyProducedRcTemp(bodyTemp) || IsNormalizedJoinTemp(bodyTemp) || KeepsRetainedArmJoinResult(bodyTemp) || OwnsRetainMovedThroughJoins(bodyTemp));
        int resultTemp = keeps
            ? EmitOwnedResultOrCopy(bodyTemp, pruned)
            : contractResult
                ? EmitContractResultMovedFromOwnedSlot(bodyTemp, pruned, loopTco)
                : EmitRuntimeManagedTcoDeepCopy(bodyTemp, pruned);
        if (!keeps)
        {
            ReleaseFreshChildrenOfCopiedArenaTuple(bodyTemp, pruned);
            ReleaseOwnedFieldsOfCopiedArenaRecord(bodyTemp, pruned);
        }

        MarkRuntimeManagedTemp(resultTemp);
        return resultTemp;
    }

    // A fresh arm value that is a constructor cell this function allocated in the arena is never
    // reference-counted, so it is copied outright: storing the cell itself into the result slot
    // for the dead already-owned path would carry the cell past the arm for lifetime placement,
    // which then makes the cell retain the owner it holds, a retain no copy releases
    // (`GRC_NO_ARENACELLARMCOPY`).
    private int EmitFreshArmResultCopy(List<IrInst> body, int sourceTemp, TypeRef type)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENACELLARMCOPY") is not null
            || !(body.Exists(instruction => instruction is IrInst.AllocAdt { RuntimeManaged: false } cell && cell.Target == sourceTemp)
                || IsLetBoundFreshArenaCell(body, sourceTemp)))
        {
            return EmitOwnedResultOrCopy(sourceTemp, type);
        }

        int copyStart = _inst.Count;
        int copiedTemp = EmitRuntimeManagedTcoDeepCopy(sourceTemp, type);
        NoteChildRetainingCopies(copyStart);
        return copiedTemp;
    }

    private int EmitOwnedResultOrCopy(int sourceTemp, TypeRef type)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, sourceTemp));
        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, sourceTemp));
        string copyLabel = NewLabel("general_rc_result_arena_copy");
        string ownedLabel = NewLabel("general_rc_result_already_owned");
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, copyLabel));
        Emit(new IrInst.Jump(ownedLabel));
        Emit(new IrInst.Label(copyLabel));
        int copyStart = _inst.Count;
        Emit(new IrInst.StoreLocal(resultSlot, EmitRuntimeManagedTcoDeepCopy(sourceTemp, type)));
        NoteChildRetainingCopies(copyStart);
        Emit(new IrInst.Label(ownedLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    // The copies of an arena value this normalization made retain every reference-counted child
    // and release none of the arena cell's: lifetime placement lets an arena cell such a copy
    // reads borrow an owner stored into it (`Some(label) -> Known(label)` built in the arena and
    // copied out), rather than retaining one the arena cell never releases
    // (GRC_NO_CHILDRETAININGCOPY).
    private void NoteChildRetainingCopies(int start)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CHILDRETAININGCOPY") is not null)
        {
            return;
        }

        for (int index = start; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.CopyOutArena { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization } copy)
            {
                _borrowedArgumentCalls.Add(copy);
            }
        }
    }

    // `let r = Hold(t)(..) in let pick = (given (j) -> if j > 2 then r else st) in pick(i)`: a closure
    // answers the arena cell it captured, and the caller copies it with references of its own. The
    // copy releases nothing of `r`, but placement took it for the back edge's releasing copy and made
    // the store of `t` into `r` retain. A cell only closures hold is not in the way of such a copy
    // (GRC_NO_CALLRESULTCOPYRETAINS).
    private void NoteCallResultCopies(int start)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CALLRESULTCOPYRETAINS") is not null)
        {
            return;
        }

        for (int index = start; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.CopyOutArena { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization } copy)
            {
                _resultIndependentArgumentCalls.CallResultCopies.Add(copy);
            }
        }
    }

    // The read just emitted gives a call's result behind that copy: owned on every path.
    private void NoteOwnedCallResultRead()
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CALLRESULTCOPYRETAINS") is null)
        {
            _resultIndependentArgumentCalls.CallResultCopies.Add(_inst[^1]);
        }
    }

    /// <summary>
    /// A copy of a result in the arena by its fixed copy-out, detached from the owned values the
    /// function releases after it; -1 when the type has none.
    /// </summary>
    // A result with a fixed copy-out (an optional integer, a list of scalars) is detached from the
    // function's owned values by that copy, whatever it was read out of.
    private bool HasFixedArenaCopyOut(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_FIXEDCOPYRESULT") is null
            && (GetCallCopyOutKind(type, out _, out _) is CopyOutKind.DeepAdt or CopyOutKind.Shallow or CopyOutKind.List
                || IsScalarFieldVariant(type)
                || IsScalarFieldVariantList(type));

    private static bool ScalarFieldVariantListResultEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_SCALARVARIANTLISTRESULT") is null;

    // A list of such variants (optional integers): copied cell by cell with each element, it holds
    // nothing of a value it may have been read out of.
    private bool IsScalarFieldVariantList(TypeRef type)
        => ScalarFieldVariantListResultEnabled
            && Prune(type) is TypeRef.TList list
            && IsScalarFieldVariant(list.Element);

    // A variant every field of which is inline (an optional integer): the contract does not govern
    // it, since it owns no heap child, and a generic one has no fixed copy-out either, so the
    // normalization helper is what detaches it from a value it may have been read out of.
    private bool IsScalarFieldVariant(TypeRef type)
        => Prune(type) is TypeRef.TNamedType named
            && IsGeneralRcAdmissible(named)
            && named.Symbol.Constructors.All(constructor =>
                Enumerable.Range(0, constructor.Arity).All(index =>
                    CanArenaReset(Prune(InstantiateConstructorParameterType(constructor, index, named)))));

    private int EmitGeneralRcArenaResultCopy(int sourceTemp, TypeRef type)
    {
        CopyOutKind kind = GetCallCopyOutKind(type, out int sizeBytes, out IrInst.ListHeadCopyKind headCopy);
        if (kind == CopyOutKind.DeepAdt || (kind is not (CopyOutKind.Shallow or CopyOutKind.List) && IsScalarFieldVariantList(type)))
        {
            return EmitDeepCopy(sourceTemp, type);
        }

        if (kind is not (CopyOutKind.Shallow or CopyOutKind.List))
        {
            return -1;
        }

        int copyTemp = NewTemp();
        Emit(kind == CopyOutKind.Shallow
            ? new IrInst.CopyOutArena(copyTemp, sourceTemp, sizeBytes, RuntimeManaged: false, IrInst.CopyOutPurpose.IndependentClone)
            : new IrInst.CopyOutList(copyTemp, sourceTemp, headCopy, RuntimeManaged: false, IrInst.CopyOutPurpose.IndependentClone));
        return copyTemp;
    }

    /// <summary>
    /// Releases the owned values the loop iteration being closed holds, once every successor
    /// argument holds its own references: each is an inline value or a parameter placed on the
    /// reference-counted heap, or a parameter handed on unchanged. Otherwise they are left to leak,
    /// since an arena successor may name them without a reference.
    /// </summary>
    // A successor that holds no part of the iteration's owned values without a reference of its
    // own: of a type an arena reset may run over, the parameter handed on as it is, a part of a
    // parameter of a loop with a constructor accumulator, or normalized onto the counted heap.
    private bool SuccessorOwnsItsParts(PendingTcoReset info, int index, bool[] parameterParts, bool successorsNormalized)
        => CanArenaReset(Prune(info.ArgTypes[index]))
            || info.PassThrough[index]
            || (info.Tco.TmcShapePresent && index < parameterParts.Length && parameterParts[index])
            || (index < info.OwnedCopyOfCallResultArgs.Length && info.OwnedCopyOfCallResultArgs[index])
            || (successorsNormalized && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc);

    private void EmitGeneralRcBackEdgeDrops(PendingTcoReset info, bool successorsNormalized)
    {
        List<GeneralRcOwnedSlot> capturedSlots = ReleaseUnstartedTasksOfBackEdge();
        if (capturedSlots.Count == 0)
        {
            return;
        }

        EmitGeneralRcPredecessorDrops(info, capturedSlots.Where(owned => owned.Predecessor).ToList(), successorsNormalized);
        EmitAppliedClosureBackEdgeDrops(info, capturedSlots.Where(IsAppliedClosureIterationSlot).ToList(), successorsNormalized);
        List<GeneralRcOwnedSlot> iterationSlots = capturedSlots.Where(owned => !owned.Predecessor && !IsAppliedClosureIterationSlot(owned) && !KeptForHandedOnArenaClosure(info, owned.Slot)).ToList();

        // A parameter placed on the reference-counted heap owns its successor only on the path that
        // normalized it; any other path may store an arena successor that borrows the owned values.
        // A loop-invariant parameter handed on as it is predates the iteration's owned values.
        bool[] parameterParts = _generalRcBackEdgeParameterParts.GetValueOrDefault(_generalRcBackEdgeId, []);

        bool successorsOwnTheirParts = Enumerable.Range(0, info.ArgTypes.Length).All(index =>
            SuccessorOwnsItsParts(info, index, parameterParts, successorsNormalized));
        if (successorsOwnTheirParts)
        {
            EmitGeneralRcOwnedSlotDrops(iterationSlots);
            return;
        }

        List<GeneralRcOwnedSlot> taken = successorsNormalized ? OwnedSlotsTakenBySuccessors(info, iterationSlots) : [];
        List<GeneralRcOwnedSlot> released = iterationSlots
            .Where(owned => taken.Contains(owned) || NoSuccessorCanHoldPartOf(info, owned.Type, parameterParts, successorsNormalized, useParameterParts: false))
            .ToList();
        EmitGeneralRcOwnedSlotDrops(released);

        // A value this iteration produced is out of reach of the successors that are the loop's own
        // parameters (or parts of them): they predate it. A value an earlier iteration left in its
        // slot may have become one of them, so that release is taken only when the slot is fresh.
        foreach (GeneralRcOwnedSlot owned in KeptPastTakenOverRecord(info, iterationSlots.Where(owned => !released.Contains(owned))))
        {
            if (owned.FreshSlot < 0)
            {
                continue;
            }

            if (NoSuccessorCanHoldPartOf(info, owned.Type, parameterParts, successorsNormalized, useParameterParts: true)
                || NoSuccessorNamesPartOf(info, owned, successorsNormalized)
                || UnnamedValueReachesNoSuccessor(info, owned, successorsNormalized)
                || UnnamedValueReachesNoArenaSuccessor(info, owned, successorsNormalized)
                || SuccessorsHoldOnlyKeptParts(info, parameterParts, successorsNormalized))
            {
                int freshTemp = NewTemp();
                Emit(new IrInst.LoadLocal(freshTemp, owned.FreshSlot));
                string staleLabel = NewLabel("general_rc_owned_stale");
                Emit(new IrInst.JumpIfFalse(freshTemp, staleLabel));
                EmitGeneralRcOwnedSlotDrops([owned]);
                Emit(new IrInst.Label(staleLabel));
            }
            else
            {
                EmitOwnedSlotDropBehindSuccessorClosures(info, owned, parameterParts, successorsNormalized);
            }

            EmitStoreZero(owned.FreshSlot);
        }
    }

    // An earlier iteration's value is released once no successor can still name it: each successor
    // is inline, a plain read of an owned slot (a result holding its own references), a parameter
    // normalized onto the reference-counted heap, a parameter only ever walked or handed on by every
    // self call (it holds nothing newer than the loop's entry), an expression naming neither the
    // value's binders nor a parameter that may hold a part of it, or of a type that cannot hold its
    // parts. A parameter handed on unchanged at this edge alone may be that very value, so it counts
    // only by its type. A value no name was bound to and only ever handed to calls whose results are
    // owned is out of every successor's reach.
    private void EmitGeneralRcPredecessorDrops(PendingTcoReset info, List<GeneralRcOwnedSlot> predecessors, bool successorsNormalized)
    {
        int[] argumentSlots = _generalRcBackEdgeArgumentPartSlots.GetValueOrDefault(_generalRcBackEdgeId, []);
        foreach (GeneralRcOwnedSlot predecessor in predecessors)
        {
            if (TryEmitParkedClosurePredecessorDrop(info, predecessor, successorsNormalized)
                || KeepsParkedStageArgumentPastTheEdge(info, predecessor))
            {
                continue;
            }

            if (SettledReplacedCellPredecessor(info, predecessor)
                || UnnamedClosureReachesSuccessor(info, predecessor, successorsNormalized))
            {
                continue;
            }

            List<TypeRef>? parts = PredecessorPartTypes(predecessor.Type);
            HashSet<int> handedOn = _generalRcBackEdgeHandedOnPredecessors.GetValueOrDefault(_generalRcBackEdgeId, []);
            bool[] unnamed = SuccessorsNamingNoPartOf(info, predecessor, successorsNormalized);
            Lazy<bool[]> bare = new(() => predecessor.Origin >= 0 ? SuccessorsNamingNoOwnedResultFreeParameterPart(info, successorsNormalized) : []);
            bool unreachable = handedOn.Contains(predecessor.Slot) || Enumerable.Range(0, info.ArgTypes.Length).All(index =>
                CanArenaReset(Prune(info.ArgTypes[index]))
                || (index < argumentSlots.Length && argumentSlots[index] >= 0)
                || SuccessorPredatesTheLoop(info, index)
                || (WalkedPredecessorRuleEnabled && SuccessorWalksItsParameter(info, index))
                || (successorsNormalized && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc)
                || (index < unnamed.Length && unnamed[index])
                || (parts is not null && parts.TrueForAll(part => !CallResultMayContainArgumentType(info.ArgTypes[index], part, new HashSet<string>(StringComparer.Ordinal))))
                || (index < bare.Value.Length && bare.Value[index]))
                || (predecessor.Origin >= 0 && SuccessorsHoldNoParameterPartBare(info, successorsNormalized, predecessor))
                || (Prune(predecessor.Type) is not TypeRef.TFun && SuccessorsHoldNothingOfEarlierRounds(info));
            if (unreachable)
            {
                EmitGeneralRcOwnedSlotDrops([predecessor]);
            }
            else
            {
                TryEmitRefreshedPredecessorDrop(info, predecessor);
                KeepPredecessorLeftByBackEdge(info, predecessor);
            }
        }
    }

    private static bool OwnedResultSuccessorPartsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDRESULTSUCCESSORPARTS") is null;

    // An earlier iteration's value reaches this iteration's successors only through the loop's parameters,
    // which are what the earlier successors were, and through this iteration's owned call results, which hold
    // references of their own to everything they keep. A successor holds a parameter's part without a
    // reference of its own only by naming it bare: as itself, or inside a cons, tuple, list or constructor it
    // builds. A part handed to a call whose result is owned is kept by that result with a reference of its
    // own, and a name bound out of an owned call result is that result's part. When no successor names a
    // parameter part bare, whatever of the earlier value is still reachable is held by references of its own,
    // and the slot keeping it releases its reference.
    private bool SuccessorsHoldNoParameterPartBare(PendingTcoReset info, bool successorsNormalized, GeneralRcOwnedSlot predecessor)
    {
        if (!OwnedResultSuccessorPartsEnabled
            || info.Tco.Body is not { } body
            || !_generalRcBackEdgeSlots.TryGetValue(_generalRcBackEdgeId, out List<GeneralRcOwnedSlot>? loopSlots))
        {
            return false;
        }

        List<string> parameters = info.Tco.ParamNames;
        HashSet<string> parameterParts = CollectDerivedNames(body, parameters, parameters, info.Tco.FlowPolicy);
        HashSet<string> ownedBinders = new(StringComparer.Ordinal);
        foreach (GeneralRcOwnedSlot owned in loopSlots)
        {
            if (!owned.Predecessor && owned.Binders is { } binders)
            {
                ownedBinders.UnionWith(binders);
            }
        }

        parameterParts.ExceptWith(ownedBinders);
        parameterParts.UnionWith(OwnedBindersHoldingParameterPart(info, body, ownedBinders));
        RemovePartsOfOtherTypes(parameterParts, info, predecessor);

        for (int index = 0; index < info.ArgExpressions.Length; index++)
        {
            if (!CanArenaReset(Prune(info.ArgTypes[index]))
                && !SuccessorNormalizedOntoCountedHeap(info, index, successorsNormalized)
                && !SuccessorIsEntryValue(info, index)
                && NamesPartBare(info.ArgExpressions[index], parameterParts, 0, LoopOwnedSuccessorCalls(info.Tco)))
            {
                return false;
            }
        }

        return true;
    }

    // A successor the back edge normalized onto the reference-counted heap (its parameter is placed
    // there and this path copied or retained it) holds a reference of its own to every part it names.
    private static bool SuccessorNormalizedOntoCountedHeap(PendingTcoReset info, int index, bool successorsNormalized)
        => successorsNormalized
            && Environment.GetEnvironmentVariable("GRC_NO_NORMALIZEDSUCCESSORPARTS") is null
            && index < info.ParamPlacements.Length
            && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc;

    private bool NamesPartBare(Expr expression, HashSet<string> parts, int depth, HashSet<Expr.Call>? ownedCalls = null)
    {
        if (depth > 256)
        {
            return true;
        }

        switch (expression)
        {
            case Expr.Var variable:
                return parts.Contains(variable.Name);
            case Expr.Cons or Expr.TupleLit or Expr.ListLit:
                return EnumerateChildren(expression).Any(child => NamesPartBare(child, parts, depth + 1, ownedCalls));
            case Expr.Call call when IsOwnedResultCall(call) || ownedCalls?.Contains(call) == true:
                return false;
            case Expr.Call when TryDescribeConstructorExpression(expression, out _, out List<Expr>? arguments, out _) && arguments is not null:
                return arguments.Any(argument => NamesPartBare(argument, parts, depth + 1, ownedCalls));
            default:
                return parts.Any(part => ExprMentionsName(expression, part, depth));
        }
    }

    // A full application of a function compiled to return its result owned on the reference-counted heap.
    private bool IsOwnedResultCall(Expr.Call call)
    {
        var arguments = new List<Expr>();
        Expr root = CollectCallArgs(call, arguments);
        return TryResolveKnownFunctionLabel(root, out string label)
            && TryGetCompiledFunctionResultRuntimeManaged(label, arguments.Count, out bool runtimeManaged)
            && runtimeManaged;
    }

    // The parts of an earlier iteration's value a successor could hold without a reference of its
    // own. A string inside the value is retained wherever it is kept, so a successor holding one of
    // the value's strings keeps it alive by itself; a value that is itself a string stays a part.
    private List<TypeRef>? PredecessorPartTypes(TypeRef type)
    {
        List<TypeRef>? parts = HeapPartTypes(type);
        return Environment.GetEnvironmentVariable("GRC_NO_STRINGPARTS") is null && parts is not null && Prune(type) is not TypeRef.TStr
            ? parts.Where(part => Prune(part) is not TypeRef.TStr).ToList()
            : parts;
    }

    // The body's parameter flow with the edges out of a list of inline values kept only where they
    // run through its spine: a head matched out of such a list is a copy and carries no part of it.
    private Dictionary<int, HashSet<int>>? FlowOmittingInlineHeads(TcoContext tco)
    {
        if (tco.SelfCallParameterFlow is not { } flow
            || Environment.GetEnvironmentVariable("GRC_NO_INLINESPINEFLOW") is not null
            || tco.SelfCallSpineFlow is not { } spine)
        {
            return tco.SelfCallParameterFlow;
        }

        Dictionary<int, HashSet<int>> omitted = [];
        foreach ((int position, HashSet<int> sources) in flow)
        {
            omitted[position] = sources
                .Where(source => !IsInlineElementList(tco, source) || (spine.TryGetValue(position, out HashSet<int>? spineSources) && spineSources.Contains(source)))
                .ToHashSet();
        }

        return omitted;
    }

    private bool IsInlineElementList(TcoContext tco, int position)
        => tco.ParamTypes.TryGetValue(position, out TypeRef? type)
            && Prune(type) is TypeRef.TList { Element: var element }
            && CanArenaReset(Prune(element));

    // Per successor, whether its expression names nothing that can hold the predecessor's value or
    // a part of it: none of the names bound from the value (its binders and the names derived from
    // them), and none of the parameters a self call may hand such a name, or a part of one, whole
    // or through another parameter. A parameter normalized onto the reference-counted heap on this
    // path holds references of its own, so nothing reaches a successor through it. Claimed only
    // when the value was bound to names and the body's parameter flow was followed. A value no
    // name was bound to reaches the successors only through the parameters it was handed to as a
    // successor, which start the flow in place of the binders.
    private bool[] SuccessorsNamingNoPartOf(PendingTcoReset info, GeneralRcOwnedSlot predecessor, bool successorsNormalized)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_PREDECESSORNAMES") is not null
            || FlowOmittingInlineHeads(info.Tco) is not { } flow
            || info.Tco.Body is not { } body)
        {
            return [];
        }

        List<string> parameters = info.Tco.ParamNames;
        FlowCallPolicy policy = info.Tco.FlowPolicy;
        HashSet<int> ownReferences = PositionsHoldingOwnReferences(info.Tco, body);
        HashSet<string> named;
        HashSet<int> holders;
        if (predecessor.Binders is { Count: > 0 } binders)
        {
            named = CollectDerivedNames(body, binders, parameters, policy);
            holders = CollectSelfCallPositionsMentioning(info.Tco.SelfName, parameters, body, named, policy);
            holders.ExceptWith(ownReferences);
        }
        else if (UnnamedPredecessorParameterPositions(info, predecessor, successorsNormalized) is { } handedTo)
        {
            named = [];
            holders = handedTo;
        }
        else
        {
            return [];
        }

        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach ((int position, HashSet<int> sources) in flow)
            {
                bool normalized = successorsNormalized
                    && position < info.ParamPlacements.Length
                    && info.ParamPlacements[position]?.Representation == TcoPlacementRepresentation.RuntimeRc;
                if (!normalized && !ownReferences.Contains(position) && !holders.Contains(position) && sources.Any(holders.Contains))
                {
                    holders.Add(position);
                    changed = true;
                }
            }
        }

        foreach (int holder in holders)
        {
            if (holder < parameters.Count)
            {
                named.Add(parameters[holder]);
            }
        }

        named = WithPartsOfHoldingParameters(predecessor, named, body, parameters, policy);
        return info.ArgExpressions
            .Select(argument => !named.Any(name => FlowMentionsName(argument, name, parameters, policy, 0)))
            .ToArray();
    }

    // The parameter positions of a value of the contract's own types that every self call hands
    // either the parameter itself or a call's result. A call's result of these types is owned and
    // holds references of its own to whatever it keeps, so such a parameter holds nothing of an
    // iteration's value without a reference of its own, whatever the call was given.
    private HashSet<int> PositionsHoldingOwnReferences(TcoContext tco, Expr body)
    {
        HashSet<int> positions = [];
        if (Environment.GetEnvironmentVariable("GRC_NO_OWNEDRESULTPOSITION") is not null)
        {
            return positions;
        }

        List<string> parameters = tco.ParamNames;
        for (int position = 0; position < parameters.Count; position++)
        {
            if (tco.ParamTypes.TryGetValue(position, out TypeRef? type) && IsGeneralRcValueType(Prune(type)))
            {
                positions.Add(position);
            }
        }

        foreach (Expr? node in EnumerateFlowNodes(body))
        {
            if (node is null)
            {
                return [];
            }

            if (TryUnwindSelfCall(node, tco.SelfName, parameters.Count, out List<Expr> arguments))
            {
                positions.RemoveWhere(position => !IsOwnReferenceSuccessor(arguments[position], parameters[position]));
            }
        }

        return positions;
    }

    private bool IsOwnReferenceSuccessor(Expr argument, string parameter)
        => argument switch
        {
            Expr.Var variable => string.Equals(variable.Name, parameter, StringComparison.Ordinal),
            Expr.Call => !TryDescribeConstructorExpression(argument, out _, out _, out _),
            _ => false,
        };

    // A successor that is the parameter's own consumed tail, where every self call passes that tail,
    // or the parameter itself, where every self call hands it on unchanged: only parts of the value
    // the loop was entered with, which no iteration's owned value can be.
    private static bool SuccessorPredatesTheLoop(PendingTcoReset info, int index)
        => Environment.GetEnvironmentVariable("GRC_NO_PREDECESSORENTRYPARTS") is null
            && index < info.ParamSlots.Length
            && info.Tco.ParamFacts.TryGetValue(info.ParamSlots[index], out TcoParamStaticFacts? facts)
            && (facts.LoopInvariant || (facts.ConsumedListTail && info.ConsumedListTail[index]));

    // A value this iteration produced is out of every successor's reach when each successor that
    // could hold a part of it by its type names none of the value's binders, nor anything derived
    // from them (`closureTemp :: deadLoads` beside a successor built from the matched `definition`).
    private bool NoSuccessorNamesPartOf(PendingTcoReset info, GeneralRcOwnedSlot owned, bool successorsNormalized)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ITERATIONSLOTNAMES") is not null
            || owned.Binders is not { Count: > 0 }
            || SuccessorsNamingNoPartOf(info, owned, successorsNormalized) is not { } unnamed
            || unnamed.Length != info.ArgTypes.Length
            || SuccessorHoldsSlotValue(info, owned, successorsNormalized))
        {
            return false;
        }

        List<TypeRef>? parts = HeapPartTypes(owned.Type);
        bool[] strictParts = _generalRcBackEdgeStrictParameterParts.GetValueOrDefault(_generalRcBackEdgeId, []);
        return Enumerable.Range(0, info.ArgTypes.Length).All(index =>
            unnamed[index]
            || CanArenaReset(Prune(info.ArgTypes[index]))
            || info.PassThrough[index]
            || (index < strictParts.Length && strictParts[index])
            || (successorsNormalized && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc)
            || parts is not null && parts.TrueForAll(part => !CallResultMayContainArgumentType(info.ArgTypes[index], part, new HashSet<string>(StringComparer.Ordinal))));
    }

    // A string a successor keeps of this iteration's value holds a reference of its own, as one of an
    // earlier iteration's does, so it does not hold the value back: a set of names threaded beside a
    // list of records naming the same strings kept every record the loop produced.
    private static bool IterationStringPartsRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ITERATIONSTRINGPARTS") is null;

    // Whether every successor either owns its parts or is of a type that cannot hold any heap part
    // of an owned value of this type (a list of integer pairs never holds a record of strings): the
    // iteration's reference to such a value is released whatever the other successors borrow.
    private bool NoSuccessorCanHoldPartOf(PendingTcoReset info, TypeRef ownedType, bool[] parameterParts, bool successorsNormalized, bool useParameterParts)
    {
        List<TypeRef>? parts = useParameterParts && IterationStringPartsRuleEnabled ? PredecessorPartTypes(ownedType) : HeapPartTypes(ownedType);
        bool[] strictParts = _generalRcBackEdgeStrictParameterParts.GetValueOrDefault(_generalRcBackEdgeId, []);
        return Enumerable.Range(0, info.ArgTypes.Length).All(index =>
            CanArenaReset(Prune(info.ArgTypes[index]))
            || info.PassThrough[index]
            || (info.Tco.TmcShapePresent && index < parameterParts.Length && parameterParts[index])
            || (useParameterParts && index < strictParts.Length && strictParts[index])
            || (successorsNormalized && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc)
            || parts is not null && parts.TrueForAll(part => !CallResultMayContainArgumentType(info.ArgTypes[index], part, new HashSet<string>(StringComparer.Ordinal))));
    }

    // The heap types reachable inside a value of this type, itself included: every part a successor
    // could have been handed. Named types are expanded once each. Null when a non-regular type makes
    // the parts unbounded: any successor may then hold one.
    private List<TypeRef>? HeapPartTypes(TypeRef type)
    {
        var parts = new List<TypeRef>();
        var expanded = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<TypeRef>();
        pending.Push(type);
        while (pending.Count > 0)
        {
            TypeRef pruned = Prune(pending.Pop());
            if (CanArenaReset(pruned))
            {
                continue;
            }

            parts.Add(pruned);
            switch (pruned)
            {
                case TypeRef.TList list:
                    pending.Push(list.Element);
                    break;
                case TypeRef.TTuple tuple:
                    foreach (TypeRef element in tuple.Elements)
                    {
                        pending.Push(element);
                    }

                    break;
                case TypeRef.TNamedType named when IsNonRegularRecursiveType(named):
                    return null;
                case TypeRef.TNamedType named when expanded.Add(Pretty(named)):
                    foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
                    {
                        for (int index = 0; index < constructor.Arity; index++)
                        {
                            pending.Push(InstantiateConstructorParameterType(constructor, index, named));
                        }
                    }

                    break;
            }
        }

        return parts;
    }

    // The owned values a reference-counted parameter's successor is a plain read of: its
    // normalization took a reference of its own (the value is no fresh result it would move), so
    // the iteration's reference is released whatever the other successors borrow.
    private List<GeneralRcOwnedSlot> OwnedSlotsTakenBySuccessors(PendingTcoReset info, List<GeneralRcOwnedSlot> iterationSlots)
    {
        int[] argumentSlots = _generalRcBackEdgeArgumentSlots.GetValueOrDefault(_generalRcBackEdgeId, []);
        HashSet<int> taken = [];
        for (int index = 0; index < argumentSlots.Length && index < info.ArgTypes.Length; index++)
        {
            if (argumentSlots[index] >= 0
                && !info.PassThrough[index]
                && !info.RuntimeManagedArgResults[index]
                && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc)
            {
                taken.Add(argumentSlots[index]);
            }
        }

        return iterationSlots.Where(owned => taken.Contains(owned.Slot)).ToList();
    }

    // The program's entry holds owned call results like any function (a fresh argument of the
    // trailing pipe, say) and releases them at its end, as a function does at its return, when its
    // value cannot point into them: a scalar, or a value of a type whose constructors all carry
    // nothing.
    private void ReleaseEntryGeneralRcOwnedSlots(TypeRef resultType)
    {
        TypeRef pruned = Prune(resultType);
        if (GeneralRcEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_ENTRYRELEASE") is null
            && (CanArenaReset(pruned)
                || pruned is TypeRef.TNamedType { Symbol.Constructors: { Count: > 0 } constructors } && constructors.All(constructor => constructor.Arity == 0)))
        {
            EmitGeneralRcOwnedSlotDrops(_generalRcOwnedSlots);
        }
    }

    // A slot registered while its type was unresolved, which has since resolved to a type no
    // release exists for (an Int): it never held a heap value, so there is nothing to release
    // (GRC_NO_INLINEOWNEDSLOTSKIP).
    private bool HoldsInlineValueOnly(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_INLINEOWNEDSLOTSKIP") is null
            && Prune(type) is not (TypeRef.TTuple or TypeRef.TList or TypeRef.TNamedType or TypeRef.TStr or TypeRef.TBytes
                or TypeRef.TBigInt or TypeRef.TFun or TypeRef.TVar or TypeRef.TTypeParam);

    private void EmitGeneralRcOwnedSlotDrops(List<GeneralRcOwnedSlot> ownedSlots)
    {
        foreach (GeneralRcOwnedSlot owned in ownedSlots)
        {
            if (owned.UnstartedTask)
            {
                EmitUnstartedTaskSlotDrop(owned);
                continue;
            }

            if (HoldsInlineValueOnly(owned.Type))
            {
                continue;
            }

            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int presentTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, zeroTemp));
            string skipLabel = NewLabel("general_rc_owned_absent");
            Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
            int referenceCountedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, valueTemp));
            Emit(new IrInst.JumpIfFalse(referenceCountedTemp, skipLabel));
            EmitRuntimeManagedChildDrop(valueTemp, owned.Type);
            Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
            Emit(new IrInst.Label(skipLabel));
        }
    }

    // A record loop parameter only the normalization helper expresses (a state threaded through a
    // loop) is placed on the reference-counted heap like any other: normalized at entry and at the
    // back edge, its predecessor released. So is a monomorphic variant of these types (a type
    // expression, a syntax node): left in the arena it can never be placed, and a parameter that
    // can never be placed blocks every sibling that may hold it, the threaded state included. A
    // generic collection (a map, a tree) stays with the in-place specializations that rebuild it
    // in their own persistent region.
    private bool IsGeneralRcTcoParameterType(TypeRef.TNamedType named) =>
        GeneralRcEnabled
        && Environment.GetEnvironmentVariable("GRC_NO_TCO") is null
        && IsGeneralRcNamedType(named)
        && ((named.Symbol.Constructors.Count == 1 && named.Symbol.Constructors[0].DeclaringSyntax.FieldNames.Count > 0)
            || IsGeneralRcTcoVariantParameterType(named));

    private bool IsGeneralRcTcoVariantParameterType(TypeRef.TNamedType named) =>
        (named.TypeArgs.Count == 0 || IsGeneralRcTcoGenericWrapperParameterType(named))
        && Environment.GetEnvironmentVariable("GRC_NO_VARIANTPARAM") is null
        && !(named.Symbol.Constructors.Count == 1 && named.Symbol.Constructors[0].DeclaringSyntax.FieldNames.Count > 0);

    // A variant parameter is placed only where the shape analysis saw the loop's self-calls: a
    // tail-modulo-cons function's self-call sits inside a cons and is never classified, and its
    // unchanged parameters are embedded in the cells it produces, which a release at the loop's exit
    // would leave dangling. A parameter every self-call hands on unchanged is left as it is too.
    private bool IsUnplaceableGeneralRcVariantParameter(TcoContext tco, TcoParamStaticFacts facts, TypeRef parameterType) =>
        parameterType is TypeRef.TNamedType named
        && IsGeneralRcTcoVariantParameterType(named)
        && IsGeneralRcNamedType(named)
        && (tco.TmcShapePresent || facts.LoopInvariant);

    // A list loop parameter whose elements are of the contract's types (an accumulator of call
    // results) is placed on the reference-counted heap too, so each iteration's owned results can be
    // released once the successor list holds its own references to them.
    private bool IsGeneralRcTcoListElement(TypeRef elementType) =>
        GeneralRcEnabled && Environment.GetEnvironmentVariable("GRC_NO_LISTS") is null && Prune(elementType) is TypeRef.TNamedType named && IsGeneralRcNamedType(named);

    // The loop parameters each loop hands to a specializable rewriter (`Map.set`, say): the reuse
    // specialization keeps those in its persistent region, which a reference-counted placement
    // would take away. One whose specialization call can consume an owned reference is placed on
    // the counted heap like any other parameter (Lowering.OwnedSpecializationAccumulator.cs).
    private readonly Dictionary<TcoContext, HashSet<string>> _generalRcSpecializationAccumulators =
        new(ReferenceEqualityComparer.Instance);

    private void RecordGeneralRcSpecializationAccumulators(Expr.Lambda lam, TcoContext tco)
    {
        var paramNames = new HashSet<string>(tco.ParamNames, StringComparer.Ordinal) { lam.ParamName };
        var accumulators = new Dictionary<string, string>(StringComparer.Ordinal);
        CollectSpecializableCallArgs(lam.Body, paramNames, accumulators);
        _generalRcSpecializationAccumulators[tco] = new HashSet<string>(
            accumulators.Where(pair => !OwnedSpecializationAccumulatorsActive
                || !HasOwnedSpecializationAccumulatorShape(lam, tco, pair.Key, pair.Value)).Select(pair => pair.Key),
            StringComparer.Ordinal);
    }

    private bool IsGeneralRcSpecializationAccumulator(TcoContext tco, TcoParamStaticFacts facts, TypeRef parameterType) =>
        parameterType is TypeRef.TNamedType named
        && IsGeneralRcTcoParameterType(named)
        && _generalRcSpecializationAccumulators.TryGetValue(tco, out HashSet<string>? accumulators)
        && accumulators.Contains(facts.ParamName);

    private readonly Dictionary<string, string> _generalRcDropperLabels = new(StringComparer.Ordinal);

    /// <summary>
    /// Releases a reference-counted value of a type only the normalization helper expresses,
    /// through a dropper synthesized once per type: on the last reference it releases every owned
    /// field of the live constructor, then the cell.
    /// </summary>
    private void EmitGeneralRuntimeManagedAdtDrop(int valueTemp, TypeRef.TNamedType named)
    {
        RequireRegularType(named, "reference-counted helper");
        string key = Pretty(named);
        if (!_generalRcDropperLabels.TryGetValue(key, out string? label))
        {
            label = $"__rcdrop_general_{_nextLambdaId++}";
            // Registered before the body, so a field of the same type calls this dropper.
            _generalRcDropperLabels[key] = label;
            SynthesizedBodyState saved = BeginSynthesizedBody();
            EmitGeneralDropperBodyMarked(named);
            AddFunction(
                new IrFunction(
                    Label: label,
                    Instructions: new List<IrInst>(_inst),
                    LocalCount: _nextLocalSlot,
                    TempCount: _nextTempSlot,
                    HasEnvAndArgParams: true),
                new IrFunctionOrigin(
                    label,
                    IrFunctionOriginKind.RuntimeManagedAdtDropper,
                    CompilerOwner: new CompilerFunctionOwner(CompilerFunctionOwnerKind.Type, key),
                    StableDiscriminator: key));
            RestoreEnclosingBodyState(saved);
        }

        EmitGeneralDropperCall(valueTemp, named, label);
    }

    private void EmitGeneralRuntimeManagedAdtDropperBody(TypeRef.TNamedType named)
    {
        NewLocal(); // slot 0: env (implicit)
        int argSlot = NewLocal(); // slot 1: value (implicit)
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, argSlot));

        string sharedLabel = NewLabel("rcdrop_general_shared");
        int uniqueTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(uniqueTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));

        TypeSymbol symbol = named.Symbol;
        int tagTemp = EmitAdtTag(valueTemp, symbol);
        List<(long Tag, string Label)> cases = symbol.Constructors
            .Select(constructor => ((long)GetConstructorTag(constructor), NewLabel("rcdrop_general_ctor")))
            .ToList();
        Emit(new IrInst.SwitchTag(tagTemp, cases, sharedLabel));
        for (int i = 0; i < symbol.Constructors.Count; i++)
        {
            ConstructorSymbol constructor = symbol.Constructors[i];
            Emit(new IrInst.Label(cases[i].Label));
            bool tagless = IsTaglessConstructor(constructor);
            for (int index = 0; index < constructor.Arity; index++)
            {
                TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, index, named));
                if (CanArenaReset(fieldType))
                {
                    continue;
                }

                int childTemp = NewTemp();
                Emit(new IrInst.GetAdtField(childTemp, valueTemp, index, tagless));
                EmitRuntimeManagedChildDrop(childTemp, fieldType);
            }

            Emit(new IrInst.Jump(sharedLabel));
        }

        Emit(new IrInst.Label(sharedLabel));
        Emit(new IrInst.RcDrop(valueTemp, RuntimeManagedAdtTypeName(named), RuntimeManaged: true));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(resultTemp, 0));
        Emit(new IrInst.Return(resultTemp));
    }

    /// <summary>
    /// Emits a call to the normalization helper of <paramref name="valueType"/>, a named type only
    /// that helper expresses, and returns its result, an owned reference-counted value. A copy that
    /// must also release the source's children is a move the helper does not perform.
    /// </summary>
    private int EmitRuntimeManagedAdtNormalizerCall(int sourceTemp, TypeRef valueType, bool releaseSourceChildren)
    {
        if (releaseSourceChildren
            || valueType is not TypeRef.TNamedType named
            || !(NeedsRuntimeManagedAdtNormalizer(named) || IsInlineCopiedContractRecord(named)))
        {
            throw new InvalidOperationException($"Unsupported runtime-managed TCO aggregate: {Pretty(valueType)}.");
        }

        string label;
        int envTemp;
        if (_sharedNormalizerEnv is { } sharedEnv && SharesNormalizerCopies(named))
        {
            label = SynthesizeSharedNormalizer(named);
            envTemp = sharedEnv();
        }
        else
        {
            label = SynthesizeRuntimeManagedAdtNormalizer(named);
            envTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(envTemp, 0));
        }

        int resultTemp = NewTemp();
        Emit(new IrInst.CallKnown(resultTemp, label, envTemp, sourceTemp));
        MarkRuntimeManagedTemp(resultTemp);
        return resultTemp;
    }

    private string SynthesizeRuntimeManagedAdtNormalizer(TypeRef.TNamedType named)
    {
        RequireRegularType(named, "reference-counted helper");
        string key = Pretty(named);
        if (_runtimeManagedAdtNormalizerLabels.TryGetValue(key, out string? existing))
        {
            return existing;
        }

        string label = $"__rcnorm_{_nextLambdaId++}";
        // Registered before the body, so a field of the same type calls this helper.
        _runtimeManagedAdtNormalizerLabels[key] = label;

        SynthesizedBodyState saved = BeginSynthesizedBody();
        EmitRuntimeManagedAdtNormalizerBody(named);
        AddFunction(
            new IrFunction(
                Label: label,
                Instructions: new List<IrInst>(_inst),
                LocalCount: _nextLocalSlot,
                TempCount: _nextTempSlot,
                HasEnvAndArgParams: true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.RuntimeManagedAdtNormalizer,
                CompilerOwner: new CompilerFunctionOwner(
                    CompilerFunctionOwnerKind.Type,
                    key),
                StableDiscriminator: key));
        RestoreEnclosingBodyState(saved);
        return label;
    }

    // A reference-counted value is retained whole; an arena or static one is copied cell by cell,
    // each constructor's owned fields normalized in turn.
    private void EmitRuntimeManagedAdtNormalizerBody(TypeRef.TNamedType named)
    {
        NewLocal(); // slot 0: env (implicit)
        int argSlot = NewLocal(); // slot 1: the value (implicit)
        int sourceTemp = NewTemp();
        Emit(new IrInst.LoadLocal(sourceTemp, argSlot));
        int resultTemp = EmitReferenceOrCopy(sourceTemp, () => EmitRuntimeManagedAdtCopy(sourceTemp, named));
        Emit(new IrInst.Return(resultTemp));
    }

    private int EmitRuntimeManagedAdtCopy(int sourceTemp, TypeRef.TNamedType named)
    {
        TypeSymbol symbol = named.Symbol;
        if (symbol.Constructors.Count == 1)
        {
            if (IsImmortalNullaryNormalizationType(named))
            {
                int nullaryTemp = NewTemp();
                TryEmitImmortalNullaryNormalization(nullaryTemp, named);
                MarkRuntimeManagedTemp(nullaryTemp);
                return nullaryTemp;
            }

            return EmitRuntimeManagedConstructorCopy(sourceTemp, named, symbol.Constructors[0]);
        }

        int resultSlot = NewLocal();
        int tagTemp = EmitAdtTag(sourceTemp, symbol);
        List<(long Tag, string Label)> cases = symbol.Constructors
            .Select(constructor => ((long)GetConstructorTag(constructor), NewLabel("rcnorm_ctor")))
            .ToList();
        string endLabel = NewLabel("rcnorm_end");
        Emit(new IrInst.SwitchTag(tagTemp, cases, cases[0].Label));
        for (int i = 0; i < symbol.Constructors.Count; i++)
        {
            Emit(new IrInst.Label(cases[i].Label));
            int branchTemp = EmitRuntimeManagedConstructorCopy(sourceTemp, named, symbol.Constructors[i]);
            Emit(new IrInst.StoreLocal(resultSlot, branchTemp));
            Emit(new IrInst.Jump(endLabel));
        }

        Emit(new IrInst.Label(endLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        MarkRuntimeManagedTemp(resultTemp);
        return resultTemp;
    }

    private int EmitRuntimeManagedConstructorCopy(
        int sourceTemp,
        TypeRef.TNamedType named,
        ConstructorSymbol constructor)
    {
        int resultTemp = NewTemp();
        Emit(new IrInst.CopyOutArena(
            resultTemp,
            sourceTemp,
            AdtAllocationSizeBytes(constructor),
            RuntimeManaged: true,
            IrInst.CopyOutPurpose.RcNormalization));
        bool tagless = IsTaglessConstructor(constructor);
        for (int index = 0; index < constructor.Arity; index++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, index, named));
            if (CanArenaReset(fieldType))
            {
                continue;
            }

            int childTemp = NewTemp();
            Emit(new IrInst.GetAdtField(childTemp, sourceTemp, index, tagless));
            int normalizedChild = EmitRuntimeManagedTcoDeepCopy(childTemp, fieldType);
            Emit(new IrInst.SetAdtField(resultTemp, index, normalizedChild, tagless));
        }

        MarkRuntimeManagedTemp(resultTemp);
        return resultTemp;
    }
}
