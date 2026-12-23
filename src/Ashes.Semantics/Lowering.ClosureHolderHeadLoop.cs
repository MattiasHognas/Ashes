using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The head of a cell in front of the function's own recursive call (<c>up(e) :: map(rest)</c>),
/// when it is a closure or holds one. The cells are linked in a loop only when each can be counted
/// as it is built; an element still in the arena left the function plain recursion, one native frame
/// per element, and a list of some ten thousand closures overflowed the stack. The counted copy the
/// finished list needed anyway is made before the cell: a counted value is retained, an arena one
/// copied through the normalizers of its closures, which retain what is counted already, and the
/// references an arena literal took for its parts are given up behind the copy. A head the branches
/// of a <c>match</c> or an <c>if</c> yield is settled in each branch, where its literal is known
/// (<c>GRC_NO_CLOSUREHOLDERHEADLOOP</c>).
/// </summary>
public sealed partial class Lowering
{
    // The branches of one head: the counted value of its own each yielded, and the local telling at
    // run time whether the one that ran did.
    private sealed class LoopHeadBranches(int ownedSlot)
    {
        public int OwnedSlot { get; } = ownedSlot;

        public Dictionary<Expr, int> Settled { get; } = new(ReferenceEqualityComparer.Instance);
    }

    private readonly Dictionary<Expr, LoopHeadBranches> _loopHeadBranches = new(ReferenceEqualityComparer.Instance);

    private LoweredValue LowerClosureHolderHead(bool tmcCandidate, Expr.Cons cons, Func<LoweredValue> lower)
    {
        if (!tmcCandidate
            || Environment.GetEnvironmentVariable("GRC_NO_CLOSUREHOLDERHEADLOOP") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || !CanTestRepresentation
            || HandsLoopUnplacedVariant(cons.Tail))
        {
            return lower();
        }

        Expr head = cons.Head;

        if (head is not (Expr.If or Expr.Match or Expr.Let))
        {
            LoweredValue value = lower();
            return IsRuntimeManagedResultTemp(value.Temp) || !IsCountableClosureHolder(value.Type) ? value : OwnLoopHead(head, value);
        }

        List<Expr> endings = [];
        CollectFreshEscapeTerminals(head, endings);
        LoopHeadBranches branches = new(NewLocal());
        EmitStoreConstant(branches.OwnedSlot, 0);
        foreach (Expr ending in endings)
        {
            _loopHeadBranches[ending] = branches;
        }

        LoweredValue joined = lower();
        foreach (Expr ending in endings)
        {
            _loopHeadBranches.Remove(ending);
        }

        return SettleLoopHeadJoin(joined, branches, endings.Count);
    }

    // A parameter of a type with several constructors is not always placed on the counted heap in a
    // loop building a list (Lowering.TmcGenericVariantLoop.cs). Where it is not, a new value handed to
    // it (`f :: go(rest)(Some(reaches))`) stays an arena cell whose references no back edge gives up,
    // while the caller of a recursive call still holds them.
    private bool HandsLoopUnplacedVariant(Expr selfCall)
    {
        List<Expr> arguments = [];
        Expr current = selfCall;
        while (current is Expr.Call call)
        {
            arguments.Insert(0, call.Arg);
            current = call.Func;
        }

        if (_tcoCtx is not { } loop || arguments.Count != loop.ParamSlots.Count)
        {
            return true;
        }

        for (int ordinal = 0; ordinal < arguments.Count; ordinal++)
        {
            int slot = loop.ParamSlots[ordinal];
            if (arguments[ordinal] is Expr.Var variable && Lookup(variable.Name) is Binding.Local passed && passed.Slot == slot)
            {
                continue;
            }

            TypeRef? type = _scopes.SelectMany(scope => scope.Values).OfType<Binding.Local>().FirstOrDefault(binding => binding.Slot == slot)?.T;
            if (type is null
                || Prune(type) is TypeRef.TVar
                || (loop.ParamFacts.TryGetValue(slot, out TcoParamStaticFacts? facts)
                    && IsUnplaceableGeneralRcVariantParameter(loop, facts, Prune(type))
                    && !loop.IsRuntimeManagedSlot(slot)
                    && !IsGeneralRcGenericVariantLoopParameter(loop, facts, type, requireExitContract: false)))
            {
                return true;
            }
        }

        return false;
    }

