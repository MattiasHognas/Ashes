using Ashes.Frontend;

namespace Ashes.Semantics;

// A match over a counted value owns it for the arm and releases it, parts included, where the arm
// ends. A closure the arm returns (`match mk(n) with | (c, m) -> given (u) -> c + fromInt(m)`)
// outlives that release, so an arena closure must not store a part of the value as it is: it stores
// an arena copy of the part, of the part's own type (GRC_NO_MATCHARMCLOSURECAPTURECOPY). Any other
// arena closure over the value that the arm's result can hold (one a call built over a part) keeps
// the value unreleased, as a let owner is kept (GRC_NO_MATCHARMCLOSUREOWNERKEPT).
public sealed partial class Lowering
{
    private static bool MatchArmClosureCaptureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_MATCHARMCLOSURECAPTURECOPY") is null;

    private static bool MatchArmClosureOwnerKeptEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_MATCHARMCLOSUREOWNERKEPT") is null;

    // An arm owns the value it matched whether or not the general contract is on, and its scope
    // releases it, so the closure it returns needs copies of the parts, or the owner kept, in code a
    // parallel worker may run and beside a handler whose post owns nothing as well; a loop's exit
    // releases its counted parameters the same way. There such a closure read a released text or
    // list (GRC_NO_ARMCLOSURERULESOUTSIDECONTRACT).
    private bool ArmClosureRulesApply
        => GeneralRcEnabled || Environment.GetEnvironmentVariable("GRC_NO_ARMCLOSURERULESOUTSIDECONTRACT") is null;

    // The closure literals the arms being lowered return, each with the ownership scope of its arm.
    private readonly Dictionary<Expr.Lambda, Dictionary<string, OwnershipInfo>> _matchArmResultClosures = new(ReferenceEqualityComparer.Instance);

    private T WithMatchArmResultClosures<T>(Expr body, Func<T> lower)
    {
        if (!MatchArmClosureCaptureCopyEnabled || !ArmClosureRulesApply || _ownershipScopes.Count == 0)
        {
            return lower();
        }

        List<Expr.Lambda> closures = [];
        CollectEscapingTerminalLambdas(body, closures, 0);
        CollectNamedTerminalLambdas(body, closures, 0);
        // A closure an enclosing arm returns too keeps the enclosing arm's registration.
        List<Expr.Lambda> added = closures.FindAll(closure => _matchArmResultClosures.TryAdd(closure, _ownershipScopes.Peek()));
        // A call the arm returns is handed arena copies of the parts it is passed as a chain's
        // terminal call is of its let owners, instead of keeping the matched value.
        List<Expr.Call> calls = EnterEscapingTerminalCalls(body);
        try
        {
            return lower();
        }
        finally
        {
            LeaveEscapingTerminalCalls(calls);
            foreach (Expr.Lambda closure in added)
            {
                _matchArmResultClosures.Remove(closure);
            }
        }
    }