    private LoweredValue SettleLoopHeadJoin(LoweredValue joined, LoopHeadBranches branches, int endings)
    {
        if (branches.Settled.Count == 0 || IsRuntimeManagedResultTemp(joined.Temp))
        {
            return joined;
        }

        if (branches.Settled.Count == endings)
        {
            MarkRuntimeManagedTemp(joined.Temp, type: Prune(joined.Type));
            return CreateLoweredValue(joined.Temp, joined.Type);
        }

        // A branch lowered before the type of the head was known handed on its value as it was.
        int ownedTemp = EmitRuntimeManagedTcoDeepCopy(joined.Temp, Prune(joined.Type));
        ReleaseBranchReference(joined, branches.OwnedSlot);
        MarkRuntimeManagedTemp(ownedTemp, type: Prune(joined.Type));
        return CreateLoweredValue(ownedTemp, joined.Type);
    }

    private (int Temp, TypeRef Type) OwnLoopHeadBranch(Expr branch, (int Temp, TypeRef Type) lowered)
    {
        if (_loopHeadBranches.Count == 0
            || !_loopHeadBranches.TryGetValue(branch, out LoopHeadBranches? branches)
            || (branches.Settled.TryGetValue(branch, out int settled) && settled == lowered.Temp)
            || !IsCountableClosureHolder(lowered.Type))
        {
            return lowered;
        }

        LoweredValue owned = OwnLoopHead(branch, CreateLoweredValue(lowered.Temp, lowered.Type));
        // The branch hands its join a reference of its own, also where it returns a binding of the
        // walked list.
        RecordRetainedPatternOwnerArmTemp(owned.Temp);
        RecordNormalizedJoinTemp(owned.Temp);
        EmitStoreConstant(branches.OwnedSlot, 1);
        branches.Settled[branch] = owned.Temp;
        return (owned.Temp, lowered.Type);
    }

    // A branch already holding a reference of its own needs none from the hand-over to its join.
    private bool IsSettledLoopHeadBranch(Expr branch)
        => _loopHeadBranches.TryGetValue(branch, out LoopHeadBranches? branches) && branches.Settled.ContainsKey(branch);

    // Whether an arm is such a branch, or a choice between some.
    private bool YieldsSettledLoopHead(Expr arm)
    {
        if (_loopHeadBranches.Count == 0)
        {
            return false;
        }

        List<Expr> endings = [];
        CollectFreshEscapeTerminals(arm, endings);
        return endings.Exists(IsSettledLoopHeadBranch);
    }

    // The value as a counted one with a reference the cell takes over.
    private LoweredValue OwnLoopHead(Expr source, LoweredValue value)
    {
        if ((source is not Expr.Var && IsNewlyProducedRcTemp(value.Temp)) || IsCellReferenceOfCountedLet(source, value.Temp))
        {
            return value;
        }

        TypeRef type = Prune(value.Type);
        int ownedTemp = EmitRuntimeManagedTcoDeepCopy(value.Temp, type);
        if (ownedTemp != value.Temp && type is TypeRef.TTuple)
        {
            ReleaseNormalizedHeadTupleDuplicates(value.Temp);
        }
        else if (ownedTemp != value.Temp && type is TypeRef.TNamedType)
        {
            ReleaseNormalizedHeadConstructorDuplicates(value.Temp, exceptKept: true);
        }

        MarkRuntimeManagedTemp(ownedTemp, type: type);
        _patternOwnerNormalizedTemps.Add(ownedTemp);
        return CreateLoweredValue(ownedTemp, value.Type);
    }

    // A closure, tuple or constructor whose parts a release knows and whose closures are all of a
    // type admitted to counted data.
    private bool IsCountableClosureHolder(TypeRef type)
    {
        TypeRef holder = Prune(type);
        if (holder is not (TypeRef.TFun or TypeRef.TTuple or TypeRef.TNamedType)
            || ContainsUnresolvedLayoutType(holder, [])
            || HasFreeTypeVariables(holder)
            || !HoldsClosurePart(holder, 0)
            || !HasReleasedParts(holder, 0))
        {
            return false;
        }

        List<TypeRef> functions = [];
        AddFunctionPartTypes(holder, functions, new HashSet<string>(StringComparer.Ordinal));
        return functions.TrueForAll(IsClosureDataAdmissible) && CanRuntimeManageTcoListElement(holder);
    }
}