    // The closure literals an arm returns under a name (`| c :: rest -> let k = given (u) -> .. in k`).
    // Built counted, such a closure retains the parts; built in the arena it stored them bare, and the
    // matched value was kept for it whichever of the two ran (GRC_NO_NAMEDARMCLOSURECOPY).
    private static void CollectNamedTerminalLambdas(Expr body, List<Expr.Lambda> closures, int depth)
    {
        if (depth > 16 || Environment.GetEnvironmentVariable("GRC_NO_NAMEDARMCLOSURECOPY") is not null)
        {
            return;
        }

        switch (body)
        {
            case Expr.Let let:
                if (let.Value is Expr.Lambda lambda && TerminalReturnsBinding(let.Body, let.Name, 0))
                {
                    closures.Add(lambda);
                }

                CollectNamedTerminalLambdas(let.Body, closures, depth + 1);
                break;
            case Expr.If conditional:
                CollectNamedTerminalLambdas(conditional.Then, closures, depth + 1);
                CollectNamedTerminalLambdas(conditional.Else, closures, depth + 1);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectNamedTerminalLambdas(matchCase.Body, closures, depth + 1);
                }

                break;
        }
    }

    // The slot and type of a name bound in this frame: a pattern's binder, or a let naming one again.
    private (int Slot, TypeRef Type)? SlotBindingOf(string name)
        => Lookup(name) switch
        {
            Binding.Local local => (local.Slot, local.Type),
            Binding.Scheme scheme => (scheme.Slot, scheme.S.Body),
            _ => null,
        };

    private bool TryCopyMatchedPartCapture(Expr.Lambda lambda, string capture, int captureTemp, LoweredValueRequest request, out int copyTemp)
    {
        copyTemp = captureTemp;
        if (!MatchArmClosureCaptureCopyEnabled
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || !(_matchArmResultClosures.ContainsKey(lambda) || _escapingArenaCopyClosures.ContainsKey(lambda))
            || LookupOwnedValue(capture) is not { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, IsDropped: false } owner
            || owner.FrameDepth != _lambdaDepth
            || SlotBindingOf(capture) is not { } binding)
        {
            return false;
        }

        // A let chain's closure outlives every owner the chain binds, and the chain's own rule copies
        // a whole owner; an arm's closure outlives only the owners of the arm.
        bool copied = _escapingArenaCopyClosures.ContainsKey(lambda)
            ? binding.Slot != owner.Slot
            : _matchArmResultClosures[lambda].ContainsValue(owner);
        if (!copied)
        {
            return false;
        }

        TypeRef type = Prune(binding.Type);
        if (ContainsUnresolvedLayoutType(type, []) || CanArenaReset(type))
        {
            return false;
        }

        if (type is TypeRef.TFun)
        {
            if (!ArenaClosureTwinEnabled || HasFreeTypeVariables(type))
            {
                return false;
            }

            HideArenaCopiedCapture(lambda, owner);
            NoteArenaCopiedClosureOwner(lambda, owner);
            copyTemp = EmitArenaClosureCaptureCopy(captureTemp, type);
            return true;
        }

        return TryCopyEscapingOwnerIntoArena(lambda, owner, captureTemp, type, out copyTemp);
    }

    // The slots of the names an arm's pattern bound to parts of an owner.
    private readonly HashSet<(OwnershipInfo Owner, int Slot)> _matchedPartSlots = [];

    private void NoteMatchedPart(string binderName, string ownerName)
    {
        if (LookupOwnedValue(ownerName) is { } owner && Lookup(binderName) is Binding.Local local && local.Slot != owner.Slot)
        {
            _matchedPartSlots.Add((owner, local.Slot));
        }
    }

    // A counted closure that captures a part of an owner took the owner over and released the part
    // as a value of the owner's type (a string as the tuple holding it). It holds a reference of its
    // own to the part instead, released as the part's type, and the owner stays with its scope
    // (GRC_NO_COUNTEDCLOSUREPARTCAPTURE).
    private TypeRef? CountedClosurePartCaptureType(string capture, LoweredValueRequest request)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_COUNTEDCLOSUREPARTCAPTURE") is not null
            || !ArmClosureRulesApply
            || !request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || LookupOwnedValue(capture) is not { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, PerceusPatternOwner: false, Type: { } ownerType } owner
            || owner.FrameDepth != _lambdaDepth
            || SlotBindingOf(capture) is not { } binding)
        {
            return null;
        }

        TypeRef type = Prune(binding.Type);
        if (_runTimeRetainedCaptures?.Contains(capture) == true)
        {
            return type;
        }

        if (binding.Slot == owner.Slot)
        {
            return IsRetainableClosurePart(type) && IsOwnerBoundBeforeTheBranch(owner) ? type : null;
        }

        return _matchedPartSlots.Contains((owner, binding.Slot))
            || !string.Equals(Pretty(type), Pretty(Prune(ownerType)), StringComparison.Ordinal)
                ? type
                : null;
    }

    private bool IsRetainableClosurePart(TypeRef type)
        => !CanArenaReset(type)
            && !ContainsUnresolvedLayoutType(type, [])
            && (type is TypeRef.TFun ? !HasFreeTypeVariables(type) : DeepCopyIsComplete(type) || IsRetainableClosureHolder(type));

    // A part holding closures (`Action(f)`, `Many(xs, f)`) has no complete deep copy, but a retain
    // copies nothing: every closure counted data holds is of an admitted type and owns its captures,
    // and the part's release, by its live constructor, reaches them all
    // (GRC_NO_CLOSUREHOLDERPARTCAPTURE).
    private static bool ClosureHolderCaptureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSUREHOLDERPARTCAPTURE") is null;

    private bool IsRetainableClosureHolder(TypeRef type)
        => ClosureHolderCaptureEnabled
            && type is TypeRef.TNamedType or TypeRef.TTuple
            && !HasFreeTypeVariables(type)
            && HoldsClosurePart(type, 0)
            && HasReleasedParts(type, 0)
            && CountedResultOwnsItsClosures(type, new HashSet<string>(StringComparer.Ordinal));

    // A finite shape every part of which the release by type reaches.
    private bool HasReleasedParts(TypeRef type, int depth)
        => HasReleasedParts(type, depth, new Dictionary<string, int>(StringComparer.Ordinal));

    private bool HasReleasedParts(TypeRef type, int depth, Dictionary<string, int> releasedFrom)
        => depth <= MaxReturnedAggregateDepth && Prune(type) switch
        {
            TypeRef.TFun or TypeRef.TStr or TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune => true,
            TypeRef.TTuple tuple => tuple.Elements.All(element => HasReleasedParts(element, depth + 1, releasedFrom)),
            TypeRef.TList list => HasReleasedParts(list.Element, depth + 1, releasedFrom),
            TypeRef.TNamedType named => HasReleasedFields(named, depth, releasedFrom),
            _ => false,
        };

    // A named type whose fields were all reached from this depth or a deeper one is reached from here
    // as well, so it is walked once per depth and not once per path to it. It is noted only after the
    // walk: a type met again inside itself runs into the depth limit and declines.
    private bool HasReleasedFields(TypeRef.TNamedType named, int depth, Dictionary<string, int> releasedFrom)
    {
        string key = Pretty(named);
        if (releasedFrom.TryGetValue(key, out int earlier) && earlier >= depth)
        {
            return true;
        }

        if (named.Symbol.IsZeroCost
            || BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
            || (named.Symbol.Constructors.Count != 1 && !ReleasesByLiveConstructor(named))
            || !ConstructorFieldTypes(named).All(field => HasReleasedParts(field, depth + 1, releasedFrom)))
        {
            return false;
        }

        releasedFrom[key] = depth;
        return true;
    }

    private int RetainCountedClosurePart(int captureTemp, TypeRef type)
    {
        if (!IsRetainableClosurePart(type))
        {
            return captureTemp;
        }

        int partTemp = NewTemp();
        Emit(new IrInst.RcDup(partTemp, captureTemp, RuntimeManaged: true, MayBeEmpty: MayUseEmptyListRepresentation(type)));
        return partTemp;
    }

    // A part whose type has no known layout cannot be retained: the owner is kept unreleased for it.
    private void ClassifyCountedClosurePart(int envOffset, string capture, TypeRef type, List<(int EnvOffset, TypeRef Type)> runtimeManagedCaptures)
    {
        if (IsRetainableClosurePart(type))
        {
            runtimeManagedCaptures.Add((envOffset, type));
        }
        else if (!CanArenaReset(type) && LookupOwnedValue(capture) is { } owner)
        {
            owner.ReleaseKind = ResourceReleaseKind.Moved;
        }
    }

    // At an arm's exit, before its scope releases the arm's owners.
    private void KeepArmOwnersBorrowedByResultClosure((int Temp, TypeRef Type) result)
    {
        if (!MatchArmClosureOwnerKeptEnabled || !ArmClosureRulesApply || _ownershipScopes.Count == 0)
        {
            return;
        }

        foreach (string name in _ownershipScopes.Peek().Keys.ToList())
        {
            KeepMatchArmOwner(name, result);
        }
    }
}
