using System.Diagnostics;
using System.Linq;
using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // ---------------- scopes / helpers ----------------

    private Binding? Lookup(string name)
    {
        return _scopes.Peek().TryGetValue(name, out var b) ? b : null;
    }

    // --- Resource tracking helpers ---

    /// <summary>
    /// Returns true if the given pruned type is a resource type requiring deterministic cleanup.
    /// </summary>
    private bool IsResourceType(TypeRef prunedType)
    {
        TypeRef represented = EraseZeroCostTypeRepresentation(prunedType);
        return represented switch
        {
            TypeRef.TNamedType named => BuiltinRegistry.IsResourceTypeName(named.Symbol.Name),
            TypeRef.TOpaque opaque => _externalResourceTypes.ContainsKey(opaque.Name),
            _ => false,
        };
    }

    /// <summary>
    /// Returns the owned type name if the type is an owned type (heap-allocated),
    /// otherwise null. Copy types (Int, Float, Bool) return null.
    /// </summary>
    private string? GetOwnedTypeName(TypeRef prunedType)
    {
        TypeRef represented = EraseZeroCostTypeRepresentation(prunedType);
        return represented switch
        {
            TypeRef.TStr => "String",
            TypeRef.TBytes => "Bytes",
            TypeRef.TBigInt => "BigInt",
            TypeRef.TList => "List",
            TypeRef.TTuple => "Tuple",
            TypeRef.TFun => "Function",
            TypeRef.TNamedType named => RuntimeManagedAdtTypeName(named),
            TypeRef.TOpaque opaque when _externalResourceTypes.ContainsKey(opaque.Name) => opaque.Name,
            TypeRef.TResourceKeeper => ResourceKeeperTypeName,
            _ => null // Copy types (Int, Float, Bool), TNever, TVar, TTypeParam
        };
    }

    // The type name a release or cleanup instruction carries for a user aggregate. The backend
    // releases a `Function` through the closure protocol (its dropper at the closure's fourth
    // word), so a user type of that name is tagged apart from it.
    private static string RuntimeManagedAdtTypeName(TypeRef.TNamedType named)
        => string.Equals(named.Symbol.Name, "Function", StringComparison.Ordinal)
            ? "Function_"
            : named.Symbol.Name;

    /// <summary>
    /// Returns the resource type name if the type is a resource type, otherwise null.
    /// Resource types are a subset of owned types with special cleanup behavior.
    /// </summary>
    private string? GetResourceTypeName(TypeRef prunedType)
    {
        TypeRef represented = EraseZeroCostTypeRepresentation(prunedType);
        return represented switch
        {
            TypeRef.TNamedType named when BuiltinRegistry.IsResourceTypeName(named.Symbol.Name) => named.Symbol.Name,
            TypeRef.TOpaque opaque when _externalResourceTypes.ContainsKey(opaque.Name) => opaque.Name,
            _ => null,
        };
    }

    /// <summary>
    /// Returns true if the type is, or transitively contains, a resource type that needs
    /// deterministic cleanup — e.g. <c>Result(Str, FileHandle)</c>, <c>Maybe(Socket)</c>,
    /// <c>(FileHandle, Int)</c>, <c>List(Socket)</c>. Closures (<see cref="TypeRef.TFun"/>) are
    /// excluded: a resource captured by a closure is handled by the escape logic (Gap B), not by
    /// dropping the closure value. Recursion is cycle-guarded for recursive ADTs.
    /// </summary>
    private readonly Dictionary<TypeRef, bool> _resourceBearingByResolvedType =
        new(ConcreteTypeRefEqualityComparer.Instance);

    private bool IsResourceBearing(TypeRef type)
    {
        TypeRef pruned = Prune(type);
        bool cacheable = !ValueTypeRemainsAbstract(pruned);
        if (cacheable && _resourceBearingByResolvedType.TryGetValue(pruned, out bool cached))
        {
            return cached;
        }

        bool result = IsResourceBearing(
            pruned,
            new HashSet<string>(StringComparer.Ordinal));
        if (cacheable)
        {
            _resourceBearingByResolvedType[pruned] = result;
        }

        return result;
    }

    private bool IsResourceBearing(TypeRef type, HashSet<string> visiting)
    {
        var pruned = Prune(type);
        switch (pruned)
        {
            case TypeRef.TOpaque opaque when _externalResourceTypes.ContainsKey(opaque.Name):
                return true;

            case TypeRef.TNamedType named when BuiltinRegistry.IsResourceTypeName(named.Symbol.Name):
                return true;

            case TypeRef.TNamedType named when IsNonRegularReentry(named, visiting):
                return named.TypeArgs.Any(argument => IsResourceBearing(argument, visiting));

            case TypeRef.TNamedType named:
                {
                    var key = Pretty(named);
                    if (!visiting.Add(key))
                    {
                        return false; // recursive ADT cycle — no resource found on this path
                    }

                    string? nonRegularKey = EnterNonRegularPath(named, visiting);

                    Dictionary<TypeParameterSymbol, TypeRef>? typeParamMap = null;
                    if (named.Symbol.TypeParameters.Count > 0 && named.TypeArgs.Count == named.Symbol.TypeParameters.Count)
                    {
                        typeParamMap = new Dictionary<TypeParameterSymbol, TypeRef>();
                        for (int i = 0; i < named.Symbol.TypeParameters.Count; i++)
                        {
                            typeParamMap[named.Symbol.TypeParameters[i]] = named.TypeArgs[i];
                        }
                    }

                    bool found = false;
                    foreach (var ctor in named.Symbol.Constructors)
                    {
                        for (int j = 0; j < ctor.Arity && !found; j++)
                        {
                            if (IsResourceBearing(ResolveFieldType(ctor.ParameterTypes[j], typeParamMap), visiting))
                            {
                                found = true;
                            }
                        }
                    }

                    visiting.Remove(key);
                    LeaveNonRegularPath(nonRegularKey, visiting);
                    return found;
                }

            case TypeRef.TTuple tuple:
                return tuple.Elements.Any(e => IsResourceBearing(e, visiting));

            case TypeRef.TList list:
                return IsResourceBearing(list.Element, visiting);

            default:
                return false;
        }
    }

    /// <summary>
    /// When a resource (or resource-bearing) binding is stored by name into an aggregate
    /// (constructor field, tuple element, list cell), its ownership moves into that aggregate:
    /// mark it consumed so its own scope no longer drops it. Otherwise the resource would be closed
    /// twice (once directly, once via the aggregate's recursive Drop) or — if the aggregate
    /// escapes — closed before the aggregate's user reads it (an aggregate analog of the Gap B
    /// closure escape). The aggregate now carries the cleanup, via recursive Drop or by transferring
    /// to its own consumer.
    /// </summary>
    private void MarkResourceArgMoved(Expr arg)
    {
        if (MarkResourceFieldMoved(arg) || arg is not Expr.Var v)
        {
            return;
        }

        if (LookupOwnedValue(v.Name) is not { } info)
        {
            ReleaseOwnersBehindChoice(v.Name);
            return;
        }

        if (!(info.IsResource || info.IsResourceBearing))
        {
            return;
        }

        if (info.IsDropped)
        {
            NoteLaterRelease(info);
        }
        else
        {
            info.ReleaseKind = ResourceReleaseKind.Moved;
        }
    }

    // The same for a value stored into an aggregate, whose owner closes the resource from then on.
    private void MarkResourceStored(Expr stored)
    {
        if (stored is Expr.Var variable
            && Lookup(variable.Name) is { } binding
            && (GetResourceTypeName(Prune(binding.Type)) is not null || (SecondStoreEnabled && HoldsResource(binding.Type))))
        {
            CheckSecondStore(variable);
            NoteCertainRelease(variable.Name, ResourceReleaseKind.Moved);
        }

        MarkResourceArgMoved(stored);
    }

    private int DuplicatePerceusPatternOwnerForAggregate(Expr argument, int argumentTemp)
    {
        // A head the element lowering copied out of its pattern owner into an owned
        // reference-counted value carries its own reference; a marker on top of it would retain
        // twice. A heap field read off the owner (`entry.name`) is a borrow of a child the owner
        // releases with itself, so an aggregate storing it needs a reference exactly as one storing
        // the owner does.
        string? ownerName = argument switch
        {
            Expr.Var variable => variable.Name,
            Expr.QualifiedVar qualified when IsHeapTemp(argumentTemp) => qualified.Module,
            _ => VariableBehindLetChain(argument),
        };
        if (ownerName is null
            || LookupOwnedValue(ownerName) is not
            { PerceusPatternOwner: true, IsDropped: false }
            || _patternOwnerNormalizedTemps.Contains(argumentTemp))
        {
            return argumentTemp;
        }

        int duplicatedTemp = NewTemp();
        // The marker is upgraded to runtime RC by FinalizePerceusPatternBindingOwners when the
        // root parameter's final placement is runtime-managed; otherwise it remains an identity.
        bool fieldMayBeEmpty = argument is Expr.QualifiedVar && TempMayBeEmptyList(argumentTemp);
        Emit(new IrInst.RcDup(duplicatedTemp, argumentTemp, MayBeEmpty: fieldMayBeEmpty));
        PatternOwnerAggregateDuplicates.Add(duplicatedTemp);
        return duplicatedTemp;
    }

    // The pattern-owner duplicates taken for an aggregate's elements, and those of them an owning
    // aggregate then normalized: the normalization takes the element's reference itself (a retain of
    // the owner's value, or a copy of an arena one), so the duplicate is released right after it by a
    // marker promoted together with the duplicate (FinalizePerceusPatternBindingOwners). Temps are
    // numbered per function, so both sets are kept per function: a duplicate an earlier function
    // released under the same number would otherwise keep a later one's release from being
    // emitted, and could have a later function's unrelated marker promoted. The function is told by
    // its temp ownership table, which every function lowering replaces and restores (an
    // instruction buffer swapped in for a synthesized sequence is not a new function).
    private readonly Dictionary<object, HashSet<int>> _patternOwnerAggregateDuplicatesByFunction =
        new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<object, HashSet<int>> _releasedPatternOwnerDuplicatesByFunction =
        new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<int> _sharedPatternOwnerAggregateDuplicates = [];

    private readonly HashSet<int> _sharedReleasedPatternOwnerDuplicates = [];

    private static bool PatternOwnerDuplicatesPerFunction
        => RuleSwitches.FUNCTIONSCOPEDOWNERDUPS;

    private HashSet<int> PatternOwnerAggregateDuplicates
        => PatternOwnerDuplicatesPerFunction ? PatternOwnerDuplicateSet(_patternOwnerAggregateDuplicatesByFunction) : _sharedPatternOwnerAggregateDuplicates;

    private HashSet<int> ReleasedPatternOwnerDuplicates
        => PatternOwnerDuplicatesPerFunction ? PatternOwnerDuplicateSet(_releasedPatternOwnerDuplicatesByFunction) : _sharedReleasedPatternOwnerDuplicates;

    // The locals holding a pattern-owner duplicate taken behind a branch of a call argument, per function.
    private readonly Dictionary<object, HashSet<int>> _patternOwnerDuplicateHolderSlotsByFunction =
        new(ReferenceEqualityComparer.Instance);

    private HashSet<int> PatternOwnerDuplicateHolderSlots => PatternOwnerDuplicateSet(_patternOwnerDuplicateHolderSlotsByFunction);

    private HashSet<int> PatternOwnerDuplicateSet(Dictionary<object, HashSet<int>> byFunction)
    {
        object key = PatternOwnerDuplicateScopeKey;
        if (!byFunction.TryGetValue(key, out HashSet<int>? temps))
        {
            temps = [];
            byFunction[key] = temps;
        }

        return temps;
    }

    private void ReleaseNormalizedPatternOwnerDuplicate(int elementTemp, TypeRef elementType)
    {
        if (RuleSwitches.SUPERSEDEDOWNERDUP
            && PatternOwnerAggregateDuplicates.Contains(elementTemp)
            && ReleasedPatternOwnerDuplicates.Add(elementTemp))
        {
            Emit(new IrInst.RcDrop(elementTemp, GetOwnedTypeName(Prune(elementType)) ?? "PatternBinding"));
        }
    }

    private bool IsHeapTemp(int temp)
        => _tempOwnershipFacts.TryGetValue(temp, out LoweredTempOwnershipFact? fact)
            && fact.Type is { } type
            && Prune(type) is not TypeRef.TVar
            && !CanArenaReset(Prune(type))
            && Prune(type) is not TypeRef.TFun;

    private bool TempMayBeEmptyList(int temp)
        => _tempOwnershipFacts.TryGetValue(temp, out LoweredTempOwnershipFact? fact)
            && fact.Type is { } type
            && MayUseEmptyListRepresentation(Prune(type));

    /// <summary>
    /// A transferred aggregate child or tail self-call argument receives a borrow when its source is
    /// an iteration-local runtime owner. Retain that successor before the current lexical owner is
    /// released. Runtime-managed parameters are not ownership-scope entries and therefore do not
    /// enter here.
    /// </summary>
    private int DuplicateRuntimeManagedOwnedValueForTransfer(
        Expr argument,
        int argumentTemp,
        TypeRef argumentType)
    {
        // The owner is read whole, or a heap-typed field is read out of it: the field is a borrow
        // of a child the owner releases with itself, so an aggregate storing it takes a reference
        // of its own just as one storing the owner does.
        string? ownerName = argument switch
        {
            Expr.Var variable => variable.Name,
            Expr.QualifiedVar qualified
                when !CanArenaReset(Prune(argumentType))
                    && !TryGetTraitMethod(qualified, out _, out _)
                    && !_capabilitySymbols.ContainsKey(qualified.Module)
                => qualified.Module,
            _ => VariableBehindLetChain(argument),
        };
        bool readsPart = !CanArenaReset(Prune(argumentType)) && LiveOwnerOfPart(argument) is not null;
        if (!readsPart
            && (ownerName is null
                || LookupOwnedValue(ownerName) is not { RuntimeManaged: true, PerceusPatternOwner: false } owner
                || owner.IsDropped && !IsHeldByCountedClosure(owner)))
        {
            RetainBorrowedRuntimeOwnersOfAlias(argument, argumentTemp, keepOwned: true);
            return argumentTemp;
        }

        if (StoresArenaCopyForKeptSuccessor(argumentType))
        {
            return RetainParkedForKeptSuccessor(argumentTemp, argumentType)
                ?? EmitArenaCopyOfReferenceCounted(argumentTemp, Prune(argumentType), releasesSource: false);
        }

        if (MayUseEmptyListRepresentation(Prune(argumentType)))
        {
            return EmitRuntimeManagedNullableDup(argumentTemp);
        }

        int duplicatedTemp = NewTemp();
        Emit(new IrInst.RcDup(duplicatedTemp, argumentTemp, RuntimeManaged: true));
        MarkRuntimeManagedTemp(duplicatedTemp);
        return duplicatedTemp;
    }

    // An owner a reference-counted closure of its scope took over (`(given (x) -> f(names), names)`):
    // the one reference it had is the closure environment's, released with the closure, so another
    // aggregate storing the value takes a reference of its own, as a second closure capturing it
    // does (TakesOverMovedCapture). Stored without one, the value was released by both
    // (GRC_NO_CLOSUREHELDOWNERRETAIN).
    private static bool IsHeldByCountedClosure(OwnershipInfo owner)
        => owner is { RuntimeManaged: true, CapturedByClosure: true, ReleaseKind: ResourceReleaseKind.Moved, IsResource: false, IsResourceBearing: false }
            && EscapingClosureOwnsCapturesEnabled
            && RuleSwitches.CLOSUREHELDOWNERRETAIN;

    // The runtime-managed owners an aggregate literal borrows a child of: a read of such an
    // owner, whole or by field, or a read of a binding that borrows one, at any depth of the
    // literal's tuple, record, constructor, and list children.
    private List<OwnershipInfo>? CollectBorrowedRuntimeOwners(Expr value)
    {
        List<OwnershipInfo>? owners = null;
        CollectBorrowedRuntimeOwnersInto(value, ref owners);
        return owners;
    }

    private void CollectBorrowedRuntimeOwnersInto(Expr expression, ref List<OwnershipInfo>? owners)
    {
        switch (expression)
        {
            case Expr.TupleLit tuple:
                foreach (Expr element in tuple.Elements)
                {
                    CollectBorrowedRuntimeOwnersInto(element, ref owners);
                }

                break;
            case Expr.RecordLit record:
                foreach ((string _, Expr fieldValue) in record.Fields)
                {
                    CollectBorrowedRuntimeOwnersInto(fieldValue, ref owners);
                }

                break;
            case Expr.ListLit list:
                foreach (Expr element in list.Elements)
                {
                    CollectBorrowedRuntimeOwnersInto(element, ref owners);
                }

                break;
            case Expr.Cons cons:
                CollectBorrowedRuntimeOwnersInto(cons.Head, ref owners);
                CollectBorrowedRuntimeOwnersInto(cons.Tail, ref owners);
                break;
            case Expr.Var or Expr.QualifiedVar:
                CollectBorrowedRuntimeOwnersOfRead(expression, ref owners);
                break;
            case Expr.Call when ThroughTextReadAsBytes(expression) is Expr.Var text:
                CollectBorrowedRuntimeOwnersOfRead(text, ref owners);
                break;
            default:
                if (TryDescribeConstructorExpression(expression, out _, out List<Expr>? arguments, out _)
                    && arguments is not null)
                {
                    foreach (Expr argument in arguments)
                    {
                        CollectBorrowedRuntimeOwnersInto(argument, ref owners);
                    }
                }

                break;
        }
    }

    // A read of a live owner, whole or by field: a runtime-managed owner is borrowed itself, and
    // an arena binding lends the owners it borrows.
    private void CollectBorrowedRuntimeOwnersOfRead(Expr expression, ref List<OwnershipInfo>? owners)
    {
        string? ownerName = expression switch
        {
            Expr.Var variable => variable.Name,
            Expr.QualifiedVar qualified
                when !TryGetTraitMethod(qualified, out _, out _)
                    && !_capabilitySymbols.ContainsKey(qualified.Module)
                => qualified.Module,
            _ => null,
        };
        if (ownerName is null
            || Lookup(ownerName) is not (Binding.Local or Binding.Scheme)
            || LookupOwnedValue(ownerName) is not { IsDropped: false } owner)
        {
            return;
        }

        if (owner is { RuntimeManaged: true, PerceusPatternOwner: false })
        {
            (owners ??= []).Add(owner);
        }
        else if (owner.BorrowedRuntimeOwners is { Count: > 0 } borrowed)
        {
            (owners ??= []).AddRange(borrowed);
        }
    }

    // A transferred read of an arena binding that borrows runtime-managed owners retains each
    // owner still live in this frame: the aggregate carries their children out of the scopes
    // that release them, as the literal's own transfer would have retained them. A binding
    // already copied onto the reference-counted heap before it is stored (a reference-counted
    // tuple normalizes an arena element) holds its own reference to every child it shares, so
    // nothing is retained for it: an owner reference taken there has no release anywhere. The
    // owner's graph is shared with the copy either way, so its release no longer assumes it
    // is unique.
    private void RetainBorrowedRuntimeOwnersOfAlias(Expr argument, int storedTemp, bool keepOwned = false, TypeRef? callResultType = null)
    {
        if (AliasOrItsFieldRead(argument, storedTemp) is not { } variable
            || LookupOwnedValue(variable.Name) is not
            { RuntimeManaged: false, IsDropped: false, BorrowedRuntimeOwners: { Count: > 0 } borrowed })
        {
            return;
        }

        bool storesOwnedCopy = IsOwnedRuntimeManagedTemp(storedTemp);
        foreach (OwnershipInfo owner in borrowed)
        {
            if (owner.IsDropped || !owner.RuntimeManaged || owner.FrameDepth != _lambdaDepth)
            {
                continue;
            }

            owner.RuntimeDeepUnique = false;
            if (storesOwnedCopy)
            {
                continue;
            }

            int ownerTemp = NewTemp();
            Emit(new IrInst.LoadLocal(ownerTemp, owner.Slot));
            int duplicatedTemp;
            if (owner.Type is not null && MayUseEmptyListRepresentation(Prune(owner.Type)))
            {
                duplicatedTemp = EmitRuntimeManagedNullableDup(ownerTemp);
            }
            else
            {
                duplicatedTemp = NewTemp();
                Emit(new IrInst.RcDup(duplicatedTemp, ownerTemp, RuntimeManaged: true));
                MarkRuntimeManagedTemp(duplicatedTemp);
            }

            if (keepOwned)
            {
                KeepAliasOwnerRetainOwned(ownerTemp, duplicatedTemp, owner.Type, storedTemp, variable.Name, callResultType);
            }
        }
    }

    // The reference an escaping arena alias took of an owner it borrows: the arena aggregate never
    // releases it, and a result normalized onto the reference-counted heap retains the owner's value
    // again. It is recorded for the call it is an argument of, or goes to an owned slot released
    // once the function's result holds references of its own. The slot remembers the alias it keeps
    // the owner alive for: a result reaching the alias reaches the slot.
    private void KeepAliasOwnerRetainOwned(int ownerTemp, int retainedTemp, TypeRef? ownerType, int aliasTemp, string aliasName, TypeRef? callResultType)
    {
        if (!GeneralRcEnabled
            || !RuleSwitches.ALIASOWNERSLOT
            || ownerType is null
            || CanArenaReset(Prune(ownerType))
            || ContainsUnresolvedLayoutType(Prune(ownerType), [])
            || _inst.Count == 0
            || _inst[^1] is not IrInst.RcDup { RuntimeManaged: true } retain
            || retain.Target != retainedTemp
            || RecordCallArgumentArenaRetain(ownerTemp, retainedTemp, ownerType)
            || KeepsReferenceOfNonRegularLoopAccumulator(retainedTemp, Prune(ownerType), aliasTemp))
        {
            return;
        }

        int ownedSlot = NewLocal();
        bool keepsEveryRound = KeepsAliasOwnerOfEveryRound(aliasName, ownerType, callResultType);
        int predecessorSlot = AliasOwnerPredecessorEnabled ? SaveGeneralRcOwnedPredecessor(ownedSlot, ownerType, replacedFieldType: keepsEveryRound ? ownerType : null) : -1;
        Emit(new IrInst.StoreLocal(ownedSlot, retainedTemp));
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(ownerType));
        if (AliasOwnerReachRuleEnabled)
        {
            owned = owned with { AliasTemp = aliasTemp };
            _generalRcOwnedSlots[^1] = owned;
            _ = _aliasOwnerSlots.Add((_inst, ownedSlot));
        }

        RegisterGeneralRcOwnedPredecessor(predecessorSlot, Prune(ownerType), owned.Binders, ownedSlot);
        NoteAliasOwnerPredecessor(predecessorSlot, aliasName);
        if (keepsEveryRound && predecessorSlot >= 0)
        {
            _ = _replacedCellFieldSlots.Add((_inst, ownedSlot));
            _ = _replacedCellFieldSlots.Add((_inst, predecessorSlot));
        }
        else
        {
            NotePendingCellAliasOwner(owned);
            if ((_tcoCtx ?? _generalRcBackEdgeLoop) is null && LookupOwnedValue(aliasName)?.Type is { } aliasType)
            {
                NoteViewedOwnerOfArenaHolder(ownedSlot, aliasType);
            }
        }
    }

    // Inside a loop the alias owner's slot is stored once per iteration: the reference an earlier
    // iteration's alias kept moves to a predecessor slot, which the back edge releases once no
    // successor can reach it, instead of being overwritten unreleased.
    private static bool AliasOwnerPredecessorEnabled
        => RuleSwitches.ALIASOWNERPREDECESSOR;

    // A reference-counted value the lowering produced or took a reference to, rather than a
    // borrowed read of a slot someone else releases.
    private bool IsOwnedRuntimeManagedTemp(int temp)
        => _tempOwnershipFacts.TryGetValue(temp, out LoweredTempOwnershipFact? fact)
            && fact.Representation == LoweredTempRepresentation.RuntimeRc
            && fact.Ownership is LoweredTempOwnershipKind.NewlyProduced or LoweredTempOwnershipKind.Transferred;

    /// <summary>
    /// Retains a child that an aggregate stores and will own or carry out of the scopes that own it:
    /// first as a transferred runtime-managed owned binding, otherwise as a runtime-managed loop
    /// parameter, which is not an ownership-scope entry (the loop's back edge and exit release it) and
    /// so never enters <see cref="DuplicateRuntimeManagedOwnedValueForTransfer"/>.
    /// An element is strictly held by a tuple or as a list's head; a cell's tail is a list itself.
    /// </summary>
    private int RetainRuntimeManagedAggregateChild(Expr element, int elementTemp, TypeRef elementType, bool strictlyHeld = false, bool inCountedTuple = false)
    {
        int retainedTemp = DuplicateRuntimeManagedOwnedValueForTransfer(element, elementTemp, elementType);
        return retainedTemp != elementTemp
            ? retainedTemp
            : DuplicateRuntimeManagedTcoParameterForAggregate(element, elementTemp, elementType, strictlyHeld, inCountedTuple);
    }

    /// <summary>
    /// A loop-parameter child retained into an aggregate before the parameter's final placement is
    /// known: the marker is upgraded to a runtime-managed duplicate at TCO finalization when the
    /// parameter's placement is runtime-RC, and stays an erased copy otherwise.
    /// </summary>
    private readonly record struct TcoParameterAggregateRetain(TcoContext Tco, int DupTemp, int Slot, TypeRef Type);

    private readonly List<TcoParameterAggregateRetain> _tcoParameterAggregateRetains = [];

    /// <summary>
    /// The loop parameter a stored aggregate child reads: the parameter itself (<c>s</c>), or a
    /// field read out of it (<c>pair.current</c>, a qualified name whose module part is the
    /// parameter's own binding rather than a module, a trait, or a capability). A field read is a
    /// borrow of a child the parameter owns, so only a heap-typed field counts.
    /// </summary>
    private Binding.Local? TryResolveTcoParameterRead(Expr element, TypeRef elementType, out bool isFieldRead, bool throughLetChain = false)
    {
        isFieldRead = false;
        if (_tcoCtx is not { } tco)
        {
            return null;
        }

        string? ownerName = element switch
        {
            Expr.Var variable => variable.Name,
            Expr.QualifiedVar qualified
                when !CanArenaReset(Prune(elementType))
                    && !TryGetTraitMethod(qualified, out _, out _)
                    && !_capabilitySymbols.ContainsKey(qualified.Module)
                => qualified.Module,
            _ => throughLetChain ? VariableBehindLetChain(element) : null,
        };
        if (ownerName is null
            || Lookup(ownerName) is not Binding.Local local
            || !tco.ParamSlots.Contains(local.Slot)
            || LookupOwnedValue(ownerName) is { PerceusPatternOwner: true })
        {
            return null;
        }

        isFieldRead = element is Expr.QualifiedVar;
        return local;
    }

    // A loop parameter's placement (arena or runtime-RC) is decided after its body is lowered, so
    // the retain is an RcDup marker recorded for FinalizeTcoParameterAggregateRetains. Never for a
    // parameter read inside its own successor at a tail self-call: the back edge moves the old
    // parameter's reference into the successor it builds there, so a retain would leave one
    // reference per iteration unreleased. A parameter read into a sibling parameter's successor
    // is a second reference the aggregate keeps: the back edge releases the parameter's own once
    // its argument rebuilds the value, and the aggregate would otherwise hold a freed value. A
    // field read out of the parameter is retained wherever it is stored, its own successor
    // included: the back edge copies the successor's children and releases the dying successor's
    // references to them, and then releases the old parameter's own children through its
    // structural walk, so a borrowed child would be freed twice.
    private int DuplicateRuntimeManagedTcoParameterForAggregate(Expr element, int elementTemp, TypeRef elementType, bool strictlyHeld, bool inCountedTuple)
    {
        bool isFieldRead = false;
        if ((RenamedClosureLoopParameter(element, elementType) ?? TryResolveTcoParameterRead(element, elementType, out isFieldRead, throughLetChain: true)) is not { } local
            || !isFieldRead && _loweringTcoBackEdgeArguments && local.Slot == _loweringTcoBackEdgeArgumentSlot
                && !HoldsOwnParameterOutsideSuccessor(elementType, strictlyHeld)
                && !(inCountedTuple && OwnParameterInCountedTupleRuleEnabled)
            || IsParameterReadNormalizationCopy(elementTemp))
        {
            return elementTemp;
        }

        return DuplicateTcoParameterReadForAggregate(local, elementTemp, elementType);
    }

    // `loop(i + 1)(use((st, i)))`: the pair is built for a call inside `st`'s successor and is no part
    // of the successor, whether the call is made or its body written out in its place. The back edge
    // moves nothing into the pair and releases the old `st` itself, and whoever releases the pair
    // releases its parts: without a reference of its own the text was released twice. An aggregate
    // holding a value is part of a value of the same type only when that type is recursive; for
    // such a type the aggregate must be a call's argument (GRC_NO_OWNPARAMETERINNESTEDAGGREGATE).
    private bool HoldsOwnParameterOutsideSuccessor(TypeRef elementType, bool strictlyHeld)
        => RuleSwitches.OWNPARAMETERINNESTEDAGGREGATE
            && (InArgumentOfCallInsideLoop
                || strictlyHeld && !MayHoldValueOfItself(elementType, new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance)));

    // `type P = Z(Str) | P((Str, P))`, `loop(i - 1)(P((t, s)))`: a counted tuple holding the loop's own
    // parameter is never the successor, whose type no tuple of it can be, but a part of the cell
    // that is. The cell is built in the arena, and its copy at the back edge takes a reference to the
    // tuple while the round releases its own, so the tuple releases `s` some day although the back
    // edge has released the parameter: it takes a reference (GRC_NO_OWNPARAMETERINCOUNTEDTUPLE).
    private static bool OwnParameterInCountedTupleRuleEnabled
        => RuleSwitches.OWNPARAMETERINCOUNTEDTUPLE;

    // Whether a named type is met twice among the types a value of the type is made of. Answers true
    // for a type merely used twice as well.
    private bool MayHoldValueOfItself(TypeRef type, HashSet<TypeSymbol> met)
        => Prune(type) switch
        {
            TypeRef.TList list => MayHoldValueOfItself(list.Element, met),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => MayHoldValueOfItself(element, met)),
            TypeRef.TNamedType named => !met.Add(named.Symbol)
                || named.Symbol.Constructors.Any(constructor => Enumerable.Range(0, constructor.Arity)
                    .Any(index => MayHoldValueOfItself(InstantiateConstructorParameterType(constructor, index, named), met))),
            TypeRef.TVar => true,
            _ => false,
        };

    private static bool NormalizedParameterCopyKeptRuleEnabled
        => RuleSwitches.NORMALIZEDPARAMETERCOPYKEPT;

    // A parameter read the aggregate's field normalization copied onto the reference-counted heap:
    // the value is the copy instruction's own result, which no slot or parameter holds, so the
    // aggregate storing it owns its only reference and a retain would leave one no one releases (a
    // loop returning `(acc, rest)` leaked its token). A borrowed read of the parameter, an alias of
    // the copy, or a copy deferred until the parameter's type resolves (it may become a borrow of a
    // parameter left in the arena) is not that copy and keeps its retain.
    private bool IsParameterReadNormalizationCopy(int elementTemp)
    {
        if (IsNormalizedClosureHead(elementTemp))
        {
            return true;
        }

        if (!NormalizedParameterCopyKeptRuleEnabled || !IsNewlyProducedRcTemp(elementTemp))
        {
            return false;
        }

        for (int i = _inst.Count - 1; i >= 0; i--)
        {
            switch (_inst[i])
            {
                case IrInst.CopyOutArena { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization, DeferredElementType: null } copy when copy.DestTemp == elementTemp:
                    return true;
                case IrInst.CopyOutList { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization } copy when copy.DestTemp == elementTemp:
                    return true;
                case IrInst instruction when StateMachineTransform.GetDefinedTemps(instruction).Contains(elementTemp):
                    return false;
            }
        }

        return false;
    }

    // The retain itself: a real runtime retain once the parameter's placement is known to be
    // runtime RC, otherwise an RcDup marker FinalizeTcoParameterAggregateRetains resolves.
    private int DuplicateTcoParameterReadForAggregate(Binding.Local local, int elementTemp, TypeRef elementType)
    {
        TcoContext tco = _tcoCtx!;

        int duplicatedTemp = NewTemp();
        if (IsRuntimeManagedTcoParamSlot(local))
        {
            Emit(new IrInst.RcDup(
                duplicatedTemp,
                elementTemp,
                RuntimeManaged: true,
                MayBeEmpty: MayUseEmptyListRepresentation(Prune(elementType))));
            MarkRuntimeManagedTemp(duplicatedTemp);
            return duplicatedTemp;
        }

        Emit(new IrInst.RcDup(duplicatedTemp, elementTemp));
        _tcoParameterAggregateRetains.Add(new TcoParameterAggregateRetain(tco, duplicatedTemp, local.Slot, elementType));
        return duplicatedTemp;
    }

    // An unchanged field of a record update whose target is the loop's own parameter is a field
    // read out of that parameter stored into the rebuilt cell, and is retained like one: the
    // back edge copies the successor's children and releases the successor's references to
    // them, then releases the old parameter's own children, so a borrowed field would be freed
    // twice. An update handed to a call instead is an arena aggregate built as a call argument: its
    // retains are released after the call once the call's result holds its own references.
    private int RetainUnchangedRecordUpdateField(Binding.Local? targetParameter, int loadedTemp, TypeRef fieldType, TypeRef recordType)
    {
        if (targetParameter is null || CanArenaReset(Prune(fieldType)))
        {
            return loadedTemp;
        }

        int retainedTemp = DuplicateTcoParameterReadForAggregate(targetParameter, loadedTemp, fieldType);
        bool collected = RecordCallArgumentArenaRetain(loadedTemp, retainedTemp, fieldType, targetParameter.Slot);
        collected = collected || KeepCallCellUpdateFieldRetain(loadedTemp, retainedTemp, fieldType, recordType);
        KeepLoopResultUpdateFieldDuplicateOwned(loadedTemp, retainedTemp, fieldType);
        KeepIterationUpdateFieldDuplicateOwned(loadedTemp, retainedTemp, fieldType, collected);
        return retainedTemp;
    }

    private static bool IterationUpdateFieldDuplicateRuleEnabled =>
        RuleSwitches.ITERATIONUPDATEFIELDDUP;

    // An unchanged field of a loop parameter retained into an arena record that a record update
    // builds inside the loop's body but not as the loop's result, its successor or a constructor's
    // field: a value let-bound or handed to a call whose result cannot reach it (`let member = state
    // with sites = [] in step(member)`). The arena record is dead once the iteration ends and
    // releases nothing, and no release after a call took the retain, so it goes to an owned slot
    // released at the back edge and at the exit, behind every copy that normalizes what the
    // iteration keeps.
    private void KeepIterationUpdateFieldDuplicateOwned(int loadedTemp, int retainedTemp, TypeRef fieldType, bool collected)
    {
        if (retainedTemp == loadedTemp
            || collected
            || !IterationUpdateFieldDuplicateRuleEnabled
            || !GeneralRcEnabled
            || _tcoCtx is not { InTailPosition: false }
            || _backEdgeArgumentPosition is not null
            || _tcoArgumentDestination is not null
            || _constructorFieldArgument is not null
            || DefinitionOf(retainedTemp) is not IrInst.RcDup dup
            || !dup.RuntimeManaged && !IsPendingTcoParameterAggregateRetain(retainedTemp)
            || ContainsUnresolvedLayoutType(Prune(fieldType), []))
        {
            return;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, retainedTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(fieldType));
        if (!dup.RuntimeManaged)
        {
            _markerIterationUpdateFieldOwners.Add((TempNoteScopeKey, retainedTemp, ownedSlot));
        }
    }

    private static bool MarkerIterationUpdateFieldRuleEnabled =>
        RuleSwitches.MARKERITERATIONUPDATEFIELD;

    // Owned slots holding a retain that is still an RcDup marker of a loop parameter whose
    // placement is not known yet: FinalizeTcoParameterAggregateRetains erases the slot's store when
    // the parameter stays in the arena, so the slot stays empty and its release is skipped.
    private readonly List<(object Function, int DupTemp, int OwnedSlot)> _markerIterationUpdateFieldOwners = [];

    private bool IsPendingTcoParameterAggregateRetain(int dupTemp)
        => MarkerIterationUpdateFieldRuleEnabled
            && _tcoParameterAggregateRetains.Exists(retain => retain.DupTemp == dupTemp && ReferenceEquals(retain.Tco, _tcoCtx));

    // The marker stayed an erased copy: the owned slot it was stored into keeps no reference, so
    // its store becomes a dead constant and the slot stays empty.
    private void EraseMarkerIterationUpdateFieldOwner(int dupTemp)
    {
        int ownerIndex = _markerIterationUpdateFieldOwners.FindIndex(owner => owner.DupTemp == dupTemp && ReferenceEquals(owner.Function, TempNoteScopeKey));
        if (ownerIndex < 0)
        {
            return;
        }

        int ownedSlot = _markerIterationUpdateFieldOwners[ownerIndex].OwnedSlot;
        _markerIterationUpdateFieldOwners.RemoveAt(ownerIndex);
        for (int instIndex = 0; instIndex < _inst.Count; instIndex++)
        {
            if (_inst[instIndex] is IrInst.StoreLocal store && store.Slot == ownedSlot && store.Source == dupTemp)
            {
                _inst[instIndex] = new IrInst.LoadConstInt(NewTemp(), 0);
                return;
            }
        }
    }

    // An unchanged field of a loop parameter retained into the arena record a record update builds as
    // a loop function's result (`fn with calls = target :: fn.calls` in a function whose other arm
    // loops): the return copies the record onto the reference-counted heap, which retains the field
    // itself, and the arena record releases nothing. The retain goes to an owned slot, released once
    // the function's result holds references of its own.
    private void KeepLoopResultUpdateFieldDuplicateOwned(int loadedTemp, int retainedTemp, TypeRef fieldType)
    {
        if (retainedTemp == loadedTemp
            || !GeneralRcEnabled
            || !RuleSwitches.LOOPRESULTUPDATEFIELDDUP
            || _tcoCtx?.InTailPosition != true
            || ContainsUnresolvedLayoutType(Prune(fieldType), []))
        {
            return;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, retainedTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(fieldType));
    }

    // A returned arena constructor never walks its retained parameter fields. Track the
    // concrete retain just like a result record-update field, so result normalization
    // establishes independent ownership before the temporary field reference is released.
    private bool KeepLoopResultConstructorFieldRetainOwned(int retainedTemp, TypeRef fieldType)
    {
        if (!GeneralRcEnabled
            || !RuleSwitches.LOOPRESULTCTORFIELDRETAIN
            || _tcoCtx?.InTailPosition != true
            || _backEdgeArgumentPosition is not null
            || _tcoArgumentDestination is not null
            || ContainsUnresolvedLayoutType(Prune(fieldType), []))
        {
            return false;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, retainedTemp));
        NoteLoopResultFieldHandOverSlot(RegisterGeneralRcOwnedSlot(ownedSlot, Prune(fieldType)));
        return true;
    }

    /// <summary>
    /// A loop-parameter child of unresolved layout retained into an arena aggregate: the parameter's
    /// type is only known once its body is lowered, so the arena copy that
    /// <see cref="DemoteElementsBesideAbstractSibling"/> makes of a resolved reference-counted element
    /// waits for TCO finalization, where it replaces the retain once the retain is a real one.
    /// </summary>
    private readonly record struct PendingArenaParameterCopy(TcoContext Tco, int DupTemp, int SourceTemp, TypeRef Type, bool PatternPart = false, bool NeedsCompleteCopy = false);

    private readonly List<PendingArenaParameterCopy> _pendingArenaParameterCopies = [];

    // An arena aggregate never releases what it holds, so a retain of a loop parameter it stores
    // (taken for the exit or back edge that releases the parameter) would never be balanced.
    private void DeferArenaCopyOfUnresolvedParameter(Expr element, int elementTemp, int retainedTemp, TypeRef elementType)
    {
        if (retainedTemp == elementTemp
            || !GeneralRcEnabled
            || !RuleSwitches.ARENAPARAMCOPY
            || _tcoCtx is not { } tco
            || !ContainsUnresolvedLayoutType(Prune(elementType), [])
            || _inst.Count == 0
            || _inst[^1] is not IrInst.RcDup retain
            || retain.Target != retainedTemp
            || TryResolveTcoParameterRead(element, elementType, out bool isFieldRead) is null
            || isFieldRead)
        {
            return;
        }

        _pendingArenaParameterCopies.Add(new PendingArenaParameterCopy(tco, retainedTemp, retain.SourceTemp, elementType));
    }

    // An arena cell that is the loop's result, holding a parameter whose placement is still pending:
    // the exit releases a parameter that ends up on the reference-counted heap, and the arena cell
    // never releases the retain it took, so the reference outlives the program. The retain becomes
    // an arena copy at finalization instead.
    private void DeferArenaCopyOfPendingLoopResultParameter(Expr element, TypeRef elementType, int sourceTemp, int retainedTemp)
    {
        if (!GeneralRcEnabled
            || !RuleSwitches.PENDINGLOOPRESULTPARAMCOPY
            || _tcoCtx is not { InTailPosition: true } tco
            || _backEdgeArgumentPosition is not null
            || _tcoArgumentDestination is not null
            || TryResolveTcoParameterRead(element, elementType, out bool isFieldRead) is null
            || isFieldRead)
        {
            return;
        }

        _pendingArenaParameterCopies.Add(new PendingArenaParameterCopy(tco, retainedTemp, sourceTemp, elementType));
    }

    // The retain becomes an arena copy of the parameter once the parameter is placed on the
    // reference-counted heap and its type allows the copy; a parameter left in the arena keeps the
    // erased marker.
    private void FinalizeArenaParameterCopies(TcoContext? tco)
    {
        for (int index = _pendingArenaParameterCopies.Count - 1; index >= 0; index--)
        {
            PendingArenaParameterCopy pending = _pendingArenaParameterCopies[index];
            if (tco is null || !ReferenceEquals(pending.Tco, tco))
            {
                continue;
            }

            _pendingArenaParameterCopies.RemoveAt(index);
            TypeRef type = Prune(pending.Type);
            int instIndex = _inst.FindIndex(instruction => instruction is IrInst.RcDup { RuntimeManaged: true } duplicate
                && duplicate.Target == pending.DupTemp);
            if (instIndex < 0
                || IsPatternPartDuplicateUsedElsewhere(pending)
                || (pending.NeedsCompleteCopy && !DeepCopyIsComplete(type))
                || CanArenaReset(type)
                || type is TypeRef.TFun
                || ContainsUnresolvedLayoutType(type, [])
                || !IsGeneralRcAdmissible(type))
            {
                continue;
            }

            ReplaceRetainWithArenaCopy(instIndex, pending, type);
        }
    }

    // The arena copies are settled once the function's result is: a contract result copied out of
    // the arena withdraws the retains its cells were built with, and a withdrawn retain needs no
    // copy.
    private int FinishLoopFunctionResult(string label, int bodyTemp, TypeRef bodyType, bool closesProducerChain, TcoContext? loopTco)
    {
        ForgetCountedResultOfMixedClosureLoop(loopTco, bodyTemp, bodyType);
        int resultTemp = FinishGeneralRcFunctionResult(label, bodyTemp, bodyType, closesProducerChain, loopTco);
        DeferArenaCopiesOfCellsReachedThroughLet(bodyTemp, resultTemp, bodyType, loopTco);
        FinalizeArenaParameterCopies(loopTco);
        NoteRetainedResultFunction(label, resultTemp, loopTco is not null);
        return resultTemp;
    }

    private void ReplaceRetainWithArenaCopy(int instIndex, PendingArenaParameterCopy pending, TypeRef type)
    {
        List<IrInst> function = _inst;
        List<IrInst> buffer = [];
        _inst = buffer;
        try
        {
            int copiedTemp = EmitArenaCopyOfReferenceCounted(pending.SourceTemp, type, releasesSource: false);
            int copiedSlot = NewLocal();
            Emit(new IrInst.StoreLocal(copiedSlot, copiedTemp));
            Emit(new IrInst.LoadLocal(pending.DupTemp, copiedSlot));
        }
        finally
        {
            _inst = function;
        }

        _inst.RemoveAt(instIndex);
        _inst.InsertRange(instIndex, buffer);
        ShiftRecordedInstructionIndices(instIndex, buffer.Count - 1);
        _tempOwnershipFacts.Remove(pending.DupTemp);
    }

    private void FinalizeTcoParameterAggregateRetains(TcoContext? tco)
    {
        if (tco is null)
        {
            return;
        }

        for (int index = _tcoParameterAggregateRetains.Count - 1; index >= 0; index--)
        {
            TcoParameterAggregateRetain retain = _tcoParameterAggregateRetains[index];
            if (!ReferenceEquals(retain.Tco, tco))
            {
                continue;
            }

            _tcoParameterAggregateRetains.RemoveAt(index);
            if (!tco.IsRuntimeManagedSlot(retain.Slot))
            {
                EraseMarkerIterationUpdateFieldOwner(retain.DupTemp);
                continue;
            }

            for (int instIndex = 0; instIndex < _inst.Count; instIndex++)
            {
                if (_inst[instIndex] is IrInst.RcDup { RuntimeManaged: false } marker && marker.Target == retain.DupTemp)
                {
                    _inst[instIndex] = marker with
                    {
                        RuntimeManaged = true,
                        MayBeEmpty = MayUseEmptyListRepresentation(Prune(retain.Type)),
                    };
                    MarkRuntimeManagedTemp(retain.DupTemp);
                    break;
                }
            }
        }
    }

    /// <summary>
    /// An accessor call's result retained before its argument's own TCO-parameter placement (arena
    /// or runtime-RC) is known: the marker is upgraded to a runtime-managed RcDup at the same
    /// finalization point as TcoParameterAggregateRetain when the parameter is admitted to
    /// runtime-RC, and stays an erased identity copy otherwise (mirroring the OLD copy-based
    /// behavior would have produced, since the argument turned out to be arena all along).
    /// </summary>
    private readonly record struct PendingAccessorResultRetain(TcoContext Tco, int DupTemp, int Slot);

    private readonly List<PendingAccessorResultRetain> _pendingAccessorResultRetains = [];

    private void FinalizeAccessorResultRetains(TcoContext? tco)
    {
        if (tco is null)
        {
            return;
        }

        for (int index = _pendingAccessorResultRetains.Count - 1; index >= 0; index--)
        {
            PendingAccessorResultRetain retain = _pendingAccessorResultRetains[index];
            if (!ReferenceEquals(retain.Tco, tco))
            {
                continue;
            }

            _pendingAccessorResultRetains.RemoveAt(index);
            if (!tco.IsRuntimeManagedSlot(retain.Slot))
            {
                continue;
            }

            for (int instIndex = 0; instIndex < _inst.Count; instIndex++)
            {
                if (_inst[instIndex] is IrInst.RcDup { RuntimeManaged: false } marker && marker.Target == retain.DupTemp)
                {
                    _inst[instIndex] = marker with { RuntimeManaged = true };
                    MarkRuntimeManagedTemp(retain.DupTemp);
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Resolves an ownership alias chain to the original owner name.
    /// If the name is not an alias, returns itself.
    /// </summary>
    private string ResolveOwnershipAlias(string name)
    {
        while (_ownershipAliases.TryGetValue(name, out var target))
        {
            name = target;
        }

        return name;
    }

    /// <summary>
    /// Registers an owned binding in the current ownership scope.
    /// Called when a let binding or pattern binding creates an owned-type variable.
    /// </summary>
    private void TrackOwnedValue(
        string name,
        int slot,
        string typeName,
        bool isResource,
        TextSpan? definitionSpan,
        TypeRef? type = null,
        bool runtimeManaged = false,
        ConstructorSymbol? runtimeConstructor = null,
        bool runtimeDeepUnique = false,
        IReadOnlySet<int>? excludedDropFieldIndices = null,
        bool perceusPatternOwner = false,
        int perceusRootParameterSlot = -1,
        int excludedDropFieldsTransferFlagSlot = -1)
    {
        if (_ownershipScopes.Count > 0)
        {
            // A direct resource is not also "resource-bearing"; only aggregates that nest a resource
            // need the recursive walk at drop time.
            bool isResourceBearing = !isResource && type is not null && IsResourceBearing(type);
            var info = new OwnershipInfo(
                slot,
                typeName,
                isResource,
                definitionSpan,
                type is null ? null : Prune(type),
                isResourceBearing,
                runtimeManaged,
                runtimeConstructor,
                runtimeDeepUnique,
                excludedDropFieldIndices,
                perceusPatternOwner,
                perceusRootParameterSlot,
                _lambdaDepth)
            {
                ExcludedDropFieldsTransferFlagSlot = excludedDropFieldsTransferFlagSlot,
            };
            Dictionary<string, OwnershipInfo> scope = _ownershipScopes.Peek();
            if (scope.TryGetValue(name, out OwnershipInfo? previous))
            {
                RemoveOwnedValueFromIndex(name, previous);
            }

            scope[name] = info;
            AddOwnedValueToIndex(name, info);
            // A binding with an owner of its own is that owner, whatever the name aliased before.
            if (!perceusPatternOwner)
            {
                SetScopedOwnershipAlias(name, null);
            }
        }
    }

    private void AddOwnedValueToIndex(string name, OwnershipInfo info)
    {
        if (!_ownedValuesByName.TryGetValue(name, out List<OwnershipInfo>? values))
        {
            values = [];
            _ownedValuesByName.Add(name, values);
        }

        values.Add(info);
    }

    private void RemoveOwnedValueFromIndex(string name, OwnershipInfo info)
    {
        if (!_ownedValuesByName.TryGetValue(name, out List<OwnershipInfo>? values))
        {
            return;
        }

        for (int i = values.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(values[i], info))
            {
                values.RemoveAt(i);
                break;
            }
        }

        if (values.Count == 0)
        {
            _ownedValuesByName.Remove(name);
        }
    }

    /// <summary>
    /// Looks up an owned binding across all ownership scopes.
    /// Resolves ownership aliases so that accessing an alias (e.g. y when `let y = x`)
    /// returns the original owner's info.
    /// </summary>
    private OwnershipInfo? LookupOwnedValue(string name)
    {
        // A stable pattern owner deliberately supersedes the old parent-alias path. Check that exact
        // live identity before consulting the compatibility alias map, which is source-name keyed.
        if (_ownedValuesByName.TryGetValue(name, out List<OwnershipInfo>? directValues))
        {
            for (int i = directValues.Count - 1; i >= 0; i--)
            {
                if (directValues[i].PerceusPatternOwner)
                {
                    return IsOwnerOfAnotherBinding(name, directValues[i]) ? null : directValues[i];
                }
            }
        }

        var resolved = ResolveOwnershipAlias(name);
        if (_ownedValuesByName.TryGetValue(resolved, out List<OwnershipInfo>? resolvedValues)
            && resolvedValues.Count > 0
            && !(OwnerOfShadowingFrame(name, resolvedValues[^1]) && !IsPartOfCapturedValue(name, resolved))
            && !IsOwnerOfAnotherBinding(name, resolvedValues[^1])
            && !IsArenaCopiedCaptureView(resolvedValues[^1]))
        {
            return resolvedValues[^1];
        }

        return null;
    }

    // An enclosing function's owner of the same source name says nothing about a local of the
    // function being lowered (a binder or parameter shadowing it), whose slot belongs to another
    // frame; a captured name still finds the owner of the value its environment holds.
    private bool OwnerOfShadowingFrame(string name, OwnershipInfo owner)
        => owner.FrameDepth != _lambdaDepth
            && RuleSwitches.FRAMEOWNERLOOKUP
            && Lookup(name) is Binding.Local or Binding.Scheme;

    // A binder that is a part of a captured value (`given (v) -> match pair with | (a, _) -> a`) is a
    // local itself, but the owner found for it is the captured value's, in the enclosing frame: taken
    // for unowned, the part was returned with no reference. The name the binder stands for has to be
    // a capture of the function being lowered. One that is not visible in it, or a local of its own,
    // leads to an owner whose slot belongs to another frame (GRC_NO_FRAMEOWNEROFRESOLVEDNAME).
    private bool IsPartOfCapturedValue(string name, string resolved)
        => RuleSwitches.FRAMEOWNEROFRESOLVEDNAME
            && !string.Equals(name, resolved, StringComparison.Ordinal)
            && Lookup(resolved) is Binding.Env or Binding.EnvScheme;

    /// <summary>
    /// Marks an owned value as dropped (explicitly closed / released).
    /// Resolves aliases so that closing an alias marks the original owner as dropped.
    /// Returns true if the operation succeeded (value was alive and is now marked dropped)
    /// or if the name is not a tracked owned value (no-op — safe to call on any binding).
    /// Returns false if the value was already dropped (double-drop detected).
    /// </summary>
    private bool TryMarkDropped(string name)
    {
        DisarmResourceKeeperOf(name);
        NoteCertainRelease(name, ResourceReleaseKind.Closed);
        var info = LookupOwnedValue(name); // already resolves aliases
        if (info is null)
        {
            ReleaseOwnersBehindChoice(name);
            return true; // not a tracked owned value — no action needed, returns true to indicate no error
        }

        if (info.IsDropped)
        {
            NoteLaterRelease(info);
            return false; // already dropped — double-drop
        }

        info.ReleaseKind = ResourceReleaseKind.Closed;
        return true;
    }

    /// <summary>
    /// If the scope's result is a closure that captures resources this scope owns, those resources
    /// escape with the closure. Mark them as already-handled so <see cref="EmitDropsForCurrentScope"/>
    /// does not close them here — closing a resource the escaping closure still references would be a
    /// use-after-close at scope exit — and attach a deterministic dropper (closure+24) that closes
    /// them when the closure itself dies.
    ///
    /// This handles the direct-result-closure case with deterministic close. Second-order escapes —
    /// a resource reached only through an aggregate holding a closure, or a chain of closures — are
    /// handled soundly (but without the deterministic dropper) by
    /// <see cref="EmitDropsForCurrentScope"/> via <c>OwnershipInfo.CapturedByClosure</c>: any
    /// closure-captured resource not recognised here has its close skipped and ownership transferred
    /// to the closure, so it is never closed underneath a value that still references it.
    /// </summary>
    private void SkipDropsForResourcesEscapingViaResult(int resultTemp)
    {
        if (resultTemp < 0
            || _ownershipScopes.Count == 0
            || !_closureResourceCaptures.TryGetValue((TempNoteScopeKey, resultTemp), out var captures))
        {
            return;
        }

        var scope = _ownershipScopes.Peek();
        var escaping = new List<(int EnvOffset, TypeRef Type)>();
        foreach (var (envOffset, name, type) in captures)
        {
            if (scope.TryGetValue(name, out var info) && info is { IsResource: true, IsDropped: false, KeeperName: null })
            {
                // The resource is owned by this exiting scope and captured by its escaping result
                // closure, so after this scope it is reachable only through the closure: move it in.
                info.ReleaseKind = ResourceReleaseKind.Moved;
                escaping.Add((envOffset, type));
            }
        }

        if (escaping.Count == 0)
        {
            return;
        }

        // Attach a dropper to the escaping closure that closes the moved resources when the closure
        // is itself cleaned up (CleanupResource "Function" invokes closure+24). This gives the escaped resource
        // a deterministic close at the closure's death rather than leaking it to program exit.
        string dropperLabel = SynthesizeClosureResourceDropper(escaping);
        int dropperCodeTemp = NewTemp();
        Emit(new IrInst.LoadFuncAddr(dropperCodeTemp, dropperLabel));
        Emit(new IrInst.StoreMemOffset(resultTemp, 24, dropperCodeTemp));
    }

    /// <summary>
    /// Emits drops for every alive resource or runtime-RC value in ownership scopes pushed since the
    /// TCO loop body started (those above <see cref="TcoContext.OwnershipDepthAtEntry"/>). Called at
    /// the tail-call back-edge so iteration-local resources are closed before the jump back, instead
    /// of leaking via the per-arm Drop that the jump turns into dead code. Resources moved into the
    /// next iteration (passed as a self-call argument) are marked dropped by the caller and skipped.
    /// Accumulators are loop parameters, not ownership-scope entries, so they are unaffected.
    /// </summary>
    private List<OwnershipInfo> CollectTcoBackEdgeOwnedDrops(TcoContext tco)
    {
        var drops = new List<OwnershipInfo>();
        if (tco.OwnershipDepthAtEntry < 0)
        {
            return drops;
        }

        int scopesAboveEntry = _ownershipScopes.Count - tco.OwnershipDepthAtEntry;
        int index = 0;
        foreach (var scope in _ownershipScopes) // top-to-bottom
        {
            if (index >= scopesAboveEntry)
            {
                break;
            }

            foreach (var (_, info) in scope)
            {
                EmitDropWhereStillOwned(info);

                // A coroutine loop's turn owners are released by their scope-end releases, which
                // lifetime placement moves in front of the back edge. The release of a value the
                // scope's result may view is not placed, nor is one that walks the value's parts:
                // those are the back edge's.
                if (tco.CoroutineLoopFollowsContract && IsReleasedAtScopeEndOfTurn(info))
                {
                    continue;
                }

                // Runtime-managed values must release before the jump because their lexical drop is
                // unreachable on this path. Resources and resource-bearing values retain the same
                // deterministic cleanup behavior.
                if ((info.RuntimeManaged
                        || info.IsResource
                        || info.IsResourceBearing
                        || IsFunctionOwnership(info)
                        || IsArenaCellRetainOwner(info)
                        || IsParkedArenaCellRetainOwner(info) && info.PendingArenaCellCaptures == 0 && info.ArenaCellCapturingClosures is { Count: > 0 })
                    && !info.IsDropped)
                {
                    drops.Add(info);
                    info.ReleaseKind = ResourceReleaseKind.AutoDropped;
                }
            }

            index++;
        }

        return drops;
    }

    /// <summary>
    /// Emits the drop for a single owned value: a type-directed recursive walk closing nested
    /// resources for a resource-bearing aggregate (Result(_, FileHandle), tuples/lists of resources,
    /// …), <see cref="IrInst.CleanupResource"/> for a direct resource or possibly-resource-owning
    /// closure, or <see cref="IrInst.RcDrop"/> for an ordinary heap value reclaimed by the arena.
    /// </summary>
    private void EmitOwnedValueDrop(OwnershipInfo info)
    {
        EmitArenaCellRetainReleases(info);
        int loadTemp = NewTemp();
        Emit(new IrInst.LoadLocal(loadTemp, info.Slot));
        if (info.PlacedPatternOwnerRelease is { } placedRelease)
        {
            Emit(placedRelease with { SourceTemp = loadTemp });
            return;
        }

        if (info.PerceusPatternOwner)
        {
            EmitPerceusOwnerDrop(info, loadTemp);
            return;
        }

        if (TryEmitRuntimeManagedTupleDrop(info, loadTemp))
        {
            ClearSlotOfReleasedTurnGraph(info);
            return;
        }

        if (info.RuntimeManaged
            && info.Type is not null
            && Prune(info.Type) is TypeRef.TList runtimeList)
        {
            if (info.RuntimeDeepUnique)
            {
                EmitRuntimeManagedUniqueListDrop(loadTemp, runtimeList.Element);
            }
            else
            {
                EmitRuntimeManagedListDrop(loadTemp, runtimeList.Element);
            }
        }
        else if (info.RuntimeManaged
            && info.Type is not null
            && Prune(info.Type) is TypeRef.TNamedType runtimeAdt
            && HasRuntimeManagedChildFields(runtimeAdt))
        {
            // Keep this recursive program together at lexical scope for now. The ordinary precise
            // placement pass moves one RcDrop anchor, not a guarded tree of child drops.
            if (info.RuntimeConstructor is { } constructor)
            {
                EmitOwnedConstructorDrop(info, loadTemp, runtimeAdt, constructor);
            }
            else
            {
                EmitRuntimeManagedAdtDrop(loadTemp, runtimeAdt);
            }
        }
        else
        {
            EmitSimpleOwnedValueDrop(info, loadTemp);
        }

        ClearSlotOfReleasedTurnGraph(info);
    }

    // A Perceus-pattern owner releases its slot beside the cell it was placed in: one placeable
    // RcDrop, which the pattern-owner promotion enriches with the type's structural dropper label
    // when the release reaches past the cell's own allocation.
    private void EmitPerceusOwnerDrop(OwnershipInfo info, int loadTemp)
    {
        string typeName = info.Type is null
            ? info.TypeName
            : GetOwnedTypeName(Prune(info.Type)) ?? info.TypeName;
        Emit(new IrInst.RcDrop(loadTemp, typeName, info.Slot));
    }

    private void EmitOwnedConstructorDrop(OwnershipInfo info, int valueTemp, TypeRef.TNamedType type, ConstructorSymbol constructor)
    {
        if (info.ExcludedDropFieldsTransferFlagSlot < 0)
        {
            EmitKnownConstructorRuntimeManagedAdtDrop(valueTemp, type, constructor, info.RuntimeDeepUnique, info.ExcludedDropFieldIndices);
            return;
        }

        int transferredTemp = NewTemp();
        Emit(new IrInst.LoadLocal(transferredTemp, info.ExcludedDropFieldsTransferFlagSlot));
        string retainedLabel = NewLabel("rc_match_fields_retained");
        string doneLabel = NewLabel("rc_match_wrapper_released");
        Emit(new IrInst.JumpIfFalse(transferredTemp, retainedLabel));
        EmitKnownConstructorRuntimeManagedAdtDrop(valueTemp, type, constructor, info.RuntimeDeepUnique, info.ExcludedDropFieldIndices);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(retainedLabel));
        EmitRuntimeManagedAdtDrop(valueTemp, type);
        Emit(new IrInst.Label(doneLabel));
    }

    private void EmitSimpleOwnedValueDrop(OwnershipInfo info, int loadTemp)
    {
        if (info.IsResourceBearing && info.Type is not null)
        {
            EmitResourceBearingDrop(loadTemp, info.Type);
            // The recursive walk above handles deterministic cleanup of nested resources. The
            // aggregate cell also has an ordinary heap lifetime, represented separately so later
            // RC insertion can reclaim the container without conflating it with resource closing.
            Emit(new IrInst.RcDrop(loadTemp, info.TypeName, info.Slot, info.RuntimeManaged));
        }
        else if (IsFunctionOwnership(info))
        {
            EmitFunctionDrop(loadTemp, info);
        }
        else if (info.IsResource)
        {
            // A kept resource is closed by its keeper, whose reference this scope releases beside it.
            if (info.KeeperName is null)
            {
                EmitResourceCleanup(loadTemp, info.TypeName);
            }
        }
        else if (info is { RuntimeManaged: true, Type: TypeRef.TResourceKeeper keeper })
        {
            EmitResourceKeeperDrop(loadTemp, keeper);
        }
        else
        {
            // A value the scope result may be viewing keeps its release exactly here, right after
            // the copy that materialized those views: -1 tells precise placement the marker is
            // already placed, so it is not moved back to the last read of the value itself.
            Emit(new IrInst.RcDrop(
                loadTemp,
                info.TypeName,
                info.ResultMayViewValue ? -1 : info.Slot,
                info.RuntimeManaged,
                MayBeEmpty: info.MayBeAbsent));
        }
    }

    private void EmitResourceCleanup(int temp, string typeName)
    {
        _externalResourceDestructors.TryGetValue(typeName, out IrExternalFunction? destructor);
        Emit(new IrInst.CleanupResource(temp, typeName, destructor));
    }

    private void EmitFunctionDrop(int loadTemp, OwnershipInfo info)
    {
        Emit(ClosureOwnerCleanup(loadTemp, info));
        if (info.RuntimeManaged)
        {
            // A pinned release stays here, as EmitSimpleOwnedValueDrop places one.
            Emit(new IrInst.RcDrop(loadTemp, info.TypeName, _ownersKeptAtBackEdge.Contains(info) ? -1 : info.Slot, RuntimeManaged: true));
        }
    }

    private bool IsFunctionOwnership(OwnershipInfo info) =>
        info.Type is not null && Prune(info.Type) is TypeRef.TFun;

    private bool TryEmitRuntimeManagedTupleDrop(OwnershipInfo info, int loadTemp)
    {
        if (!info.RuntimeManaged
            || info.Type is null
            || Prune(info.Type) is not TypeRef.TTuple tuple)
        {
            return false;
        }

        EmitRuntimeManagedTupleDrop(loadTemp, tuple);
        return true;
    }

    /// <summary>
    /// Iteratively releases a runtime-managed list spine. A unique cell releases its tail ownership
    /// and permits the walk to continue; a shared cell is decremented and retains the remaining tail.
    /// A unique cell releases an owned head before continuing through its tail. A shared cell keeps
    /// both head and tail ownership and is only decremented.
    /// </summary>
    private void EmitRuntimeManagedListDrop(int listTemp, TypeRef elementType)
    {
        if (!TryEmitWideDropCall(listTemp, new TypeRef.TList(elementType)))
        {
            EmitWrittenOutListDrop(listTemp, elementType);
        }
    }

    private void EmitWrittenOutListDrop(int listTemp, TypeRef elementType)
    {
        int currentSlot = NewLocal();
        Emit(new IrInst.StoreLocal(currentSlot, listTemp));
        string loopLabel = NewLabel("rcdrop_list");
        string sharedLabel = NewLabel("rcdrop_list_shared");
        string endLabel = NewLabel("rcdrop_list_end");

        Emit(new IrInst.Label(loopLabel));
        int currentTemp = NewTemp();
        Emit(new IrInst.LoadLocal(currentTemp, currentSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int nonEmptyTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(nonEmptyTemp, currentTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(nonEmptyTemp, endLabel));

        int uniqueTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(uniqueTemp, currentTemp));
        Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));
        EmitRuntimeManagedListHeadDrop(currentTemp, elementType);
        int tailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            tailTemp,
            currentTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
        Emit(new IrInst.RcDrop(currentTemp, "List", RuntimeManaged: true));
        Emit(new IrInst.StoreLocal(currentSlot, tailTemp));
        Emit(new IrInst.Jump(loopLabel));

        Emit(new IrInst.Label(sharedLabel));
        Emit(new IrInst.RcDrop(currentTemp, "List", RuntimeManaged: true));
        Emit(new IrInst.Jump(endLabel));
        Emit(new IrInst.Label(endLabel));
    }

    /// <summary>
    /// Releases a runtime-managed list spine while leaving every head reference untouched: the
    /// release for a consumed call argument whose destructured heads the callee's result may keep.
    /// Unique cells are freed exactly as <see cref="EmitRuntimeManagedListDrop"/> frees them; the
    /// heads' references now belong to the callee's result. A head the result did not actually keep
    /// retains one reference on this conservative path instead of being freed out from under the
    /// result.
    /// </summary>
    private void EmitRuntimeManagedListSpineDrop(int listTemp)
    {
        int currentSlot = NewLocal();
        Emit(new IrInst.StoreLocal(currentSlot, listTemp));
        string loopLabel = NewLabel("rcdrop_list_spine");
        string sharedLabel = NewLabel("rcdrop_list_spine_shared");
        string endLabel = NewLabel("rcdrop_list_spine_end");

        Emit(new IrInst.Label(loopLabel));
        int currentTemp = NewTemp();
        Emit(new IrInst.LoadLocal(currentTemp, currentSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int nonEmptyTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(nonEmptyTemp, currentTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(nonEmptyTemp, endLabel));

        int uniqueTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(uniqueTemp, currentTemp));
        Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));
        int tailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            tailTemp,
            currentTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
        Emit(new IrInst.RcDrop(currentTemp, "List", RuntimeManaged: true));
        Emit(new IrInst.StoreLocal(currentSlot, tailTemp));
        Emit(new IrInst.Jump(loopLabel));

        Emit(new IrInst.Label(sharedLabel));
        Emit(new IrInst.RcDrop(currentTemp, "List", RuntimeManaged: true));
        Emit(new IrInst.Jump(endLabel));
        Emit(new IrInst.Label(endLabel));
    }

    /// <summary>
    /// Releases a consumed call argument whose destructured parts the callee's result may keep:
    /// only references the caller still owns are dropped. A list releases its spine and leaves the
    /// heads to the result; any other aggregate gives up just its own header reference so children
    /// the result kept stay alive; unstructured RC values (Str/Bytes/BigInt) have no parts and
    /// release normally.
    /// </summary>
    private void EmitRuntimeManagedChildPreservingDrop(int valueTemp, TypeRef type, TypeRef? resultType = null)
    {
        TypeRef pruned = Prune(type);
        switch (pruned)
        {
            case TypeRef.TList:
                EmitRuntimeManagedListSpineDrop(valueTemp);
                break;
            case TypeRef.TTuple tuple when ResultHoldsNoPartOfTuple(tuple, resultType):
                EmitRuntimeManagedChildDrop(valueTemp, pruned);
                break;
            case TypeRef.TTuple:
                EmitRuntimeManagedShallowAggregateDrop(valueTemp, "Tuple");
                break;
            case TypeRef.TNamedType named when TypeUnreachableChildren(named, resultType) is { Count: > 0 } unreachable:
                EmitRuntimeManagedUnreachableChildDrops(valueTemp, named, unreachable);
                EmitRuntimeManagedShallowAggregateDrop(valueTemp, named.Symbol.Name);
                break;
            case TypeRef.TNamedType named:
                EmitRuntimeManagedShallowAggregateDrop(valueTemp, named.Symbol.Name);
                break;
            default:
                EmitRuntimeManagedChildDrop(valueTemp, pruned);
                break;
        }
    }

    // The fields of a consumed aggregate the callee's result cannot hold: a field of a type the
    // result type can never contain is out of the result's reach whatever the callee did with the
    // argument, so this caller's last reference to it is released rather than preserved with the
    // rest. Keeping every field because the result may hold one of them leaks the others, which is
    // one leaked copy of each unrelated field per call. A list the result cannot hold but whose
    // elements it may gives up its cells and keeps its heads, the way a consumed list argument does.
    private List<(OrdinaryHeapLayoutChild Child, bool SpineOnly)> TypeUnreachableChildren(
        TypeRef.TNamedType named,
        TypeRef? resultType)
    {
        var unreachable = new List<(OrdinaryHeapLayoutChild, bool)>();
        if (resultType is null || named.Symbol.Constructors.Count != 1)
        {
            return unreachable;
        }

        foreach (OrdinaryHeapLayoutChild child in GetOwnedOrdinaryHeapChildren(named, named.Symbol.Constructors[0]))
        {
            if (ResultMayContainPart(resultType, child.Type))
            {
                continue;
            }

            if (HeapPartTypes(child.Type) is { } childParts && childParts.TrueForAll(part => !ResultMayContainPart(resultType, part)))
            {
                unreachable.Add((child, false));
            }
            else if (Prune(child.Type) is TypeRef.TList)
            {
                unreachable.Add((child, true));
            }
        }

        return unreachable;
    }

    private bool ResultMayContainPart(TypeRef resultType, TypeRef partType)
        => CallResultMayContainArgumentType(resultType, partType, new HashSet<string>(StringComparer.Ordinal));

    private void EmitRuntimeManagedUnreachableChildDrops(
        int valueTemp,
        TypeRef.TNamedType named,
        List<(OrdinaryHeapLayoutChild Child, bool SpineOnly)> children)
    {
        // Only the last reference owns the fields: a shared aggregate's fields stay with the owner
        // the other reference belongs to.
        int uniqueTemp = NewTemp();
        string sharedLabel = NewLabel("rcdrop_preserving_shared");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int nonEmptyTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(nonEmptyTemp, valueTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(nonEmptyTemp, sharedLabel));
        Emit(new IrInst.RcIsUnique(uniqueTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));
        foreach ((OrdinaryHeapLayoutChild child, bool spineOnly) in children)
        {
            int childTemp = NewTemp();
            Emit(new IrInst.GetAdtField(childTemp, valueTemp, child.Index, IsTaglessAdt(named)));
            if (spineOnly)
            {
                EmitRuntimeManagedListSpineDrop(childTemp);
            }
            else
            {
                EmitRuntimeManagedChildDrop(childTemp, child.Type);
            }
        }

        Emit(new IrInst.Label(sharedLabel));
    }

    private void EmitRuntimeManagedShallowAggregateDrop(int valueTemp, string typeName)
    {
        string endLabel = NewLabel("rcdrop_shallow_end");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int nonEmptyTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(nonEmptyTemp, valueTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(nonEmptyTemp, endLabel));
        Emit(new IrInst.RcDrop(valueTemp, typeName, RuntimeManaged: true));
        Emit(new IrInst.Label(endLabel));
    }

    private void EmitRuntimeManagedUniqueListDrop(int listTemp, TypeRef elementType)
    {
        int currentSlot = NewLocal();
        Emit(new IrInst.StoreLocal(currentSlot, listTemp));
        string loopLabel = NewLabel("rcdrop_unique_list");
        string endLabel = NewLabel("rcdrop_unique_list_end");

        Emit(new IrInst.Label(loopLabel));
        int currentTemp = NewTemp();
        Emit(new IrInst.LoadLocal(currentTemp, currentSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int nonEmptyTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(nonEmptyTemp, currentTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(nonEmptyTemp, endLabel));
        EmitRuntimeManagedListHeadDrop(currentTemp, elementType);
        int tailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            tailTemp,
            currentTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
        Emit(new IrInst.RcDrop(currentTemp, "List", RuntimeManaged: true));
        Emit(new IrInst.StoreLocal(currentSlot, tailTemp));
        Emit(new IrInst.Jump(loopLabel));
        Emit(new IrInst.Label(endLabel));
    }

    private void EmitRuntimeManagedListHeadDrop(int cellTemp, TypeRef elementType)
    {
        TypeRef childType = Prune(elementType);
        if (CanArenaReset(childType))
        {
            return;
        }

        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            headTemp,
            cellTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
        EmitRuntimeManagedChildDrop(headTemp, childType);
    }

    private bool HasRuntimeManagedChildFields(TypeRef.TNamedType named) =>
        GetOrdinaryHeapLayoutCapability(named).ContainsOwnedChild;

    private void EmitRuntimeManagedTupleDrop(int valueTemp, TypeRef.TTuple tuple)
    {
        if (!TryEmitWideDropCall(valueTemp, tuple))
        {
            EmitWrittenOutTupleDrop(valueTemp, tuple);
        }
    }

    private void EmitWrittenOutTupleDrop(int valueTemp, TypeRef.TTuple tuple)
    {
        List<OrdinaryHeapLayoutChild> children =
            GetOwnedOrdinaryHeapChildren(tuple);

        string sharedLabel = NewLabel("rc_drop_tuple_shared");
        if (children.Count > 0)
        {
            int uniqueTemp = NewTemp();
            Emit(new IrInst.RcIsUnique(uniqueTemp, valueTemp));
            Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));
            foreach (OrdinaryHeapLayoutChild child in children)
            {
                int childTemp = NewTemp();
                Emit(new IrInst.LoadMemOffset(
                    childTemp,
                    valueTemp,
                    child.OffsetBytes));
                EmitRuntimeManagedChildDrop(childTemp, child.Type);
            }

            Emit(new IrInst.Label(sharedLabel));
        }

        Emit(new IrInst.RcDrop(valueTemp, "Tuple", RuntimeManaged: true));
    }

    private void EmitRuntimeManagedChildDrop(int valueTemp, TypeRef type)
    {
        switch (Prune(type))
        {
            case TypeRef.TTuple tuple:
                EmitRuntimeManagedTupleDrop(valueTemp, tuple);
                break;
            case TypeRef.TList list:
                EmitRuntimeManagedListDrop(valueTemp, list.Element);
                break;
            case TypeRef.TNamedType { Symbol.Constructors.Count: 0 } opaque when RuleSwitches.OPAQUECHILDDROP:
                // An opaque handle (a file, a socket) names no owned children: whoever owns the
                // resource closes it. The field still takes the plain release the copy side owes —
                // for a resource handle whose word is shared the region-tolerant drop passes
                // through untouched, and a task handle copied whole as its struct releases the
                // cell and what the struct's words name.
                Emit(new IrInst.RcDrop(valueTemp, RuntimeManagedAdtTypeName(opaque), RuntimeManaged: true));
                break;
            case TypeRef.TNamedType adt:
                EmitRuntimeManagedAdtDrop(valueTemp, adt);
                break;
            case TypeRef.TStr:
                Emit(new IrInst.RcDrop(valueTemp, "String", RuntimeManaged: true));
                break;
            case TypeRef.TBytes:
                Emit(new IrInst.RcDrop(valueTemp, "Bytes", RuntimeManaged: true));
                break;
            case TypeRef.TBigInt:
                Emit(new IrInst.RcDrop(valueTemp, "BigInt", RuntimeManaged: true));
                break;
            case TypeRef.TResourceKeeper keeper:
                EmitResourceKeeperDrop(valueTemp, keeper);
                break;
            case TypeRef.TFun:
                // A reference-counted closure child: the release runs the closure's dropper on the
                // last reference, then releases the environment and the closure cell.
                Emit(new IrInst.RcDrop(valueTemp, "Function", RuntimeManaged: true));
                break;
            case TypeRef.TVar:
            case TypeRef.TTypeParam:
                // An element or field whose type inference never resolved holds nothing to release:
                // a concrete value stored here would have unified the variable with its own type.
                // `[] : List(a)` reaching a drop is the ordinary way this happens — an empty list
                // literal merged at an if/match join, whose spine still drops around this.
                break;
            default:
                throw new InvalidOperationException($"Unsupported runtime-managed aggregate child: {Pretty(type)}.");
        }
    }

    /// <summary>
    /// Returns a child extracted from a runtime-managed parent out of a match arm: the child keeps a
    /// reference of its own and the parent is released as a whole. The release names the parent's
    /// slot, so precise placement moves it to the last use on every path through the match, the arms
    /// that extract nothing included. It therefore carries the parent's type-derived flags rather than
    /// this arm's: the structural dropper releases the parent's other children, and a list parent may
    /// be empty on an arm that never reached this one. The parent is read once more after the child's
    /// retain, since placement releases an owner right after its last use and a unique parent's
    /// structural release would otherwise free the child before it was retained.
    /// </summary>
    private int EmitRuntimeManagedParentFieldTransfer(OwnershipInfo parent, int childTemp, TypeRef? childType)
    {
        KeepMatchedFieldsWithTheirWrapper(parent);
        int duplicatedTemp = NewTemp();
        Emit(new IrInst.RcDup(
            duplicatedTemp,
            childTemp,
            RuntimeManaged: true,
            MayBeEmpty: childType is not null && MayUseEmptyListRepresentation(childType)));
        MarkRuntimeManagedTemp(duplicatedTemp);
        Emit(new IrInst.LoadLocal(NewTemp(), parent.Slot));

        int parentTemp = NewTemp();
        Emit(new IrInst.LoadLocal(parentTemp, parent.Slot));
        Emit(new IrInst.RcDrop(
            parentTemp,
            parent.TypeName,
            parent.Slot,
            RuntimeManaged: true,
            MayBeEmpty: parent.Type is { } parentType && MayUseEmptyListRepresentation(parentType),
            StructuralDropperLabel: parent.Type is { } droppedType ? SynthesizeStructuralOwnerDropper(droppedType) : null));
        parent.ReleaseKind = ResourceReleaseKind.AutoDropped;
        return duplicatedTemp;
    }

    /// <summary>
    /// Emits a constructor-specialized recursive drop. Child ownership is released only when the
    /// parent is unique; a shared parent merely decrements its own count and retains its children.
    /// </summary>
    private void EmitRuntimeManagedAdtDrop(int valueTemp, TypeRef.TNamedType named)
    {
        // An opaque built-in handle type with no declared constructors releases as its plain counted
        // cell: the handle word names no owned children.
        if (named.Symbol.Constructors.Count == 0)
        {
            Emit(new IrInst.RcDrop(valueTemp, RuntimeManagedAdtTypeName(named), RuntimeManaged: true));
            return;
        }

        if (IsRuntimeManagedScalarResult(named))
        {
            EmitScalarResultErrorTextDrop(valueTemp, named);
            Emit(new IrInst.RcDrop(valueTemp, RuntimeManagedAdtTypeName(named), RuntimeManaged: true));
            return;
        }

        if (IsRuntimeManagedBigIntParseResult(named))
        {
            EmitRuntimeManagedBigIntParseResultDrop(valueTemp, named);
            return;
        }

        if (IsRuntimeManagedTextUnconsResult(named))
        {
            EmitRuntimeManagedTextUnconsResultDrop(valueTemp, named);
            return;
        }

        if (CanRuntimeManageRecursiveCopyAdt(named)
            || CanRuntimeManageOwnedChildAdt(named))
        {
            EmitRecursiveRuntimeManagedAdtDrop(valueTemp, named);
            return;
        }

        if (RuleSwitches.DROPROUTE && NeedsRuntimeManagedAdtNormalizer(named))
        {
            EmitGeneralRuntimeManagedAdtDrop(valueTemp, named);
            return;
        }

        if (TryEmitContractRecordDropCall(valueTemp, named))
        {
            return;
        }

        if (ReleasesByLiveConstructor(named))
        {
            EmitRecursiveRuntimeManagedAdtDrop(valueTemp, named);
            return;
        }

        EmitSoleConstructorRuntimeManagedAdtDrop(valueTemp, named);
    }

    private void EmitSoleConstructorRuntimeManagedAdtDrop(int valueTemp, TypeRef.TNamedType named)
    {
        ConstructorSymbol constructor = named.Symbol.Constructors[0];
        List<OrdinaryHeapLayoutChild> childFields =
            GetOwnedOrdinaryHeapChildren(named, constructor);

        if (childFields.Count > 0)
        {
            int uniqueTemp = NewTemp();
            string sharedLabel = NewLabel("rc_drop_shared");
            Emit(new IrInst.RcIsUnique(uniqueTemp, valueTemp));
            Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));
            foreach (OrdinaryHeapLayoutChild child in childFields)
            {
                int childTemp = NewTemp();
                Emit(new IrInst.GetAdtField(childTemp, valueTemp, child.Index, IsTaglessAdt(named)));
                EmitRuntimeManagedChildDrop(childTemp, child.Type);
            }

            Emit(new IrInst.Label(sharedLabel));
        }

        Emit(new IrInst.RcDrop(valueTemp, RuntimeManagedAdtTypeName(named), RuntimeManaged: true));
    }

    // A cell of a type with more than one constructor holds the fields of the constructor its tag
    // names: its release switches on the tag (the synthesized dropper) whenever any constructor owns
    // a heap child. Reading the first constructor's fields from every cell released a `Jobs(list)`
    // cell as an `Act(closure)` one (GRC_NO_ADTDROPLIVECONSTRUCTOR).
    private static bool AdtDropLiveConstructorEnabled =>
        RuleSwitches.ADTDROPLIVECONSTRUCTOR;

    private bool ReleasesByLiveConstructor(TypeRef.TNamedType named)
        => AdtDropLiveConstructorEnabled
            && named.Symbol.Constructors.Count > 1
            && !IsNonRegularRecursiveType(named)
            && named.Symbol.Constructors.Any(constructor => GetOwnedOrdinaryHeapChildren(named, constructor).Count > 0);

    private static bool IsRuntimeManagedBigIntParseResult(TypeRef.TNamedType named)
    {
        return string.Equals(named.Symbol.Name, "Result", StringComparison.Ordinal)
            && named.TypeArgs.Count == 2
            && named.TypeArgs[0] is TypeRef.TStr
            && named.TypeArgs[1] is TypeRef.TBigInt;
    }

    private static bool IsRuntimeManagedScalarResult(TypeRef.TNamedType named)
    {
        return string.Equals(named.Symbol.Name, "Result", StringComparison.Ordinal)
            && named.TypeArgs.Count == 2
            && named.TypeArgs[0] is TypeRef.TStr
            && named.TypeArgs[1] is TypeRef.TInt or TypeRef.TFloat;
    }

    private static bool IsRuntimeManagedTextUnconsResult(TypeRef.TNamedType named)
    {
        return string.Equals(named.Symbol.Name, "Maybe", StringComparison.Ordinal)
            && named.TypeArgs is
            [
                TypeRef.TTuple
            {
                Elements: [TypeRef.TStr or TypeRef.TRune, TypeRef.TStr]
            }
            ];
    }

    private void EmitRuntimeManagedTextUnconsResultDrop(int valueTemp, TypeRef.TNamedType named)
    {
        ConstructorSymbol someConstructor = named.Symbol.Constructors.First(constructor =>
            string.Equals(constructor.Name, "Some", StringComparison.Ordinal));
        string sharedLabel = NewLabel("rc_drop_text_uncons_shared");
        string someLabel = NewLabel("rc_drop_text_uncons_some");

        int uniqueTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(uniqueTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));
        int tagTemp = NewTemp();
        Emit(new IrInst.GetAdtTag(tagTemp, valueTemp));
        Emit(new IrInst.SwitchTag(tagTemp, [(GetConstructorTag(someConstructor), someLabel)], sharedLabel));
        Emit(new IrInst.Label(someLabel));
        int tupleTemp = NewTemp();
        Emit(new IrInst.GetAdtField(tupleTemp, valueTemp, 0));
        TypeRef.TTuple tupleType = (TypeRef.TTuple)named.TypeArgs[0];
        int firstStringOffset = tupleType.Elements[0] is TypeRef.TStr ? 0 : 8;
        for (int offset = firstStringOffset; offset <= 8; offset += 8)
        {
            int stringTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(stringTemp, tupleTemp, offset));
            Emit(new IrInst.RcDrop(stringTemp, "String", RuntimeManaged: true));
        }

        Emit(new IrInst.RcDrop(tupleTemp, "Tuple", RuntimeManaged: true));
        Emit(new IrInst.Label(sharedLabel));
        Emit(new IrInst.RcDrop(valueTemp, RuntimeManagedAdtTypeName(named), RuntimeManaged: true));
    }

    // A `Result(Str, Int)` (or Float) is not only a builtin parse result, whose error text is static:
    // a program builds one too (`Error(e)` over a matched reference-counted string), and the cell
    // is then that text's only owner. A unique Error cell releases a reference-counted text; a
    // static or arena one is left alone (GRC_NO_SCALARRESULTERRORTEXT).
    private void EmitScalarResultErrorTextDrop(int valueTemp, TypeRef.TNamedType named)
    {
        if (!RuleSwitches.SCALARRESULTERRORTEXT
            || named.Symbol.Constructors.FirstOrDefault(constructor =>
                string.Equals(constructor.Name, "Error", StringComparison.Ordinal)) is not { Arity: 1 } errorConstructor)
        {
            return;
        }

        string doneLabel = NewLabel("rc_drop_scalar_result_text_done");
        string errorLabel = NewLabel("rc_drop_scalar_result_error");
        int uniqueTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(uniqueTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(uniqueTemp, doneLabel));
        int tagTemp = NewTemp();
        Emit(new IrInst.GetAdtTag(tagTemp, valueTemp));
        Emit(new IrInst.SwitchTag(tagTemp, [(GetConstructorTag(errorConstructor), errorLabel)], doneLabel));
        Emit(new IrInst.Label(errorLabel));
        int textTemp = NewTemp();
        Emit(new IrInst.GetAdtField(textTemp, valueTemp, 0));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, textTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        Emit(new IrInst.RcDrop(textTemp, "String", RuntimeManaged: true));
        Emit(new IrInst.Label(doneLabel));
    }

    private void EmitRuntimeManagedBigIntParseResultDrop(int valueTemp, TypeRef.TNamedType named)
    {
        ConstructorSymbol okConstructor = named.Symbol.Constructors.First(constructor =>
            string.Equals(constructor.Name, "Ok", StringComparison.Ordinal));
        string sharedLabel = NewLabel("rc_drop_bigint_result_shared");
        string okLabel = NewLabel("rc_drop_bigint_result_ok");

        int uniqueTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(uniqueTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));
        int tagTemp = NewTemp();
        Emit(new IrInst.GetAdtTag(tagTemp, valueTemp));
        Emit(new IrInst.SwitchTag(
            tagTemp,
            [(GetConstructorTag(okConstructor), okLabel)],
            sharedLabel));
        Emit(new IrInst.Label(okLabel));
        int childTemp = NewTemp();
        Emit(new IrInst.GetAdtField(childTemp, valueTemp, 0));
        Emit(new IrInst.RcDrop(childTemp, "BigInt", RuntimeManaged: true));
        Emit(new IrInst.Label(sharedLabel));
        Emit(new IrInst.RcDrop(valueTemp, RuntimeManagedAdtTypeName(named), RuntimeManaged: true));
    }

    private void EmitKnownConstructorRuntimeManagedAdtDrop(
        int valueTemp,
        TypeRef.TNamedType named,
        ConstructorSymbol constructor,
        bool knownUnique,
        IReadOnlySet<int>? excludedFieldIndices = null)
    {
        List<OrdinaryHeapLayoutChild> childFields =
            GetOwnedOrdinaryHeapChildren(named, constructor);
        if (excludedFieldIndices is not null)
        {
            childFields.RemoveAll(child =>
                excludedFieldIndices.Contains(child.Index));
        }

        if (childFields.Count == 0)
        {
            Emit(new IrInst.RcDrop(valueTemp, RuntimeManagedAdtTypeName(named), RuntimeManaged: true));
            return;
        }

        string sharedLabel = NewLabel("rc_drop_known_shared");
        if (!knownUnique)
        {
            int uniqueTemp = NewTemp();
            Emit(new IrInst.RcIsUnique(uniqueTemp, valueTemp));
            Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));
        }

        foreach (OrdinaryHeapLayoutChild child in childFields)
        {
            int childTemp = NewTemp();
            Emit(new IrInst.GetAdtField(childTemp, valueTemp, child.Index, IsTaglessAdt(named)));
            EmitRuntimeManagedChildDrop(childTemp, child.Type);
        }

        if (!knownUnique)
        {
            Emit(new IrInst.Label(sharedLabel));
        }

        Emit(new IrInst.RcDrop(valueTemp, RuntimeManagedAdtTypeName(named), RuntimeManaged: true));
    }

    private void EmitRuntimeReuseTokenChildrenDrop(
        int tokenTemp,
        RuntimeReuseCleanup? runtimeCleanup,
        IReadOnlySet<int>? transferredFields = null)
    {
        if (runtimeCleanup is not { } cleanup)
        {
            return;
        }

        List<OrdinaryHeapLayoutChild> childFields =
            GetOwnedOrdinaryHeapChildren(cleanup.Type, cleanup.Constructor);
        if (transferredFields is not null)
        {
            childFields.RemoveAll(child => transferredFields.Contains(child.Index));
        }

        if (childFields.Count == 0)
        {
            return;
        }

        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int hasTokenTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(hasTokenTemp, tokenTemp, zeroTemp));
        string endLabel = NewLabel("reuse_children_released");
        Emit(new IrInst.JumpIfFalse(hasTokenTemp, endLabel));
        foreach (OrdinaryHeapLayoutChild child in childFields)
        {
            int childTemp = NewTemp();
            Emit(new IrInst.GetAdtField(childTemp, tokenTemp, child.Index, IsTaglessAdt(cleanup.Type)));
            EmitRuntimeManagedChildDrop(childTemp, child.Type);
        }
        Emit(new IrInst.Label(endLabel));
    }

    private readonly Dictionary<string, string> _runtimeRcDropperLabels = new(StringComparer.Ordinal);

    private void EmitRecursiveRuntimeManagedAdtDrop(int valueTemp, TypeRef.TNamedType named)
    {
        string label = SynthesizeRuntimeManagedAdtDropper(named);
        int envTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(envTemp, 0));
        int resultTemp = NewTemp();
        Emit(new IrInst.CallKnown(resultTemp, label, envTemp, valueTemp));
    }

    private readonly Dictionary<string, string> _structuralOwnerDropperLabels = new(StringComparer.Ordinal);

    /// <summary>
    /// Names a whole-value release for <paramref name="type"/> as a callable helper, or returns null
    /// when the type's release is already a single allocation and needs no helper.
    /// </summary>
    /// <remarks>
    /// Precise placement moves one <see cref="IrInst.RcDrop"/>. A list, or an aggregate with managed
    /// children, needs a loop or a walk to release, which cannot be moved as a unit — so emitting that
    /// program inline forces the choice between a placeable drop that releases only the root
    /// allocation and a complete release pinned to lexical scope. Behind a label the release is
    /// complete *and* the drop stays one instruction, so neither has to give.
    /// </remarks>
    private string? SynthesizeStructuralOwnerDropper(TypeRef type)
    {
        TypeRef pruned = Prune(type);
        if (!StructuralReleaseNeedsHelper(pruned))
        {
            return null;
        }

        string key = Pretty(pruned);
        if (_structuralOwnerDropperLabels.TryGetValue(key, out string? existing))
        {
            return existing;
        }

        string label = $"__rcdrop_structural_{_nextLambdaId++}";
        _structuralOwnerDropperLabels[key] = label;

        SynthesizedBodyState saved = BeginSynthesizedBody();
        NewLocal(); // slot 0: env (implicit)
        int argSlot = NewLocal(); // slot 1: value (implicit)
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, argSlot));
        EmitRuntimeManagedChildDrop(valueTemp, pruned);
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(resultTemp, 0));
        Emit(new IrInst.Return(resultTemp));
        AddFunction(
            new IrFunction(
                Label: label,
                Instructions: new List<IrInst>(_inst),
                LocalCount: _nextLocalSlot,
                TempCount: _nextTempSlot,
                HasEnvAndArgParams: true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.StructuralOwnerDropper,
                CompilerOwner: new CompilerFunctionOwner(
                    CompilerFunctionOwnerKind.Type,
                    key),
                StableDiscriminator: key));
        RestoreEnclosingBodyState(saved);
        return label;
    }

    /// <summary>
    /// True when releasing a value of this type reaches past its own allocation. A string, a
    /// <c>Bytes</c>, or a big integer owns one allocation and needs no helper; a list owns its spine
    /// and its elements, and an aggregate owns its managed children.
    /// </summary>
    private bool StructuralReleaseNeedsHelper(TypeRef pruned) => pruned switch
    {
        TypeRef.TList => true,
        TypeRef.TTuple tuple => tuple.Elements.Any(element => !CanArenaReset(Prune(element))),
        TypeRef.TNamedType named => HasRuntimeManagedChildFields(named),
        _ => false,
    };

    private string SynthesizeRuntimeManagedAdtDropper(TypeRef.TNamedType named)
    {
        RequireRegularType(named, "reference-counted dropper");
        string key = RuntimeManagedHelperKey(named);
        if (_runtimeRcDropperLabels.TryGetValue(key, out string? existing))
        {
            return existing;
        }

        string label = $"__rcdrop_{_nextLambdaId++}";
        _runtimeRcDropperLabels[key] = label;

        SynthesizedBodyState saved = BeginSynthesizedBody();
        EmitRuntimeManagedAdtDropperBody(label, named);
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
                CompilerOwner: new CompilerFunctionOwner(
                    CompilerFunctionOwnerKind.Type,
                    key),
                StableDiscriminator: key));
        RestoreEnclosingBodyState(saved);
        return label;
    }

    private void EmitRuntimeManagedAdtDropperBody(string label, TypeRef.TNamedType named)
    {
        NewLocal(); // slot 0: env (implicit)
        int argSlot = NewLocal(); // slot 1: value (implicit)
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, argSlot));

        string sharedLabel = NewLabel("rcdrop_shared");
        int uniqueTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(uniqueTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));

        int tagTemp = EmitAdtTag(valueTemp, named.Symbol);
        var cases = new List<(long Tag, string Label)>(named.Symbol.Constructors.Count);
        var blocks = new List<(string Label, ConstructorSymbol Constructor)>(named.Symbol.Constructors.Count);
        foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
        {
            string constructorLabel = NewLabel("rcdrop_ctor");
            cases.Add((GetConstructorTag(constructor), constructorLabel));
            blocks.Add((constructorLabel, constructor));
        }

        Emit(new IrInst.SwitchTag(tagTemp, cases, sharedLabel));
        foreach ((string constructorLabel, ConstructorSymbol constructor) in blocks)
        {
            Emit(new IrInst.Label(constructorLabel));
            List<OrdinaryHeapLayoutChild> children =
                GetOwnedOrdinaryHeapChildren(named, constructor);
            foreach (OrdinaryHeapLayoutChild child in children)
            {
                int childTemp = NewTemp();
                Emit(new IrInst.GetAdtField(childTemp, valueTemp, child.Index, IsTaglessAdt(named)));
                EmitRuntimeManagedChildDrop(childTemp, child.Type);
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
    /// Walks <paramref name="temp"/> (of <paramref name="type"/>) and closes every resource nested
    /// in it. Handles a direct resource (CleanupResource), an ADT (tag switch → clean up resource-bearing fields of
    /// the live constructor), a tuple (drop resource-bearing elements), and a list (loop, drop each
    /// resource-bearing element). A self-recursive resource-bearing ADT (one that nests both itself
    /// and a resource) is walked at runtime by a synthesized recursive dropper
    /// (<see cref="EmitRecursiveAdtResourceDrop"/>) rather than a static unfold. Only a mutual-recursion
    /// cycle between distinct ADT types still bottoms out on the inline cycle guard.
    /// </summary>
    private void EmitResourceBearingDrop(int temp, TypeRef type)
        => EmitResourceBearingDrop(temp, type, new HashSet<string>(StringComparer.Ordinal));

    private void EmitResourceBearingDrop(int temp, TypeRef type, HashSet<string> visiting)
    {
        var pruned = Prune(type);
        switch (pruned)
        {
            case TypeRef.TOpaque opaque when _externalResourceTypes.ContainsKey(opaque.Name):
                EmitResourceCleanup(temp, opaque.Name);
                return;

            case TypeRef.TNamedType named when BuiltinRegistry.IsResourceTypeName(named.Symbol.Name):
                EmitResourceCleanup(temp, named.Symbol.Name);
                return;

            case TypeRef.TNamedType named when IsSelfRecursiveResourceBearingAdt(named):
                // A type that nests both itself and a resource (e.g. Bag = Mt | Put(FileHandle, Bag)):
                // a static unfold would not terminate, so walk it at runtime via a synthesized
                // recursive dropper instead of the visiting-guarded inline unfold (which leaked the
                // tail to program exit).
                EmitRecursiveAdtResourceDrop(named, temp);
                return;

            case TypeRef.TNamedType named:
                EmitAdtResourceDrop(temp, named, visiting);
                return;

            case TypeRef.TTuple tuple:
                for (int i = 0; i < tuple.Elements.Count; i++)
                {
                    if (IsResourceBearing(tuple.Elements[i]))
                    {
                        int elemTemp = NewTemp();
                        Emit(new IrInst.LoadMemOffset(elemTemp, temp, i * 8));
                        EmitResourceBearingDrop(elemTemp, tuple.Elements[i], visiting);
                    }
                }

                return;

            case TypeRef.TList list when IsResourceBearing(list.Element):
                EmitListResourceDrop(temp, list.Element, visiting);
                return;

            default:
                return;
        }
    }

    // A type whose field is a parameter (`type Rec(a) = | name: Str | file: a`) is laid out without a
    // tag, whatever the parameter stands for: read with one, the field was the word behind the cell
    // (GRC_NO_TAGLESSRESOURCEFIELD).
    private bool EmitResourceHolderTag(int tagTemp, int valueTemp, TypeRef.TNamedType named)
    {
        bool tagless = IsTaglessAdt(named) && RuleSwitches.TAGLESSRESOURCEFIELD;
        Emit(tagless
            ? new IrInst.LoadConstInt(tagTemp, GetConstructorTag(named.Symbol.Constructors[0]))
            : new IrInst.GetAdtTag(tagTemp, valueTemp));
        return tagless;
    }

    private void EmitAdtResourceDrop(int temp, TypeRef.TNamedType named, HashSet<string> visiting)
    {
        if (named.Symbol.IsZeroCost)
        {
            TypeRef payload = GetZeroCostTypePayload(named);
            EmitResourceBearingDrop(temp, payload, visiting);
            return;
        }

        var key = Pretty(named);
        if (!visiting.Add(key))
        {
            // Reached only on the mutual-recursion fallback from EmitRecursiveAdtResourceDrop; a
            // self-recursive type is handled by the synthesized dropper before it gets here. Leaving
            // the deeper mutual tail to program exit (extremely rare) rather than unfolding forever.
            return;
        }

        // A non-regular type re-entered at another instantiation unfolds without end: its deeper
        // levels are left to program exit, as the mutual-recursion tail is.
        if (IsNonRegularReentry(named, visiting))
        {
            visiting.Remove(key);
            return;
        }

        string? nonRegularKey = EnterNonRegularPath(named, visiting);
        var (cases, blocks) = CollectAdtResourceDropCases(named, out var typeParamMap);

        string endLabel = NewLabel("rdrop_end");
        if (cases.Count == 0)
        {
            visiting.Remove(key);
            LeaveNonRegularPath(nonRegularKey, visiting);
            return; // no constructor carries a resource (shouldn't happen for a resource-bearing ADT)
        }

        int tagTemp = NewTemp();
        bool tagless = EmitResourceHolderTag(tagTemp, temp, named);
        Emit(new IrInst.SwitchTag(tagTemp, cases, endLabel));
        foreach (var (label, ctor) in blocks)
        {
            Emit(new IrInst.Label(label));
            for (int j = 0; j < ctor.Arity; j++)
            {
                var fieldType = ResolveFieldType(ctor.ParameterTypes[j], typeParamMap);
                if (IsResourceBearing(fieldType))
                {
                    int fieldTemp = NewTemp();
                    Emit(new IrInst.GetAdtField(fieldTemp, temp, j, tagless));
                    EmitResourceBearingDrop(fieldTemp, fieldType, visiting);
                }
            }

            Emit(new IrInst.Jump(endLabel));
        }

        Emit(new IrInst.Label(endLabel));
        visiting.Remove(key);
        LeaveNonRegularPath(nonRegularKey, visiting);
    }

    /// <summary>
    /// Builds the constructor tag switch for an ADT resource drop: the type-parameter
    /// substitution map, plus a (tag, label) case and a labeled block for every
    /// constructor that carries a resource-bearing field.
    /// </summary>
    private (List<(long, string)> Cases, List<(string Label, ConstructorSymbol Ctor)> Blocks) CollectAdtResourceDropCases(
        TypeRef.TNamedType named,
        out Dictionary<TypeParameterSymbol, TypeRef>? typeParamMap)
    {
        typeParamMap = null;
        if (named.Symbol.TypeParameters.Count > 0 && named.TypeArgs.Count == named.Symbol.TypeParameters.Count)
        {
            typeParamMap = new Dictionary<TypeParameterSymbol, TypeRef>();
            for (int i = 0; i < named.Symbol.TypeParameters.Count; i++)
            {
                typeParamMap[named.Symbol.TypeParameters[i]] = named.TypeArgs[i];
            }
        }

        var cases = new List<(long, string)>();
        var blocks = new List<(string Label, ConstructorSymbol Ctor)>();
        foreach (var ctor in named.Symbol.Constructors)
        {
            bool hasResourceField = false;
            for (int j = 0; j < ctor.Arity; j++)
            {
                if (IsResourceBearing(ResolveFieldType(ctor.ParameterTypes[j], typeParamMap)))
                {
                    hasResourceField = true;
                    break;
                }
            }

            if (hasResourceField)
            {
                string label = NewLabel("rdrop_ctor");
                cases.Add((GetConstructorTag(ctor), label));
                blocks.Add((label, ctor));
            }
        }

        return (cases, blocks);
    }

    private readonly Dictionary<string, string> _adtDropperLabels = new(StringComparer.Ordinal);
    private readonly HashSet<string> _adtDropperInProgress = new(StringComparer.Ordinal);

    /// <summary>
    /// True if the ADT reaches its own type through a resource-bearing field (e.g.
    /// <c>type Bag = Mt | Put(FileHandle, Bag)</c>), so a static unfold of its resource-drop would
    /// not terminate. Such a type is dropped by a synthesized recursive function
    /// (<see cref="SynthesizeAdtResourceDropper"/>) instead of the inline unfold in
    /// <see cref="EmitAdtResourceDrop"/>.
    /// </summary>
    private bool IsSelfRecursiveResourceBearingAdt(TypeRef.TNamedType named)
        => ReachesResourceBearingSelf(named, Pretty(named), new HashSet<string>(StringComparer.Ordinal), isRoot: true);

    private bool ReachesResourceBearingSelf(TypeRef type, string rootKey, HashSet<string> visiting, bool isRoot)
    {
        var pruned = Prune(type);
        switch (pruned)
        {
            case TypeRef.TNamedType n when BuiltinRegistry.IsResourceTypeName(n.Symbol.Name):
                return false;

            case TypeRef.TNamedType n when IsNonRegularRecursiveType(n):
                return true; // reaches itself at ever-growing instantiations: no inline unfold ends

            case TypeRef.TNamedType n:
                var key = Pretty(n);
                if (!isRoot && string.Equals(key, rootKey, StringComparison.Ordinal))
                {
                    return true; // reached the root type again through a field: self-recursive
                }

                if (!visiting.Add(key))
                {
                    return false;
                }

                var (_, blocks) = CollectAdtResourceDropCases(n, out var typeParamMap);
                foreach (var (_, ctor) in blocks)
                {
                    for (int j = 0; j < ctor.Arity; j++)
                    {
                        var fieldType = ResolveFieldType(ctor.ParameterTypes[j], typeParamMap);
                        if (IsResourceBearing(fieldType)
                            && ReachesResourceBearingSelf(fieldType, rootKey, visiting, isRoot: false))
                        {
                            return true;
                        }
                    }
                }

                visiting.Remove(key);
                return false;

            case TypeRef.TTuple tuple:
                return tuple.Elements.Any(e =>
                    IsResourceBearing(e) && ReachesResourceBearingSelf(e, rootKey, visiting, isRoot: false));

            case TypeRef.TList list:
                return IsResourceBearing(list.Element)
                    && ReachesResourceBearingSelf(list.Element, rootKey, visiting, isRoot: false);

            default:
                return false;
        }
    }

    /// <summary>
    /// Drops a self-recursive resource-bearing ADT by building its synthesized recursive dropper
    /// closure at this site (env[0] = the closure itself, so the body recurses via env[0]) and calling
    /// it. Mirrors <see cref="EmitAdtDeepCopy"/>. Falls back to the inline unfold for a mutual-recursion
    /// cycle between distinct ADT types (extremely rare), which drops the outer levels and leaves the
    /// deeper mutual tail to program exit as before.
    /// </summary>
    private void EmitRecursiveAdtResourceDrop(TypeRef.TNamedType named, int temp)
    {
        var label = SynthesizeAdtResourceDropper(named);
        if (label is null)
        {
            EmitAdtResourceDrop(temp, named, new HashSet<string>(StringComparer.Ordinal));
            return;
        }

        int envPtr = NewTemp();
        Emit(new IrInst.Alloc(envPtr, 8));
        int dropper = NewTemp();
        Emit(new IrInst.MakeClosure(dropper, label, envPtr, 8));
        Emit(new IrInst.StoreMemOffset(envPtr, 0, dropper)); // tie the self-reference knot
        int result = NewTemp();
        Emit(new IrInst.CallClosure(result, dropper, temp));
    }

    /// <summary>
    /// Synthesizes (once per concrete type, cached) a recursive resource-drop function for a
    /// self-recursive resource-bearing ADT and returns its label. The function takes (env, value):
    /// it switches on the constructor tag and drops each resource-bearing field — same-type fields via
    /// the self-closure at env[0] (runtime recursion), other fields via
    /// <see cref="EmitResourceBearingDrop(int, TypeRef)"/>. Returns null for a mutual-recursion cycle between
    /// distinct ADT types (caller falls back to the inline unfold). Tag-level, so it is independent of
    /// constructor scope at the call site.
    /// </summary>
    private string? SynthesizeAdtResourceDropper(TypeRef.TNamedType named)
    {
        if (IsNonRegularRecursiveType(named))
        {
            return null; // one dropper per instantiation would never end; the caller unfolds a bounded walk
        }

        var key = Pretty(named);
        if (_adtDropperLabels.TryGetValue(key, out var existing))
        {
            return existing;
        }

        if (!_adtDropperInProgress.Add(key))
        {
            return null; // mutual-recursion cycle between distinct ADT types
        }

        string label = $"__rdrop_{_nextLambdaId++}";
        _adtDropperLabels[key] = label; // register before the body so self-type fields resolve to it

        var saved = BeginSynthesizedBody();
        EmitAdtResourceDropperBody(named);
        AddFunction(
            new IrFunction(
                Label: label,
                Instructions: new List<IrInst>(_inst),
                LocalCount: _nextLocalSlot,
                TempCount: _nextTempSlot,
                HasEnvAndArgParams: true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.ResourceAdtDropper,
                CompilerOwner: new CompilerFunctionOwner(
                    CompilerFunctionOwnerKind.Type,
                    key),
                StableDiscriminator: key));
        RestoreEnclosingBodyState(saved);

        _adtDropperInProgress.Remove(key);
        return label;
    }

    /// <summary>
    /// Emits the body of a synthesized ADT resource-dropper: read the constructor tag, switch to the
    /// live constructor's block, and drop each resource-bearing field — same-type fields via the
    /// self-closure at env[0] (recursion), others via <see cref="EmitResourceBearingDrop(int, TypeRef)"/>.
    /// Constructors that carry no resource fall through to the end and return 0.
    /// </summary>
    private void EmitAdtResourceDropperBody(TypeRef.TNamedType named)
    {
        var rootKey = Pretty(named);
        NewLocal(); // slot 0: env (implicit)
        int argSlot = NewLocal(); // slot 1: the value to drop (implicit)

        int argTemp = NewTemp();
        Emit(new IrInst.LoadLocal(argTemp, argSlot));
        int selfTemp = NewTemp();
        Emit(new IrInst.LoadEnv(selfTemp, 0));
        int tagTemp = NewTemp();
        bool tagless = EmitResourceHolderTag(tagTemp, argTemp, named);

        var (cases, blocks) = CollectAdtResourceDropCases(named, out var typeParamMap);
        string endLabel = NewLabel("rdrop_end");
        Emit(new IrInst.SwitchTag(tagTemp, cases, endLabel));
        foreach (var (label, ctor) in blocks)
        {
            Emit(new IrInst.Label(label));
            for (int j = 0; j < ctor.Arity; j++)
            {
                var fieldType = ResolveFieldType(ctor.ParameterTypes[j], typeParamMap);
                if (!IsResourceBearing(fieldType))
                {
                    continue;
                }

                int fieldTemp = NewTemp();
                Emit(new IrInst.GetAdtField(fieldTemp, argTemp, j, tagless));
                if (string.Equals(Pretty(Prune(fieldType)), rootKey, StringComparison.Ordinal))
                {
                    int r = NewTemp();
                    Emit(new IrInst.CallClosure(r, selfTemp, fieldTemp)); // recurse via self-closure
                }
                else
                {
                    EmitResourceBearingDrop(fieldTemp, fieldType);
                }
            }

            Emit(new IrInst.Jump(endLabel));
        }

        Emit(new IrInst.Label(endLabel));
        int ret = NewTemp();
        Emit(new IrInst.LoadConstInt(ret, 0));
        Emit(new IrInst.Return(ret));
    }

    private void EmitListResourceDrop(int listTemp, TypeRef elementType, HashSet<string> visiting)
    {
        int curSlot = NewLocal();
        Emit(new IrInst.StoreLocal(curSlot, listTemp));
        string headLabel = NewLabel("rdrop_list_head");
        string endLabel = NewLabel("rdrop_list_end");

        Emit(new IrInst.Label(headLabel));
        int curTemp = NewTemp();
        Emit(new IrInst.LoadLocal(curTemp, curSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int nonNilTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(nonNilTemp, curTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(nonNilTemp, endLabel));

        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(headTemp, curTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
        EmitResourceBearingDrop(headTemp, elementType, visiting);
        int tailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(tailTemp, curTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
        Emit(new IrInst.StoreLocal(curSlot, tailTemp));
        Emit(new IrInst.Jump(headLabel));

        Emit(new IrInst.Label(endLabel));
    }

    /// <summary>
    /// Emits Drop instructions for all alive (not yet dropped) owned values in the current scope.
    /// Called at scope exit.
    /// </summary>
    private void EmitDropsForCurrentScope(TypeRef? resultType)
    {
        if (_ownershipScopes.Count == 0)
        {
            return;
        }

        var scope = _ownershipScopes.Peek();
        foreach (var (name, info) in scope)
        {
            if (info.IsDropped)
            {
                EmitDropWhereStillOwned(info);
                continue;
            }

            if (ScopeResultMayHoldClosure(name, info, resultType))
            {
                info.ReleaseKind = ResourceReleaseKind.Moved;
                continue;
            }

            if (info.CapturedByClosure
                && (info.RuntimeManaged || info.PerceusPatternOwner || info.IsResource || info.IsResourceBearing))
            {
                // A closure captured this resource, so it may be reachable from a value escaping this
                // scope through a route the type cannot show (a closure, an aggregate holding one, or a
                // chain of them). Closing it here would strand the escaped value on a closed resource.
                // Transfer ownership to the closure instead: the resource is released when that closure
                // (or its enclosing aggregate) is dropped, or at program exit. Sound — never a
                // use-after-close. The direct-result-closure case was already moved by
                // SkipDropsForResourcesEscapingViaResult above and does not reach here.
                info.ReleaseKind = ResourceReleaseKind.Moved;
                continue;
            }

            NoteCellRetainsReleasedAtScopeEnd(info);
            EmitOwnedValueDrop(info);
            info.ReleaseKind = ResourceReleaseKind.AutoDropped;
        }
    }

    /// <summary>
    /// Emits SaveArenaState to capture the current heap watermark.
    /// Must be called before any heap allocations that should be covered
    /// by the arena scope. The returned slot pair is pushed onto the
    /// arena watermarks stack and will be popped by <see cref="PopOwnershipScope"/>.
    /// </summary>
    private void EmitArenaWatermark()
    {
        if (_collectInferredTraitElaboration)
        {
            _arenaWatermarks.Push((-1, -1));
            return;
        }

        int cursorSlot = NewLocal();
        int endSlot = NewLocal();
        _arenaWatermarks.Push((cursorSlot, endSlot));
        Emit(new IrInst.SaveArenaState(cursorSlot, endSlot));
    }

    /// <summary>
    /// Pushes a new ownership scope. Must be matched with PopOwnershipScope().
    /// Does not emit SaveArenaState — call <see cref="EmitArenaWatermark"/> at the
    /// desired IR position before or after this call. The arena watermark stack
    /// must have one entry per ownership scope for PopOwnershipScope to pair correctly.
    /// </summary>
    private void PushOwnershipScope()
    {
        _ownershipScopes.Push(new Dictionary<string, OwnershipInfo>(StringComparer.Ordinal));
    }

    private void PopTrackedOwnershipScope()
    {
        Dictionary<string, OwnershipInfo> scope = _ownershipScopes.Pop();
        foreach ((string name, OwnershipInfo info) in scope)
        {
            RemoveOwnedValueFromIndex(name, info);
        }

        if (_ownershipAliasChanges.Remove(scope, out List<(string Name, string? Previous)>? changes))
        {
            for (int i = changes.Count - 1; i >= 0; i--)
            {
                RestoreOwnershipAlias(changes[i].Name, changes[i].Previous);
            }
        }
    }

    private void ClearOwnershipScopes()
    {
        _ownershipScopes.Clear();
        _ownedValuesByName.Clear();
    }

    // Points `name` at `target` for as long as the current ownership scope lasts; a null target
    // makes the name stand for itself again, which is what a binding with its own owner needs.
    // A shadowing alias of the name itself (`let s = s`) is that same owner: the name stands for
    // itself rather than pointing at itself, which no alias lookup would ever leave
    // (GRC_NO_SELFOWNERSHIPALIAS).
    private void SetScopedOwnershipAlias(string name, string? target)
    {
        if (string.Equals(name, target, StringComparison.Ordinal)
            && RuleSwitches.SELFOWNERSHIPALIAS)
        {
            target = null;
        }

        _ownershipAliases.TryGetValue(name, out string? previous);
        if (string.Equals(previous, target, StringComparison.Ordinal))
        {
            return;
        }

        if (_ownershipScopes.Count > 0)
        {
            Dictionary<string, OwnershipInfo> scope = _ownershipScopes.Peek();
            if (!_ownershipAliasChanges.TryGetValue(scope, out List<(string Name, string? Previous)>? changes))
            {
                changes = [];
                _ownershipAliasChanges.Add(scope, changes);
            }

            changes.Add((name, previous));
        }

        RestoreOwnershipAlias(name, target);
    }

    private void RestoreOwnershipAlias(string name, string? target)
    {
        if (target is null)
        {
            _ownershipAliases.Remove(name);
        }
        else
        {
            _ownershipAliases[name] = target;
        }
    }

    private void RestoreOwnershipScope(Dictionary<string, OwnershipInfo> savedScope)
    {
        var scope = new Dictionary<string, OwnershipInfo>(savedScope, StringComparer.Ordinal);
        _ownershipScopes.Push(scope);
        if (_ownershipAliasChanges.Remove(savedScope, out List<(string Name, string? Previous)>? changes))
        {
            _ownershipAliasChanges.Add(scope, changes);
        }

        foreach ((string name, OwnershipInfo info) in scope)
        {
            AddOwnedValueToIndex(name, info);
        }
    }

    /// <summary>
    /// Pops an ownership scope, emitting Drop instructions for any remaining alive owned values,
    /// and optionally emitting arena-reset and/or copy-out instructions.
    /// <list type="bullet">
    ///   <item>Copy-type result (Int, Float, Bool): emits RestoreArenaState; returns
    ///     <paramref name="resultTemp"/> unchanged.</item>
    ///   <item>Heap-type result that can be copy-outed (String, List with safe element,
    ///     Closure, ADT with copy-type fields) AND the scope contained alive owned values
    ///     (so there is heap memory worth reclaiming): emits RestoreArenaState followed
    ///     by the appropriate copy-out instruction (CopyOutArena, CopyOutList, or
    ///     CopyOutClosure); returns the new copy-destination temp.</item>
    ///   <item>All other heap types, or heap type with no alive owned values: no arena action;
    ///     returns <paramref name="resultTemp"/> unchanged.</item>
    /// </list>
    /// </summary>
    /// <param name="resultType">The scope result type, used to decide arena action.</param>
    /// <param name="resultTemp">The IR temp holding the scope result (pointer or value).
    ///   Pass -1 if the result temp is unavailable or irrelevant.</param>
    /// <param name="suppressArenaReclaim">When true, pop the scope and emit its drops but perform no
    ///   scope-exit arena reset or copy-out — used by an armed affine-append let whose bound value's
    ///   reservation is reclaimed by the enclosing loop's back-edge reset instead.</param>
    /// <returns>The IR temp to use as the scope result after cleanup.
    ///   For copy-out, this is a newly allocated temp that differs from
    ///   <paramref name="resultTemp"/>. Otherwise it equals <paramref name="resultTemp"/>.</returns>
    private int PopOwnershipScope(
        TypeRef? resultType = null,
        int resultTemp = -1,
        bool suppressArenaReclaim = false)
    {
        if (_collectInferredTraitElaboration)
        {
            PopTrackedOwnershipScope();
            _arenaWatermarks.Pop();
            return resultTemp;
        }

        SkipDropsForResourcesEscapingViaResult(resultTemp);
        bool hadAliveOwned = HasAliveOwnedValuesInCurrentScope();
        resultTemp = MaterializeScopeResultViews(resultType, resultTemp);
        EmitDropsForCurrentScope(resultType);

        var (cursorSlot, endSlot) = _arenaWatermarks.Pop();

        if (suppressArenaReclaim)
        {
            // The armed affine-append let shares the enclosing loop's arena watermark for its bound
            // value's reservation; the TCO back-edge reset reclaims it. No scope-exit arena action.
            PopTrackedOwnershipScope();
            return resultTemp;
        }

        if (resultType is not null)
        {
            int preRestoreEndSlot = NewLocal();

            if (CanArenaReset(resultType)
                || resultTemp >= 0
                    && (IsRuntimeManagedResultTemp(resultTemp)
                        || _reuseResultTemps.Contains(resultTemp)))
            {
                // Copy-type results and independent runtime-managed heap results survive an arena
                // reset. A one-shot post pushed during this scope still keeps the window alive.
                var scopeResetSkipLabel = BeginLivePostsGuard();
                Emit(new IrInst.RestoreArenaState(cursorSlot, endSlot, preRestoreEndSlot));
                Emit(new IrInst.ReclaimArenaChunks(endSlot, preRestoreEndSlot));
                EndLivePostsGuard(scopeResetSkipLabel);
            }
            else if (hadAliveOwned && resultTemp >= 0
                && TryEmitScopeCopyOut(resultType, resultTemp, cursorSlot, endSlot, preRestoreEndSlot, out int copiedResultTemp))
            {
                if (CapabilityGlobalCount == 0)
                {
                    ReleaseCopiedOwnerResults(resultTemp, resultType);
                }

                return copiedResultTemp;
            }
            // else: heap type that cannot be copy-outed, or no owned values to reclaim.
            // No arena action; the caller retains the original result pointer.
        }

        PopTrackedOwnershipScope();
        return resultTemp;
    }

    // An arm returning a pattern binding retains it for the join, so a scope copy-out that replaces the
    // value with its copy releases that retain: a reference-counted original would otherwise keep it.
    // With a capability in the program the copy-out is skipped while a post is pending, leaving the
    // original as the result with its retain, so the release runs on the copy path inside the guard.
    private void ReleaseCopiedRetainedPatternOwnerResult(int resultTemp, TypeRef resultType, bool guardedCopyPath = false)
    {
        if (!RuleSwitches.COPIEDOWNERRESULT
            || guardedCopyPath && !RuleSwitches.GUARDEDOWNERRESULT
            || !_retainedPatternOwnerArmTempsByBody.TryGetValue(_inst, out HashSet<int>? temps)
            || !temps.Contains(resultTemp))
        {
            return;
        }

        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, resultTemp));
        string skipLabel = NewLabel("rc_copied_owner_result_kept");
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, skipLabel));
        Emit(new IrInst.RcDrop(
            resultTemp,
            TcoRuntimeManagedTypeName(resultType),
            OwnerSlot: -1,
            RuntimeManaged: true));
        Emit(new IrInst.Label(skipLabel));
    }

    /// <summary>
    /// Emits the copy-out arm of <see cref="PopOwnershipScope"/> for a heap-type scope result:
    /// arena restore, the kind-appropriate copy-out, chunk reclaim, and — with capabilities in
    /// the program — the live-posts guard. Pops the ownership scope and yields the temp holding
    /// the scope result. Returns false (emitting nothing, popping nothing) when the result type
    /// has no copy-out kind.
    /// </summary>
    private bool TryEmitScopeCopyOut(TypeRef resultType, int resultTemp, int cursorSlot, int endSlot, int preRestoreEndSlot, out int copiedResultTemp)
    {
        var copyOutKind = GetCopyOutKind(resultType, out int staticSizeBytes);
        if (copyOutKind == CopyOutKind.None)
        {
            copiedResultTemp = resultTemp;
            return false;
        }

        // With capabilities in the program the copy-out is conditional on no post being
        // pending; the result routes through a local so the skipped path keeps the
        // original pointer.
        int guardResultSlot = -1;
        string? copySkipLabel = null;
        if (CapabilityGlobalCount > 0)
        {
            guardResultSlot = NewLocal();
            Emit(new IrInst.StoreLocal(guardResultSlot, resultTemp));
            copySkipLabel = BeginLivePostsGuard();
        }

        Emit(new IrInst.RestoreArenaState(cursorSlot, endSlot, preRestoreEndSlot));
        int copyDest = NewTemp();
        bool normalizeToRuntimeOwnership = AllowsAsyncIndependentRcPlacement
            && AllowsOrdinaryRcPlacement
            && copyOutKind is CopyOutKind.Shallow or CopyOutKind.List;
        EmitScopeCopyOutInstruction(
            copyOutKind,
            copyDest,
            resultTemp,
            staticSizeBytes,
            normalizeToRuntimeOwnership,
            resultType);
        if (normalizeToRuntimeOwnership)
        {
            MarkRuntimeManagedTemp(copyDest);
            ReleaseCellTailRetainAfterCopy(copyOutKind, resultType, resultTemp);
        }
        Emit(new IrInst.ReclaimArenaChunks(endSlot, preRestoreEndSlot));
        PopTrackedOwnershipScope();
        if (guardResultSlot >= 0)
        {
            ReleaseCopiedOwnerResults(resultTemp, resultType, guardedCopyPath: true);
            Emit(new IrInst.StoreLocal(guardResultSlot, copyDest));
            EndLivePostsGuard(copySkipLabel);
            int guardedResultTemp = NewTemp();
            Emit(new IrInst.LoadLocal(guardedResultTemp, guardResultSlot));
            if (normalizeToRuntimeOwnership)
            {
                // The guard's two paths yield the copy on one and the original arena pointer on
                // the other, and the temp the caller receives is the one that must carry the
                // ownership fact. Dropping the arena value is a no-op against its immortal header.
                MarkRuntimeManagedTemp(guardedResultTemp);
            }

            copiedResultTemp = guardedResultTemp;
            return true;
        }

        copiedResultTemp = copyDest;
        return true;
    }

    /// <summary>
    /// A scope's result built as an arena cons cell whose tail is a pattern owner's duplicate taken
    /// for the cell (a list matched out of a loop parameter inside the loop's successor): the
    /// reference-counted copy stops at that tail and takes a reference of its own, and the arena cell
    /// never releases anything, so the duplicate is released right after the copy by a marker
    /// promoted together with it.
    /// </summary>
    private void ReleaseCellTailRetainAfterCopy(CopyOutKind copyOutKind, TypeRef resultType, int cellTemp)
    {
        if (RuleSwitches.SCOPECOPYTAILRELEASE
            && copyOutKind == CopyOutKind.List
            && FindLastInstruction(instruction => instruction is IrInst.Alloc allocation && allocation.Target == cellTemp) >= 0
            && ConstructionWordSource(cellTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)) is int tail)
        {
            ReleaseNormalizedPatternOwnerDuplicate(tail, resultType);
        }
    }

    private void EmitScopeCopyOutInstruction(
        CopyOutKind copyOutKind,
        int copyDest,
        int resultTemp,
        int staticSizeBytes,
        bool runtimeManaged,
        TypeRef? resultType = null)
    {
        switch (copyOutKind)
        {
            case CopyOutKind.Shallow when runtimeManaged && resultType is { } nullaryType && IsSoleNullaryConstructorType(nullaryType):
                Emit(new IrInst.AllocAdt(copyDest, Tag: 0, FieldCount: 0, RuntimeManaged: true));
                break;
            case CopyOutKind.Shallow:
                Emit(new IrInst.CopyOutArena(
                    copyDest,
                    resultTemp,
                    staticSizeBytes,
                    RuntimeManaged: runtimeManaged,
                    runtimeManaged
                        ? IrInst.CopyOutPurpose.RcNormalization
                        : IrInst.CopyOutPurpose.ArenaScopeBoundary));
                break;
            case CopyOutKind.List:
                Emit(new IrInst.CopyOutList(
                    copyDest,
                    resultTemp,
                    IrInst.ListHeadCopyKind.Inline,
                    RuntimeManaged: runtimeManaged,
                    runtimeManaged
                        ? IrInst.CopyOutPurpose.RcNormalization
                        : IrInst.CopyOutPurpose.ArenaScopeBoundary));
                break;
        }
    }

    /// <summary>
    /// Returns true if the given type is a copy type safe for arena reset.
    /// Copy types (Int, Float, Bool) don't reference heap memory, so restoring
    /// the heap cursor after computing a copy-type result is always safe.
    /// </summary>
    private bool CanArenaReset(TypeRef type)
    {
        TypeRef pruned = EraseZeroCostTypeRepresentation(type);
        return pruned is TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TRune or TypeRef.TBool or TypeRef.TNever
            || IsOpaqueHandleWord(pruned);
    }

    // A value of an external type with no destructor is a foreign handle the program only passes
    // along: one word that is copied like an integer and needs no release, so an aggregate holding
    // one is placed and copied like one of integers. A resource type (an external type with a
    // destructor) owns what its handle names and stays a heap value with a cleanup.
    private bool IsOpaqueHandleWord(TypeRef pruned)
        => pruned is TypeRef.TOpaque opaque
            && !_externalResourceTypes.ContainsKey(opaque.Name)
            && RuleSwitches.OPAQUEHANDLEWORD;

    /// <summary>
    /// Whether a call's concrete (post-unification) result type is one the runtime-managed drop/copy
    /// machinery (EmitRuntimeManagedChildDrop and friends) can actually walk without crashing — i.e. it
    /// bottoms out, at every level of List/Tuple/ADT nesting, in a type CanArenaReset already treats as
    /// needing no drop, or a heap type the drop switch explicitly recognizes (Str/Bytes/BigInt directly;
    /// List only over a copy-type element, matching CanRuntimeManageOwnedTupleType's own conservative
    /// List handling; Tuple/ADT recursively via CanRuntimeManageOwnedTupleType/CanRuntimeManageAdt).
    /// <see cref="FunctionResultProvenance"/> classifies purely from AST SHAPE at a pre-lowering,
    /// type-agnostic pass (see Lowering.OwnershipProvenance.cs) — a bare constructor/tuple/list literal
    /// arm is always "fresh," regardless of what its field types resolve to — so it cannot itself
    /// distinguish a concretely-typed tuple/list from one still parameterized by an unresolved type
    /// variable (e.g. a generic stdlib helper never called with a concrete element type anywhere in this
    /// program) or by an otherwise-unsupported field type (e.g. a bare function value). This is the
    /// type-aware gate every real consumer of <c>ResultProvenance.RcEligible</c> must run against the
    /// call's actual, unified type before trusting it — the drop machinery has no fallback for a type
    /// shape it does not recognize; it throws.
    /// </summary>
    private bool IsConcretelyRuntimeManageableResultType(TypeRef type)
    {
        var pruned = Prune(type);
        if (CanArenaReset(pruned))
        {
            return true;
        }

        return pruned switch
        {
            TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt => true,
            TypeRef.TList list => CanRuntimeManageTcoListElement(list.Element),
            TypeRef.TTuple tuple => CanRuntimeManageOwnedTupleType(tuple) && !TupleHoldsClosure(tuple),
            TypeRef.TNamedType named =>
                GetOrdinaryHeapLayoutCapability(named).OwnedChildrenDroppable,
            // A closure (TFun) result is deliberately NEVER trusted through this static path, even
            // though a closure is generally safely RC-droppable on its own (its generated __rc_cdrop
            // dropper recursively releases whatever it captured) — FunctionResultProvenance's terminal-
            // arm classifier (ClassifyExpressionProvenance/IsDirectRcConstruction) has no notion of "this
            // function's body IS a fresh lambda expression" (it only recognizes constructor/tuple/list/
            // record literals and builtin-producer calls), so a function whose result is itself a
            // returned closure (e.g. `make n = let text = ... in given ignored -> ...`) always
            // classifies RcEligible=false here — a false negative that, left alone, would only cost the
            // fast static path. But TryResolveKnownFunctionResultOwnership resolving definitively
            // (RcEligible=false, not "unresolved") SUPPRESSES the pre-existing, unrelated, and already-
            // correct dynamic fallback (LowerAppliedClosureCall's needsResultOwnership / runtime
            // ReturnsRuntimeManaged-bit check) at the call site, which is what actually determines
            // ownership for a closure result today. Returning false here keeps every TFun-typed call
            // "unresolved," preserving that untouched, working mechanism exactly as it behaved before
            // this phase (caught by Linux_backend_llvm_runtime_rc_escaping_closure_memory_should_plateau).
            _ => false,
        };
    }

    /// <summary>
    /// True if the type is a resource handle (FileHandle, Socket, Process, …). These are represented
    /// as a scalar i64 fd/HANDLE with no heap payload, so a value of this type survives a TCO
    /// back-edge arena reset trivially (nothing to copy out) and the reset never Drops it — Drop
    /// happens only at scope exit / explicit close. This lets a read loop thread its handle without
    /// blocking the per-iteration reset (e.g. a single-loop file fold stays constant-memory).
    /// </summary>
    private bool IsResourceHandleType(TypeRef type) =>
        Prune(type) is TypeRef.TNamedType named && BuiltinRegistry.IsResourceTypeName(named.Symbol.Name);

    /// <summary>
    /// Determines whether the given type's heap representation can be safely copy-outed
    /// after a RestoreArenaState, and what kind of copy-out is needed.
    /// <para>
    /// Handles:
    /// <list type="bullet">
    ///   <item><b>String (TStr):</b> Shallow copy. Layout is {length:i64, bytes…}; all data
    ///     is inline, no internal pointers. <c>staticSizeBytes</c> is -1 (dynamic).</item>
    ///   <item><b>List (TList):</b> Deep cons-chain copy. Safe when element is a copy type
    ///     (Int, Float, Bool) or TStr. Walks tail pointers to copy entire chain.</item>
    ///   <item><b>Closure (TFun):</b> Closure + env copy. Copies the 24-byte closure struct
    ///     and the env block it references.</item>
    ///   <item><b>ADT (TNamedType):</b> Shallow copy of (1 + fieldCount) * 8 bytes. Safe
    ///     when all fields across all constructors are copy types.</item>
    /// </list>
    /// </para>
    /// </summary>
    private CopyOutKind GetCopyOutKind(TypeRef type, out int staticSizeBytes)
    {
        var pruned = Prune(type);
        switch (pruned)
        {
            case TypeRef.TStr:
                staticSizeBytes = -1; // dynamic: 8 (length word) + string.length
                return CopyOutKind.Shallow;

            case TypeRef.TBytes:
                staticSizeBytes = -1; // dynamic: 8 (length word) + bytes.length
                return CopyOutKind.Shallow;

            case TypeRef.TList list when IsCopyOutSafeElement(list.Element):
                staticSizeBytes = 0; // not used — deep copy at runtime
                return CopyOutKind.List;

            case TypeRef.TFun:
                staticSizeBytes = 0;
                return CopyOutKind.None;

            case TypeRef.TNamedType named:
                return CanCopyOutAdt(named, out staticSizeBytes)
                    ? CopyOutKind.Shallow
                    : CopyOutKind.None;

            default:
                staticSizeBytes = 0;
                return CopyOutKind.None;
        }
    }

    private CopyOutKind GetCallCopyOutKind(
        TypeRef type,
        out int staticSizeBytes,
        out IrInst.ListHeadCopyKind listHeadCopy)
    {
        CopyOutKind kind = GetCopyOutKind(type, out staticSizeBytes);
        listHeadCopy = IrInst.ListHeadCopyKind.Inline;
        if (kind != CopyOutKind.None || Prune(type) is not TypeRef.TList list)
        {
            return kind;
        }

        TypeRef element = Prune(list.Element);
        if (element is TypeRef.TStr)
        {
            listHeadCopy = IrInst.ListHeadCopyKind.String;
            return CopyOutKind.List;
        }
        if (element is TypeRef.TList inner && CanArenaReset(Prune(inner.Element)))
        {
            listHeadCopy = IrInst.ListHeadCopyKind.InnerList;
            return CopyOutKind.List;
        }

        return CopyOutKind.None;
    }

    /// <summary>
    /// A generic callee (its parameter position quantified in its own type scheme) is compiled once
    /// with no static layout for that position, so its own cons cells never carry a runtime-managed
    /// header regardless of what the caller passed in (see <see cref="IsCalleeParameterQuantifiedInScheme"/>).
    /// <see cref="GetCallCopyOutKind"/> only recognizes <c>Str</c> heads and arena-resettable inner
    /// lists; every other element shape — a tuple, another aggregate, <c>Bytes</c>/<c>BigInt</c>, or a
    /// named record/ADT such as the sugar-parameter or token-index pairs the self-hosted parser
    /// threads through a generic <c>reverse</c> — falls through to <see cref="CopyOutKind.None"/> and
    /// the call result then escapes with no normalization at all: the elements a generic list-building
    /// function moves out of its consumed input are never retained, so the caller's own release of
    /// that now-unreferenced input frees memory the returned list still points at. This predicate
    /// mirrors exactly what <see cref="EmitRuntimeManagedTcoDeepCopy"/> can express for one element,
    /// so a caller can fall back to <see cref="EmitRuntimeManagedTcoListDeepCopy"/> — the same
    /// recursive deep-copy machinery already proven for TCO parameter entry normalization — instead of
    /// silently skipping normalization.
    /// </summary>
    private bool CanEmitRuntimeManagedListElementDeepCopy(TypeRef elementType)
    {
        TypeRef pruned = Prune(elementType);
        if (CanArenaReset(pruned))
        {
            return true;
        }

        return pruned switch
        {
            TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt => true,
            TypeRef.TList list => CanEmitRuntimeManagedListElementDeepCopy(list.Element) || IsCopiedClosureListElement(list.Element),
            TypeRef.TTuple tuple => tuple.Elements.All(CanEmitRuntimeManagedListElementDeepCopy),
            TypeRef.TNamedType named => CanCopyOutAdt(named, out _) || CanRuntimeManageTcoAdt(named),
            _ => false,
        };
    }

    /// <summary>
    /// Legacy helper — returns true if the type can be copy-outed via shallow memcpy.
    /// </summary>
    private bool CanCopyOutArena(TypeRef type, out int staticSizeBytes)
    {
        var kind = GetCopyOutKind(type, out staticSizeBytes);
        return kind == CopyOutKind.Shallow;
    }

    /// <summary>
    /// Returns true if a list element type is safe for shallow cons-cell copy-out.
    /// Safe elements are copy types only. Pointer-carrying values such as TStr are
    /// not shallow-copy safe here because copying the cons cells alone would preserve
    /// element references into arena memory that may later be reclaimed.
    /// </summary>
    private bool IsCopyOutSafeElement(TypeRef elementType)
    {
        var pruned = Prune(elementType);
        return CanArenaReset(pruned);
    }

    /// <summary>
    /// Returns true if an ADT type can be safely shallow-copied for arena copy-out.
    /// Requires all constructors to have the same arity (for static-size copy) and
    /// all field types across all constructors to be copy types (inline values, no
    /// heap pointers). Type parameters are substituted with the concrete type arguments
    /// from the instantiated <paramref name="named"/> type.
    /// </summary>
    private bool CanCopyOutAdt(TypeRef.TNamedType named, out int staticSizeBytes)
    {
        OrdinaryHeapLayoutCapability capability =
            GetOrdinaryHeapLayoutCapability(named);
        staticSizeBytes = capability.StaticCopySizeBytes ?? 0;
        return capability.StructuralCopy == OrdinaryHeapStructuralCopyKind.Shallow;
    }

    /// <summary>
    /// Runtime RC supports monomorphic records whose pointer fields can be described by the
    /// type-directed runtime dropper. Constructor freshness is checked separately so an RC record
    /// never captures an arena-owned child. Cyclic and resource-bearing layouts stay on the arena path.
    /// </summary>
    private bool CanRuntimeManageAdt(TypeRef.TNamedType named) =>
        GetOrdinaryHeapLayoutCapability(named).RuntimeRecordAdtSupported;

    private bool CanRuntimeManageOwnedTupleType(TypeRef.TTuple tuple) =>
        IsRuntimeOwnedCopyTupleLayout(tuple);

    private bool TryGetRuntimeManagedListHeadCopy(
        TypeRef elementType,
        out IrInst.ListHeadCopyKind headCopy)
    {
        TypeRef element = Prune(elementType);
        if (CanArenaReset(element))
        {
            headCopy = IrInst.ListHeadCopyKind.Inline;
            return true;
        }

        if (element is TypeRef.TStr)
        {
            headCopy = IrInst.ListHeadCopyKind.String;
            return true;
        }

        if (element is TypeRef.TList inner && CanArenaReset(Prune(inner.Element)))
        {
            headCopy = IrInst.ListHeadCopyKind.InnerList;
            return true;
        }

        headCopy = IrInst.ListHeadCopyKind.Inline;
        return false;
    }

    // Asking about a list of closures is what calls for the second lowering that admits their type.
    private bool CanRuntimeManageTcoListElement(TypeRef elementType) =>
        Prune(elementType) is TypeRef.TFun
            ? ClosureListHeadRuleEnabled && IsClosureDataAdmissible(elementType)
            : GetOrdinaryHeapLayoutCapability(elementType).RuntimeTcoListElementSupported;

    private bool CanRuntimeManagePositionalAdt(TypeRef.TNamedType named) =>
        GetOrdinaryHeapLayoutCapability(named).RuntimePositionalAdtSupported;

    private bool CanRuntimeManageCopyAdt(TypeRef.TNamedType named) =>
        GetOrdinaryHeapLayoutCapability(named).RuntimeCopyAdtSupported;

    private bool CanRuntimeManageGenericCopyAdtConstructorApplication(
        ConstructorSymbol constructor,
        IReadOnlyList<Expr> arguments,
        TypeRef.TNamedType resultType)
    {
        TypeSymbol symbol = resultType.Symbol;
        if (symbol.TypeParameters.Count == 0
            || symbol.Constructors.Count != 1
            || arguments.Count != constructor.Arity
            || BuiltinRegistry.IsResourceTypeName(symbol.Name))
        {
            return false;
        }

        for (int i = 0; i < constructor.Arity; i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, resultType));
            if (CanArenaReset(fieldType))
            {
                continue;
            }

            if (fieldType is not TypeRef.TVar and not TypeRef.TTypeParam
                || arguments[i] is not (Expr.IntLit or Expr.UIntLit or Expr.FloatLit or Expr.BoolLit))
            {
                return false;
            }
        }

        return true;
    }

    private bool CanRuntimeManageFreshHeapChildAdtConstructorApplication(
        ConstructorSymbol constructor,
        IReadOnlyList<Expr> arguments,
        TypeRef.TNamedType resultType)
    {
        if (resultType.Symbol.Constructors.Count != 1
            || arguments.Count != constructor.Arity
            || BuiltinRegistry.IsResourceTypeName(resultType.Symbol.Name)
            || IsResourceBearing(resultType))
        {
            return false;
        }

        bool hasOwnedChild = false;
        for (int i = 0; i < constructor.Arity; i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, resultType));
            if (CanArenaReset(fieldType))
            {
                continue;
            }

            bool supported = fieldType switch
            {
                // A read of the arm/function's own entry-normalized "always-returned" parameter
                // (the resume(Just(text)) shape) is exactly as safe as a fresh producer: entry
                // normalization already forces it onto the RC heap unconditionally before this
                // constructor ever reads it, regardless of what the caller originally passed
                // (IsNormalizedAlwaysReturnedStringParameterRead's own doc). This is narrower than
                // "any Var" — it requires the SAME per-lambda fact LowerLambdaCoreLowerBody's own
                // entry preamble already established for this exact parameter slot.
                TypeRef.TStr => (IsRuntimeRcStringProducer(arguments[i])
                        && IsRuntimeRcClosureCaptureSafeStringProducer(arguments[i]))
                    || IsNormalizedAlwaysReturnedStringParameterRead(arguments[i])
                    || IsPerceusPatternOwnerRead(arguments[i]),
                TypeRef.TBytes => CanMaterializeOwnedBytes(arguments[i]),
                TypeRef.TBigInt => IsRuntimeRcBigIntProducer(arguments[i])
                    && IsRuntimeRcClosureCaptureSafeBigIntProducer(arguments[i]),
                // An inline fresh list literal/cons chain is one way this field can be droppable; a
                // reference to the ENCLOSING TCO loop's own accumulator parameter is another — the
                // same structural fact RetainRuntimeManagedTcoConstructorArguments already keys its
                // (always-firing) retain on. An arbitrary outer-scope Var (e.g. a plain `let values =
                // [40, 2]` the constructor merely reads) is NOT accepted here: nothing retains it, so
                // treating the shell as RC would create an owning reference nobody ever established
                // (Directly_escaping_adt_with_borrowed_list_child_remains_arena_managed).
                TypeRef.TList list => CanRuntimeManageTcoListElement(list.Element)
                    && (IsFreshListConstructionExpression(arguments[i])
                        || IsEnclosingTcoLoopParameterReference(arguments[i])),
                TypeRef.TTuple tuple => arguments[i] is Expr.TupleLit tupleExpression
                    && CanRuntimeManageFreshTupleExpression(tupleExpression, tuple),
                TypeRef.TVar or TypeRef.TTypeParam => IsRuntimeManageableFreshGenericPayload(arguments[i]),
                TypeRef.TFun => IsRuntimeRcOwningClosureExpression(arguments[i]),
                _ => false,
            };
            if (!supported)
            {
                return false;
            }

            hasOwnedChild = true;
        }

        return hasOwnedChild;
    }

    private bool IsRuntimeManageableFreshGenericPayload(Expr expression)
    {
        return IsRuntimeRcStringProducer(expression)
                && IsRuntimeRcClosureCaptureSafeStringProducer(expression)
            || CanMaterializeOwnedBytes(expression)
            || IsRuntimeRcBigIntProducer(expression)
                && IsRuntimeRcClosureCaptureSafeBigIntProducer(expression)
            || IsFreshCopyListExpression(expression)
            || expression is Expr.TupleLit tuple && IsFreshGenericTupleExpression(tuple)
            || ClosureOwnsEscapingCaptures(expression)
            || TryGetEnclosingTcoLoopParameterLocal(expression, out Binding.Local genericListLocal)
                && Prune(genericListLocal.Type) is TypeRef.TList genericList
                && CanArenaReset(Prune(genericList.Element));
    }

    /// <summary>
    /// True when <paramref name="expression"/> is a bare reference to one of the ENCLOSING TCO loop's
    /// own parameter slots — the same structural fact
    /// <see cref="RetainRuntimeManagedTcoConstructorArguments"/> already keys its (always-firing)
    /// per-field retain on. Deliberately narrower than "any Expr.Var": an arbitrary outer-scope
    /// variable a constructor merely reads (e.g. a plain `let values = [40, 2]` used, not moved, into
    /// a constructor) is never retained by anything, so treating a shell built from it as RC would
    /// fabricate an owning reference nobody established
    /// (see Directly_escaping_adt_with_borrowed_list_child_remains_arena_managed).
    /// </summary>
    private bool IsEnclosingTcoLoopParameterReference(Expr expression)
        => TryGetEnclosingTcoLoopParameterLocal(expression, out _);

    private bool TryGetEnclosingTcoLoopParameterLocal(Expr expression, out Binding.Local local)
    {
        if (expression is Expr.Var variable
            && Lookup(variable.Name) is Binding.Local candidate
            && _tcoCtx?.ParamSlots.Contains(candidate.Slot) == true)
        {
            local = candidate;
            return true;
        }

        local = null!;
        return false;
    }

    private bool IsFreshGenericTupleExpression(Expr.TupleLit tuple)
        => tuple.Elements.All(IsFreshGenericAggregateElement);

    private bool IsFreshGenericAggregateElement(Expr expression)
        => IsInlineCopyLiteral(expression)
            || IsRuntimeManageableFreshGenericPayload(expression);

    private static bool IsInlineCopyLiteral(Expr expression)
        => expression is Expr.IntLit or Expr.UIntLit or Expr.FloatLit or Expr.BoolLit;

    private static bool IsFreshCopyListExpression(Expr expression)
        => expression switch
        {
            Expr.ListLit list => list.Elements.All(IsInlineCopyLiteral),
            Expr.Cons cons => IsInlineCopyLiteral(cons.Head) && IsFreshCopyListExpression(cons.Tail),
            _ => false,
        };

    private bool CanRuntimeManageFreshTupleExpression(Expr.TupleLit expression, TypeRef.TTuple tuple)
    {
        if (expression.Elements.Count != tuple.Elements.Count)
        {
            return false;
        }

        for (int i = 0; i < tuple.Elements.Count; i++)
        {
            TypeRef elementType = Prune(tuple.Elements[i]);
            Expr element = expression.Elements[i];
            bool supported = CanArenaReset(elementType) || elementType switch
            {
                TypeRef.TStr => IsRuntimeRcStringProducer(element)
                    && IsRuntimeRcClosureCaptureSafeStringProducer(element),
                TypeRef.TBytes => CanMaterializeOwnedBytes(element),
                TypeRef.TBigInt => IsRuntimeRcBigIntProducer(element)
                    && IsRuntimeRcClosureCaptureSafeBigIntProducer(element),
                TypeRef.TList list => CanRuntimeManageTcoListElement(list.Element)
                    && IsFreshListConstructionExpression(element),
                TypeRef.TTuple child => element is Expr.TupleLit childExpression
                    && CanRuntimeManageFreshTupleExpression(childExpression, child),
                _ => false,
            };
            if (!supported)
            {
                return false;
            }
        }

        return true;
    }

    // A string read out of a pattern owner: the aggregate storing it takes its own protective
    // duplicate (DuplicatePerceusPatternOwnerForAggregate), which is a real retain for a string
    // whatever the pattern root's placement, so the aggregate owns the child and can release it.
    private bool IsPerceusPatternOwnerRead(Expr expression)
        => expression is Expr.Var variable
            && LookupOwnedValue(variable.Name) is { PerceusPatternOwner: true, IsDropped: false };

    // A borrowed string a runtime-managed parent materializes as its own child: a field read out
    // of a local record binding, or a read of a local binding that owns no reference-counted
    // string of its own (a name the arm around the literal binds later included).
    // LowerRuntimeManagedConstructorArgument copies it into an owned string before the parent
    // stores it; an owned string is retained or moved instead, and a literal keeps the parent in
    // the arena, where its static shape is copied out only when it escapes.
    private bool IsMaterializableStringChildRead(Expr expression)
        => expression switch
        {
            Expr.QualifiedVar qualified => Lookup(qualified.Module) is Binding.Local
                && !TryGetTraitMethod(qualified, out _, out _)
                && !_capabilitySymbols.ContainsKey(qualified.Module),
            Expr.Var variable => Lookup(variable.Name) is null or Binding.Local
                && !IsNormalizedAlwaysReturnedStringParameterRead(expression)
                && LookupOwnedValue(variable.Name) is null or { RuntimeManaged: false, PerceusPatternOwner: false }
                    || IsReferenceCountedOwnerPartRead(variable.Name),
            _ => false,
        };

    // A pattern binding aliased to the reference-counted scrutinee it was taken from (a tuple
    // element): the owner releases the string with itself at the end of the arm, so a parent that
    // outlives the arm keeps a string of its own rather than the borrowed one.
    private bool IsReferenceCountedOwnerPartRead(string name)
        => RuleSwitches.OWNERPARTCHILD
            && !string.Equals(ResolveOwnershipAlias(name), name, StringComparison.Ordinal)
            && LookupOwnedValue(name) is { RuntimeManaged: true, PerceusPatternOwner: false, IsDropped: false };

    /// <summary>
    /// A field read out of a local binding — `lexed.diagnostics`, the record-field spelling of the
    /// same value a `match` arm would bind by name. The two spellings reach the child identically
    /// and <see cref="DuplicateRuntimeManagedOwnedValueForTransfer"/> retains both alike, but only
    /// the pattern binding counted as a child an aggregate can own, so the record built from field
    /// reads stayed in the arena holding retained references nothing ever released: 235 KB leaked
    /// per round of a lexer result reassembled into a program record.
    ///
    /// Syntactic on purpose, exactly as the `Var` case beside it is: the parent's own lowering
    /// normalizes or retains whichever form the child turns out to have, so this question is about
    /// the shape of the read and not about a placement that is not settled yet when an escaping
    /// result is classified.
    /// </summary>
    private bool IsLocalRecordFieldRead(Expr expression)
        => expression is Expr.QualifiedVar qualified
            && !_moduleAliases.ContainsKey(qualified.Module)
            && !_capabilitySymbols.ContainsKey(qualified.Module)
            && !TryGetTraitMethod(qualified, out _, out _)
            && Lookup(qualified.Module) is null or Binding.Local or Binding.Scheme or Binding.Env or Binding.EnvScheme;

    private bool CanRuntimeManageFreshOwnedChildExpression(Expr expression, TypeRef type)
    {
        TypeRef childType = Prune(type);
        return CanArenaReset(childType) || childType switch
        {
            TypeRef.TStr => (IsRuntimeRcStringProducer(expression)
                    && IsRuntimeRcClosureCaptureSafeStringProducer(expression))
                || IsNormalizedAlwaysReturnedStringParameterRead(expression)
                || IsPerceusPatternOwnerRead(expression)
                || IsMaterializableStringChildRead(expression),
            TypeRef.TBytes => CanMaterializeOwnedBytes(expression),
            TypeRef.TBigInt => IsRuntimeRcBigIntProducer(expression)
                && IsRuntimeRcClosureCaptureSafeBigIntProducer(expression),
            TypeRef.TList list => CanRuntimeManageTcoListElement(list.Element)
                && (IsFreshListConstructionExpression(expression)
                    || expression is Expr.Var or Expr.Call
                    || IsLocalRecordFieldRead(expression)),
            TypeRef.TTuple tuple => (expression is Expr.TupleLit tupleExpression
                    && CanRuntimeManageFreshTupleExpression(tupleExpression, tuple))
                || IsPerceusPatternOwnerRead(expression),
            TypeRef.TNamedType named => (expression is Expr.RecordLit
                    && IsFreshRuntimeManageableRecordTree(expression))
                || IsFreshTcoOwnedChildAdtConstructorApplication(expression, named)
                || IsFreshRuntimeManageableAdtExpression(expression)
                || IsPerceusPatternOwnerRead(expression),
            TypeRef.TFun => IsRuntimeRcOwningClosureExpression(expression),
            _ => false,
        };
    }

    /// <summary>
    /// Whether <paramref name="expression"/> is a fresh constructor application of the positional,
    /// single-constructor accumulator shape <see cref="CanRuntimeManageTcoOwnedChildAdt"/> recognizes
    /// (a TCO loop's own state record, or any other type with the same shape) — the non-record-syntax
    /// sibling of <see cref="IsFreshRuntimeManageableRecordTree"/>'s record-literal check just above.
    /// Delegates the per-field freshness proof to <see cref="CanRuntimeManageTcoOwnedChildAdtConstructorApplication"/>
    /// rather than re-deriving it, so this and the TCO parameter's own eligibility check can never
    /// disagree on the same constructor application.
    /// </summary>
    private bool IsFreshTcoOwnedChildAdtConstructorApplication(Expr expression, TypeRef.TNamedType named)
    {
        return IsTopCellFreshAdtConstruction(expression, out ConstructorSymbol? constructor, out List<Expr>? arguments, out TypeRef.TNamedType? resultType)
            && constructor is not null
            && arguments is not null
            && resultType is not null
            && string.Equals(resultType.Symbol.Name, named.Symbol.Name, StringComparison.Ordinal)
            && CanRuntimeManageTcoOwnedChildAdtConstructorApplication(constructor, arguments, resultType);
    }

    /// <summary>
    /// A heterogeneous ADT boundary: monomorphic variants may own fresh children supported by the
    /// type-directed runtime dropper. Recursive variants and generic payloads use separate gates.
    /// </summary>
    private bool CanRuntimeManageOwnedChildAdt(TypeRef.TNamedType named) =>
        GetOrdinaryHeapLayoutCapability(named).RuntimeOwnedChildAdtSupported;

    private bool CanRuntimeManageTcoOwnedChildAdt(TypeRef.TNamedType named) =>
        GetOrdinaryHeapLayoutCapability(named).RuntimeTcoOwnedChildAdtSupported;

    private bool CanRuntimeManageOwnedChildAdtConstructorApplication(
        ConstructorSymbol constructor,
        IReadOnlyList<Expr> arguments,
        TypeRef.TNamedType resultType,
        IReadOnlyDictionary<string, bool>? childBindings = null)
    {
        if (!CanRuntimeManageOwnedChildAdt(resultType)
            || arguments.Count != constructor.Arity)
        {
            return false;
        }

        for (int i = 0; i < constructor.Arity; i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, resultType));
            if (!CanRuntimeManageFreshOwnedChildExpression(arguments[i], fieldType)
                && (fieldType is not TypeRef.TNamedType child
                    || !IsRuntimeManagedAdtChildBinding(
                        arguments[i],
                        child.Symbol,
                        childBindings)))
            {
                return false;
            }
        }

        return true;
    }

    private bool CanRuntimeManageTcoOwnedChildAdtConstructorApplication(
        ConstructorSymbol constructor,
        IReadOnlyList<Expr> arguments,
        TypeRef.TNamedType resultType)
    {
        if (!CanRuntimeManageTcoOwnedChildAdt(resultType)
            || arguments.Count != constructor.Arity)
        {
            return false;
        }

        for (int i = 0; i < constructor.Arity; i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, resultType));
            if (!CanRuntimeManageFreshOwnedChildExpression(arguments[i], fieldType))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The first recursive runtime-RC boundary is a monomorphic user ADT whose fields are either
    /// inline copy values or direct references to the same ADT. Constructor freshness is checked
    /// separately so an RC cell can never capture an arena-owned recursive child.
    /// </summary>
    private bool CanRuntimeManageRecursiveCopyAdt(TypeRef.TNamedType named)
    {
        TypeSymbol symbol = named.Symbol;
        if (symbol.IsBuiltin
            || symbol.TypeParameters.Count > 0
            || symbol.Constructors.Count == 0
            || BuiltinRegistry.IsResourceTypeName(symbol.Name)
            || IsResourceBearing(named))
        {
            return false;
        }

        bool recursive = false;
        foreach (ConstructorSymbol constructor in symbol.Constructors)
        {
            for (int i = 0; i < constructor.Arity; i++)
            {
                TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, named));
                if (CanArenaReset(fieldType))
                {
                    continue;
                }

                if (fieldType is not TypeRef.TNamedType child
                    || !string.Equals(child.Symbol.Name, symbol.Name, StringComparison.Ordinal))
                {
                    return false;
                }

                recursive = true;
            }
        }

        return recursive;
    }

    private bool CanRuntimeManageRecursiveAdtConstructorApplication(
        ConstructorSymbol constructor,
        IReadOnlyList<Expr> arguments,
        TypeRef.TNamedType resultType,
        IReadOnlyDictionary<string, bool>? childBindings = null)
    {
        if (!CanRuntimeManageRecursiveCopyAdt(resultType) || arguments.Count != constructor.Arity)
        {
            return false;
        }

        for (int i = 0; i < constructor.Arity; i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, resultType));
            if (CanArenaReset(fieldType))
            {
                continue;
            }

            if (!IsFreshRecursiveChild(arguments[i], fieldType, resultType.Symbol)
                && !IsRuntimeManagedAdtChildBinding(
                    arguments[i],
                    resultType.Symbol,
                    childBindings))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsRuntimeManagedAdtChildBinding(
        Expr expression,
        TypeSymbol expectedType,
        IReadOnlyDictionary<string, bool>? childBindings = null)
    {
        if (expression is not Expr.Var variable
            || childBindings is null
            || !childBindings.ContainsKey(variable.Name)
            || LookupOwnedValue(variable.Name) is not { RuntimeManaged: true, IsDropped: false, Type: not null } info
            || Prune(info.Type) is not TypeRef.TNamedType named)
        {
            return false;
        }

        return string.Equals(named.Symbol.Name, expectedType.Name, StringComparison.Ordinal);
    }

    // A child field of a fresh self-recursive cell: a fresh constructor tree, or a call to a known
    // function whose compiled result is a reference-counted value of the same type, or a self call
    // of a function that builds its result on the reference-counted heap on every path, which the
    // cell takes over as it is.
    private bool IsFreshRecursiveChild(Expr expression, TypeRef fieldType, TypeSymbol expectedType)
    {
        if (IsFreshConstructorTree(expression, expectedType))
        {
            return true;
        }

        if (!RecursiveCellFreshChildRuleEnabled
            || expression is not Expr.Call call
            || Prune(fieldType) is not TypeRef.TNamedType named
            || !string.Equals(named.Symbol.Name, expectedType.Name, StringComparison.Ordinal))
        {
            return false;
        }

        if (IsFreshSelfProducerCall(call))
        {
            return true;
        }

        List<Expr> callArguments = [];
        Expr root = CollectCallArgs(call, callArguments);
        if (!IsDirectRuntimeManagedFunctionCall(root, callArguments.Count, named))
        {
            return false;
        }

        NoteCountedRecursiveChild();
        return true;
    }

    private bool IsFreshConstructorTree(Expr expression, TypeSymbol expectedType)
    {
        bool result = IsFreshConstructorTreeCore(expression, expectedType);
        return result;
    }

    // Routed through the shared IsTopCellFreshAdtConstruction terminal
    // check (Lowering.TopCellFreshness.cs) instead of an independent CollectCallArgs walk, so this and
    // IsFreshRuntimeManageableAdtExpression/ProducesFreshRuntimeManageableAdt can never drift apart on
    // what counts as a direct constructor application. No control-flow transparency here by design (a
    // field is only a fresh constructor tree if it is DIRECTLY a construction, not an if/match — a
    // caller that needs the escape-position transparency uses CollectFreshEscapeTerminals first): the
    // recursion below only descends into a matched constructor's own non-arena-resettable fields of the
    // SAME expected (self-recursive) type.
    private bool IsFreshConstructorTreeCore(Expr expression, TypeSymbol expectedType)
    {
        if (!IsTopCellFreshAdtConstruction(expression, out ConstructorSymbol? constructor, out List<Expr>? arguments, out TypeRef.TNamedType? resultType)
            || constructor is null
            || arguments is null
            || resultType is null
            || !string.Equals(constructor.ParentType, expectedType.Name, StringComparison.Ordinal))
        {
            return false;
        }

        for (int i = 0; i < constructor.Arity; i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, resultType));
            if (!CanArenaReset(fieldType) && !IsFreshRecursiveChild(arguments[i], fieldType, expectedType))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsFreshRuntimeManageableRecordTree(Expr expression)
    {
        if (!TryDescribeConstructorExpression(
                expression,
                out ConstructorSymbol? constructor,
                out List<Expr>? arguments,
                out TypeRef.TNamedType? resultType)
            || expression is not Expr.RecordLit
            || constructor is null
            || arguments is null
            || resultType is null
            || !CanRuntimeManageAdt(resultType))
        {
            return false;
        }

        for (int i = 0; i < constructor.Arity; i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, resultType));
            if (!CanRuntimeManageFreshOwnedChildExpression(arguments[i], fieldType))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Owned child fields must be fresh runtime-managed producers or explicitly tracked
    /// runtime-managed record bindings. Existing bindings are moved or duplicated by
    /// <see cref="PrepareRuntimeManagedAdtChildArguments"/>.
    /// </summary>
    private bool CanRuntimeManageConstructorApplication(
        ConstructorSymbol constructor,
        IReadOnlyList<Expr> arguments,
        TypeRef.TNamedType resultType,
        IReadOnlyDictionary<string, bool>? childBindings = null)
    {
        if (!CanRuntimeManageAdt(resultType))
        {
            return false;
        }

        for (int i = 0; i < constructor.Arity; i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, resultType));
            if (!CanRuntimeManageFreshOwnedChildExpression(arguments[i], fieldType)
                && (fieldType is not TypeRef.TNamedType child
                    || !IsRuntimeManagedAdtChildBinding(
                        arguments[i],
                        child.Symbol,
                        childBindings)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Returns true if an ADT can be safely DEEP-copied out of the arena — a self-contained clone with
    /// no pointer back into the reclaimable region. Unlike <see cref="CanCopyOutAdt"/> (a flat memcpy,
    /// copy-type fields only) this permits pointer fields as long as every one is itself deep-copyable:
    /// a copy type, a String/Bytes, a List of deep-copyable-by-<see cref="EmitDeepCopy"/> elements, or
    /// another non-resource deep-copyable ADT.
    /// Excludes closures (env may share/own resources), BigInt (no ADT-field deep-copy path), and
    /// resource-bearing types (an fd must never be duplicated). Used to let a TCO loop threading a
    /// fixed-shape pointer-bearing accumulator (e.g. fannkuch's <c>State(perm, count)</c>) reset: the
    /// deep clone breaks any tail-sharing with the previous accumulator, so it is fixed-watermark safe.
    /// </summary>
    private bool CanDeepCopyOutAdt(TypeRef.TNamedType named) =>
        GetOrdinaryHeapLayoutCapability(named).ArenaDeepCopySupported;

    // True if a value of this type can be deep-copied into a self-contained clone (no pointer back into
    // the reclaimable arena) — the condition for carrying it across the reset at the fixed watermark.
    private bool IsDeepCopyOutSafeType(TypeRef type) =>
        GetOrdinaryHeapLayoutCapability(type).ArenaDeepCopySupported;

    /// <summary>
    /// Resolves a constructor field type by substituting type parameters with their
    /// concrete type arguments, then pruning any remaining type variables.
    /// </summary>
    private TypeRef ResolveFieldType(TypeRef fieldType, Dictionary<TypeParameterSymbol, TypeRef>? typeParamMap)
    {
        var pruned = Prune(fieldType);
        if (typeParamMap is null)
        {
            return pruned;
        }

        // Substitute recursively, not just at the top level: a recursive ADT field such as MapTree's
        // `MapTree(K, V)` subtrees must become MapTree(Str, Int) so a synthesized deep-copier recognises
        // it as the self type and deep-copies its key/value fields, rather than leaving them as
        // type-parameter passthroughs (which leaves a string key shallow-copied → dangling past a reset).
        switch (pruned)
        {
            case TypeRef.TTypeParam tp:
                return typeParamMap.TryGetValue(tp.Symbol, out var concrete) ? Prune(concrete) : pruned;
            case TypeRef.TNamedType named when named.TypeArgs.Count > 0:
                return named with { TypeArgs = named.TypeArgs.Select(a => ResolveFieldType(a, typeParamMap)).ToList() };
            case TypeRef.TList list:
                return new TypeRef.TList(ResolveFieldType(list.Element, typeParamMap));
            case TypeRef.TTuple tuple:
                return new TypeRef.TTuple(tuple.Elements.Select(e => ResolveFieldType(e, typeParamMap)).ToList());
            case TypeRef.TFun funType:
                return new TypeRef.TFun(ResolveFieldType(funType.Arg, typeParamMap), ResolveFieldType(funType.Ret, typeParamMap));
            default:
                return pruned;
        }
    }

    /// <summary>
    /// Returns true if the given type can be copy-outed safely after a TCO arena reset,
    /// and determines the appropriate copy-out kind and IR instruction parameters.
    /// <para>
    /// Safe types for TCO copy-out:
    /// <list type="bullet">
    ///   <item><b>String (TStr):</b> Shallow copy — self-contained, no internal heap pointers.</item>
    ///   <item><b>List with copy-type element (TList where element is Int/Float/Bool):</b>
    ///     Copy only the top cons cell (16 bytes) with inline head value; the tail remains in pre-watermark memory.</item>
    ///   <item><b>List with string element (TList(TStr)):</b>
    ///     Copy only the top cons cell; the string head value is also copied, while the tail remains in pre-watermark memory.</item>
    ///   <item><b>List with inner-list element (TList(TList(copy-type))):</b>
    ///     Copy only the top cons cell; the inner-list head value is deep-copied, while the tail remains in pre-watermark memory.</item>
    ///   <item><b>ADT (TNamedType):</b> Shallow copy when all fields are copy types.</item>
    /// </list>
    /// </para>
    /// </summary>
    /// <summary>
    /// Emits the copy-out instruction for a single TCO back-edge heap argument,
    /// dispatching on the <see cref="CopyOutKind"/> classified by
    /// <see cref="GetTcoCopyOutKind"/>. Used by both phases of the two-pass
    /// back-edge copy-out (up to scratch above the cursor, then down to the
    /// watermark). <paramref name="kind"/> must not be <see cref="CopyOutKind.None"/>.
    /// </summary>
    private void EmitTcoCopyOut(CopyOutKind kind, int destTemp, int srcTemp, int staticSizeBytes, IrInst.ListHeadCopyKind listHeadCopy)
    {
        switch (kind)
        {
            case CopyOutKind.Shallow:
                Emit(new IrInst.CopyOutArena(
                    destTemp,
                    srcTemp,
                    staticSizeBytes,
                    RuntimeManaged: false,
                    IrInst.CopyOutPurpose.ArenaTcoCompaction));
                break;
            case CopyOutKind.List:
                Emit(new IrInst.CopyOutList(
                    destTemp,
                    srcTemp,
                    listHeadCopy,
                    RuntimeManaged: false,
                    IrInst.CopyOutPurpose.ArenaTcoCompaction));
                break;
            case CopyOutKind.TcoListCell:
                Emit(new IrInst.CopyOutTcoListCell(
                    destTemp,
                    srcTemp,
                    listHeadCopy,
                    IrInst.CopyOutPurpose.ArenaTcoCompaction));
                break;
            default:
                throw new System.InvalidOperationException($"EmitTcoCopyOut called with non-copyable kind {kind}.");
        }
    }

    /// <summary>
    /// Emits IR producing a DEEP copy of <paramref name="temp"/> (a value of
    /// <paramref name="type"/>) and returns the new temp. Scalars pass through; strings/bytes,
    /// supported lists and closures use the existing copy-out primitives; tuples are rebuilt with
    /// each element deep-copied. Recursive multi-constructor ADTs are step 1b (synthesized
    /// recursive copiers) — for now they fall back to a shallow reference, which is still a valid
    /// equal value for the (immutable) result and only matters once this is wired into an arena
    /// reset. Shared foundation for in-place reuse (#2 fallback) and parallel result copy-out (#5).
    /// </summary>
    private int EmitDeepCopy(
        int temp,
        TypeRef type,
        IrInst.CopyOutPurpose purpose = IrInst.CopyOutPurpose.IndependentClone)
    {
        TypeRef pruned = DeepCopyRepresentation(type);
        switch (pruned)
        {
            case TypeRef.TStr:
            case TypeRef.TBytes:
                {
                    int dest = NewTemp();
                    Emit(new IrInst.CopyOutArena(
                        dest,
                        temp,
                        -1,
                        RuntimeManaged: false,
                        purpose));
                    return dest;
                }

            case TypeRef.TTuple tup:
                {
                    int dest = NewTemp();
                    Emit(new IrInst.Alloc(dest, tup.Elements.Count * 8));
                    for (int i = 0; i < tup.Elements.Count; i++)
                    {
                        int field = NewTemp();
                        Emit(new IrInst.LoadMemOffset(field, temp, i * 8));
                        int copied = EmitDeepCopy(field, tup.Elements[i], purpose);
                        Emit(new IrInst.StoreMemOffset(dest, i * 8, copied));
                    }

                    return dest;
                }

            case TypeRef.TList list:
                return EmitListDeepCopy(temp, list, purpose);

            case TypeRef.TFun:
                {
                    int dest = NewTemp();
                    Emit(new IrInst.CopyOutClosure(
                        dest,
                        temp,
                        RuntimeManaged: false,
                        purpose));
                    return dest;
                }

            case TypeRef.TNamedType named when !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name):
                return EmitAdtDeepCopy(temp, named);

            default:
                // Scalars (Int/Float/Bool/UInt) pass through inline; resource ADTs stay shallow.
                return temp;
        }
    }

    /// <summary>
    /// The list arm of <see cref="EmitDeepCopy"/>: copy-type/String/inner-list heads use the
    /// CopyOutList primitive; other deep-copyable elements go through the synthesized
    /// recursive list copier; unsupported element types stay shallow.
    /// </summary>
    private int EmitListDeepCopy(
        int temp,
        TypeRef.TList list,
        IrInst.CopyOutPurpose purpose = IrInst.CopyOutPurpose.IndependentClone)
    {
        TypeRef elemPruned = DeepCopyRepresentation(list.Element);
        if (CanArenaReset(elemPruned))
        {
            int dest = NewTemp();
            Emit(new IrInst.CopyOutList(
                dest,
                temp,
                IrInst.ListHeadCopyKind.Inline,
                RuntimeManaged: false,
                purpose));
            return dest;
        }

        if (elemPruned is TypeRef.TStr)
        {
            int dest = NewTemp();
            Emit(new IrInst.CopyOutList(
                dest,
                temp,
                IrInst.ListHeadCopyKind.String,
                RuntimeManaged: false,
                purpose));
            return dest;
        }

        if (elemPruned is TypeRef.TList inner && CanArenaReset(Prune(inner.Element)))
        {
            int dest = NewTemp();
            Emit(new IrInst.CopyOutList(
                dest,
                temp,
                IrInst.ListHeadCopyKind.InnerList,
                RuntimeManaged: false,
                purpose));
            return dest;
        }

        if (IsDeepCopyOutSafeType(elemPruned))
        {
            // Deep-copyable element (fixed-shape ADT / tuple / nested list): a synthesized
            // recursive list copier clones every cell and deep-copies every head, so the
            // result shares nothing with the source (fixed-watermark safe).
            var listLabel = SynthesizeListDeepCopier(elemPruned);
            int listEnvPtr = NewTemp();
            Emit(new IrInst.Alloc(listEnvPtr, 8));
            int listCopier = NewTemp();
            Emit(new IrInst.MakeClosure(listCopier, listLabel, listEnvPtr, 8));
            Emit(new IrInst.StoreMemOffset(listEnvPtr, 0, listCopier));
            int listResult = NewTemp();
            Emit(new IrInst.CallClosure(listResult, listCopier, temp));
            MarkDeepCopierArgumentBorrowed(list);
            return listResult;
        }

        return temp; // unsupported element type: shallow (step 1b)
    }

    // A synthesized deep copier reads its argument and returns a copy sharing nothing with it, so the
    // call only borrows the argument: lifetime placement gives it no compensating duplicate of an
    // owner that stays live past the call, which nothing would release.
    private void MarkDeepCopierArgumentBorrowed(TypeRef type)
    {
        if (RuleSwitches.DEEPCOPYBORROW
            && IsDeepCopyOutSafeType(type)
            && _inst[^1] is IrInst.CallClosure emitted)
        {
            _borrowedArgumentCalls.Add(emitted);
        }
    }

    /// <summary>
    /// The non-resource ADT arm of <see cref="EmitDeepCopy"/>.
    /// </summary>
    private int EmitAdtDeepCopy(int temp, TypeRef.TNamedType named)
    {
        // Recursive multi-constructor ADTs (e.g. MapTree) are deep-copied by a synthesized
        // per-type recursive copier closure. Resource types (Socket/FileHandle/...) are
        // never copied — duplicating an fd/handle is wrong — so they fall through to shallow.
        var label = TrySynthesizeAdtCopier(named);
        if (label is null)
        {
            return temp; // unsupported (empty type / mutual-recursion cycle): shallow
        }

        // Build the copier closure at this site and tie its self-reference knot:
        // env[0] = the closure itself, so the function body can recurse via LoadEnv(0).
        int envPtr = NewTemp();
        Emit(new IrInst.Alloc(envPtr, 8));
        int copier = NewTemp();
        Emit(new IrInst.MakeClosure(copier, label, envPtr, 8));
        Emit(new IrInst.StoreMemOffset(envPtr, 0, copier));
        int result = NewTemp();
        Emit(new IrInst.CallClosure(result, copier, temp));
        MarkDeepCopierArgumentBorrowed(named);
        return result;
    }

    private readonly Dictionary<string, string> _adtCopierLabels = new(StringComparer.Ordinal);
    private readonly HashSet<string> _adtCopierInProgress = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _closureDropperLabels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _runtimeManagedClosureDropperLabels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _runtimeManagedClosureNormalizerLabels = new(StringComparer.Ordinal);

    private enum ClosureNormalizerCapture
    {
        Normalized,
        NormalizedClosure,
        NewlyNormalizedClosure,
        NormalizedUncovered,
        NormalizedForResultCopy,
        Shared,
        Rejected,
    }

    private bool TryLookupCaptureBindings(IReadOnlyList<string> captures, out List<Binding> bindings)
    {
        bindings = [];
        foreach (string capture in captures)
        {
            if (Lookup(capture) is not { } binding)
            {
                return false;
            }

            bindings.Add(binding);
        }

        return true;
    }

    private void AttachRuntimeManagedClosureNormalizer(string closureLabel, IReadOnlyList<string> captures, IReadOnlyList<int>? recordOffsets = null)
    {
        _closureLabelCoverage[closureLabel] = ClosureCoverageDependencies(closureLabel, captures);
        RecordClosureCapturesHoldNoClosure(closureLabel, captures);
        if (!TryLookupCaptureBindings(captures, out List<Binding> bindings))
        {
            return;
        }

        bool capturesSelf = CopiesCapturedSelfClosure && bindings.Any(binding => binding is Binding.Self) && !OwnsCapturedOwnNames(captures, bindings);
        bool capturesEvidence = captures.Any(name => _borrowedTraitDictionaryBindings.Contains(name)
            || _traitDictionaryParameterMetadata.ContainsKey(name)
            || _selectedTraitMethodBindings.Contains(name));
        List<(int EnvOffset, TypeRef Type)> normalizableCaptures = [];
        List<int> sharedCaptureOffsets = [.. recordOffsets ?? []];
        bool coversEveryCapture = true;
        List<TypeRef> capturedFunctionTypes = [];
        List<TypeRef> newlyNormalizedFunctionTypes = [];
        bool resultCopyOnly = false;
        for (int index = 0; index < bindings.Count; index++)
        {
            TypeRef type = EvidenceThunkCaptureType(captures[index], bindings[index]);
            switch (ClassifyClosureNormalizerCapture(captures[index], bindings[index], type, capturesSelf, capturesEvidence))
            {
                case ClosureNormalizerCapture.Rejected:
                    TraceRejectedNormalizerCapture(closureLabel, captures[index], type);
                    NotePlansWithoutNormalizer(closureLabel, captures, bindings, capturesSelf || capturesEvidence);
                    return;
                case ClosureNormalizerCapture.Shared:
                    sharedCaptureOffsets.Add(index * 8);
                    coversEveryCapture &= IsKeptResource(captures[index]) || IsTopLevelFunctionSharedByOwnedPost(captures[index], bindings[index], type);
                    continue;
                case ClosureNormalizerCapture.NormalizedForResultCopy:
                    resultCopyOnly = true;
                    break;
                case ClosureNormalizerCapture.NormalizedUncovered:
                    coversEveryCapture = false;
                    break;
                case ClosureNormalizerCapture.NewlyNormalizedClosure:
                    newlyNormalizedFunctionTypes.Add(CapturedFunctionType(type));
                    capturedFunctionTypes.Add(CapturedFunctionType(type));
                    break;
                case ClosureNormalizerCapture.NormalizedClosure:
                    capturedFunctionTypes.Add(type);
                    break;
            }

            normalizableCaptures.Add((index * 8, type));
        }

        if (resultCopyOnly)
        {
            NoteResultCopyNormalizerPlan(closureLabel, normalizableCaptures, sharedCaptureOffsets, capturedFunctionTypes, coversEveryCapture && newlyNormalizedFunctionTypes.Count == 0);
            return;
        }

        if (normalizableCaptures.Count > 0)
        {
            SynthesizeRuntimeManagedClosureNormalizer(closureLabel, normalizableCaptures, sharedCaptureOffsets);
            RecordClosureNormalizerCoverage(closureLabel, coversEveryCapture, capturedFunctionTypes, newlyNormalizedFunctionTypes);
        }
    }

    private void NotePlansWithoutNormalizer(string closureLabel, IReadOnlyList<string> captures, List<Binding> bindings, bool capturesSelfOrEvidence)
    {
        NoteHolderClosurePlan(closureLabel, captures, bindings, capturesSelfOrEvidence);
        NoteCapturedClosureOfDeclinedTypePlan(closureLabel, captures, bindings, capturesSelfOrEvidence);
    }

    // The capture a label the coverage promised a copier for was refused one for, in a lowering that
    // relies on the admissions.
    private void TraceRejectedNormalizerCapture(string closureLabel, string capture, TypeRef type)
    {
        if (_closureLabelFacts is not null
            && _closureLabelCoverage[closureLabel] is not null
            && Environment.GetEnvironmentVariable("ASHES_CLOSURE_DATA_TRACE") is not null)
        {
            Console.Error.WriteLine($"closure-data no copier: {closureLabel} captures {capture}: {Pretty(type)}");
        }
    }

    private ClosureNormalizerCapture ClassifyClosureNormalizerCapture(string name, Binding binding, TypeRef type, bool capturesSelf, bool capturesEvidence)
    {
        if ((capturesSelf || capturesEvidence)
            && LookupOwnedValue(name) is { IsResource: true } or { IsResourceBearing: true })
        {
            return ClosureNormalizerCapture.Rejected;
        }

        // The packed dictionary and its projected methods occupy separate capture slots.
        // Normalize each so its lifetime follows the copied closure.
        if (type is TypeRef.TTuple && _traitDictionaryParameterMetadata.ContainsKey(name))
        {
            return ClosureNormalizerCapture.NormalizedUncovered;
        }

        if (capturesSelf && binding is Binding.Self)
        {
            return ClosureNormalizerCapture.Normalized;
        }

        if (capturesEvidence && type is TypeRef.TFun || !capturesSelf && IsHandedOverClosureCapture(name, type))
        {
            return ClosureNormalizerCapture.NormalizedClosure;
        }

        if (!capturesSelf && (CanRuntimeNormalizeClosureCapture(type) || IsContractClosureCapture(type) || IsStaticFunctionCapture(name, binding, type) || IsRetainableClosureHolder(type) || Prune(type) is TypeRef.TResourceKeeper))
        {
            return ClosureNormalizerCapture.Normalized;
        }

        // A captured closure of a type admitted to reference-counted data is copied as the closure
        // capturing it is: retained when it is reference-counted, otherwise copied through its own
        // normalizer, and released by the dropper. One of an open type (`f: a -> b` in the stage of
        // `let app f x = f(x)` applied inside a generic function) is judged as the label's coverage
        // judges it: refused here, the label lacked the bit its coverage promised, and every
        // admission of the program was given up for it (GRC_NO_OPENCAPTUREDCLOSURENORMALIZE).
        if (!capturesSelf
            && CapturedClosureNormalizeEnabled
            && (type is TypeRef.TFun
                ? IsClosureTypeAdmitted(type) || IsOpenCapturedClosureTypeAdmitted(type)
                : IsListOfOpenAdmittedClosures(type)))
        {
            return ClosureNormalizerCapture.NewlyNormalizedClosure;
        }

        // A captured closure bound to a let of a lambda literal whose every closure has a complete
        // counted copy by itself is copied the same way, whatever its type's admission.
        if (!capturesSelf && !capturesEvidence && CapturedClosureNormalizeEnabled && IsSoundLetLiteralCapture(binding, type))
        {
            return ClosureNormalizerCapture.Normalized;
        }

        bool sharedByOwnedPost = !capturesSelf && !capturesEvidence && IsTopLevelFunctionSharedByOwnedPost(name, binding, type);
        if (!capturesSelf && !sharedByOwnedPost && IsResultCopyOnlyCapture(name, binding, type))
        {
            return ClosureNormalizerCapture.NormalizedForResultCopy;
        }

        return sharedByOwnedPost ? ClosureNormalizerCapture.Shared : ClassifyUnspecializedCapture(name, type, capturesSelf, capturesEvidence);
    }

    // The classification of a capture no closure-specific branch claimed. A word-level foreign
    // value and a bare function value share their word with the environment; any other capture
    // that can hold a heap pointer is deep-copied into the copy's own value; the standing rule
    // then decides what is left — shared when the closure itself, trait evidence, or a kept
    // resource holds it, refused (no normalizer synthesized) otherwise.
    private ClosureNormalizerCapture ClassifyUnspecializedCapture(string name, TypeRef type, bool capturesSelf, bool capturesEvidence)
    {
        if (Prune(type) is TypeRef.TOpaque or TypeRef.TPtr or TypeRef.TRow or TypeRef.TCapability)
        {
            // A word-level foreign value — an external handle, a pointer, a row or a capability —
            // names state this environment cannot own a copy of: the capture shares the word
            // itself. A resource handle's close belongs to its declared destructor machinery, not
            // to this environment.
            return ClosureNormalizerCapture.Shared;
        }

        if (RuleSwitches.RESOURCEHANDLESHARE
            && Prune(type) is TypeRef.TNamedType named
            && BuiltinRegistry.IsResourceTypeName(named.Symbol.Name))
        {
            // A single-word external handle — a file, socket, process or join handle — is a scalar
            // word that is never a counted cell: its packed bits (a descriptor number beside a close
            // count) drift into the reference-counted reservation as a loop keeps opening and closing
            // the same number, and a representation test would then duplicate a header that does not
            // exist. The capture shares the word as it stands; the close belongs to the declared
            // destructor machinery — the resource keeper binding this environment already owns.
            return ClosureNormalizerCapture.Shared;
        }

        // The two rules below hold for a closure written inside a coroutine body (the body itself or
        // a function nested in it), whose environment is built in the arena a coroutine loop resets
        // every round. A closure written anywhere else has no such reset and keeps the standing rule at
        // the end: a copier over a capture of a type nothing admits (a function of an open type, an
        // open variable, a list of closures, a non-regular state) makes copies whose captures no
        // release follows (GRC_NO_COROUTINEHEAPCAPTURECOPY applies neither rule anywhere).
        bool copiesHeapCaptures = RuleSwitches.COROUTINEHEAPCAPTURECOPY && WrittenInsideCoroutineBody;
        if (copiesHeapCaptures && Prune(type) is TypeRef.TFun)
        {
            // A captured function value is normalized into a counted copy of the closure it names,
            // released by the copy's dropper: the captured value may itself live on the counted
            // heap (a factory result handed in as a parameter), and a raw shared word would leave
            // that cell to its original owner's release while the copy still points at it. The
            // copy runs the closure's own normalizer, so its environment's captures normalize too.
            // Without the rule the capture shares its word with the environment as it stands.
            return RuleSwitches.FUNCCAPTURENORMALIZE
                ? ClosureNormalizerCapture.Normalized
                : ClosureNormalizerCapture.Shared;
        }

        if (copiesHeapCaptures && !capturesSelf && !CanArenaReset(Prune(type)))
        {
            // A type that can hold a heap pointer is deep-copied into the copy's own value: a
            // byte-copied environment would share the pointed-to cells with the source, which the
            // per-round arena reset reclaims. Decided without the admission facts, so a record
            // with a closure field or an unadmitted aggregate normalizes like any other heap
            // capture.
            return ClosureNormalizerCapture.Normalized;
        }

        return capturesSelf || capturesEvidence && type is TypeRef.TVar || IsKeptResource(name)
            ? ClosureNormalizerCapture.Shared
            : ClosureNormalizerCapture.Rejected;
    }

    private bool IsOpenCapturedClosureTypeAdmitted(TypeRef type)
        => !_refusesOpenCaptures
            && RuleSwitches.OPENCAPTUREDCLOSURENORMALIZE
            && IsCapturedClosureTypeAdmitted(type);

    // A label covers every capture when each is normalized into a value the copy owns; a captured
    // closure only when its function type is admitted to reference-counted data, decided once the
    // whole program's labels are known.
    private void RecordClosureNormalizerCoverage(
        string closureLabel,
        bool coversEveryCapture,
        List<TypeRef> capturedFunctionTypes,
        List<TypeRef> newlyNormalizedFunctionTypes)
    {
        if (coversEveryCapture && EnvironmentOwnedWhenCopiedBitEnabled)
        {
            _environmentOwnedWhenCopiedLabels.Add(closureLabel);
            _closureLabelCapturedFunctionTypes[closureLabel] = capturedFunctionTypes;
        }

        if (newlyNormalizedFunctionTypes.Count > 0)
        {
            _closureLabelNewlyNormalizedFunctionTypes[closureLabel] = newlyNormalizedFunctionTypes;
            if (!newlyNormalizedFunctionTypes.TrueForAll(IsClosureTypeAdmitted))
            {
                _openCaptureCopierLabels.Add(closureLabel);
            }
        }
    }

    private readonly Dictionary<string, List<TypeRef>> _closureLabelNewlyNormalizedFunctionTypes = new(StringComparer.Ordinal);

    private static bool CapturedClosureNormalizeEnabled
        => RuleSwitches.CAPTUREDCLOSURENORMALIZE;

    // A label whose closures' reference-counted copies hold no arena pointer: its normalizer
    // copies every capture, a captured closure's type being admitted to reference-counted data.
    private bool IsEnvironmentOwnedWhenCopiedLabel(string label)
        => _environmentOwnedWhenCopiedLabels.Contains(label)
            && (!_closureLabelCapturedFunctionTypes.TryGetValue(label, out List<TypeRef>? functions)
                || functions.All(IsCapturedClosureTypeAdmitted));

    // A label whose normalizer an existing reference-counted copy rule may run: one that copies no
    // captured closure the captured-closure rule added, or whose captured closures are admitted.
    private bool HasSoundClosureNormalizer(string label)
        => _runtimeManagedClosureNormalizerLabels.ContainsKey(label)
            && !_runTimeDecidedNormalizerLabels.Contains(label)
            && !AppliedResultMayBorrowEnvironment(label)
            && (!_closureLabelNewlyNormalizedFunctionTypes.TryGetValue(label, out List<TypeRef>? functions)
                || functions.All(IsClosureTypeAdmitted));

    // Labels whose normalizer copies every capture into a value the copy owns and whose dropper
    // releases them; one capturing other closures carries the environment-owned-when-copied bit only
    // when those closures' types are admitted (IsEnvironmentOwnedWhenCopiedLabel).
    private readonly HashSet<string> _environmentOwnedWhenCopiedLabels = new(StringComparer.Ordinal);

    private static bool EnvironmentOwnedWhenCopiedBitEnabled
        => RuleSwitches.ENVOWNEDBIT;

    private static bool CopiesCapturedSelfClosure
        => RuleSwitches.CLOSURECAPTURECOPY;

    // A captured list of heap values is copied cell by cell with its heads, as a loop's list is.
    private static bool ListCaptureNormalizeEnabled
        => RuleSwitches.LISTCAPTURENORMALIZE;

    private bool CanRuntimeNormalizeClosureCapture(TypeRef type)
    {
        TypeRef captureType = Prune(type);
        return captureType switch
        {
            TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TRune or TypeRef.TBool => true,
            TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt => true,
            TypeRef.TList list => CanArenaReset(Prune(list.Element))
                || ListCaptureNormalizeEnabled && IsRuntimeTcoListElementLayout(list.Element, new HashSet<TypeSymbol>()),
            TypeRef.TTuple tuple => CanRuntimeManageOwnedTupleType(tuple),
            // An ADT is normalizable as a capture when it can be runtime-managed, or, in code written
            // inside a coroutine body, when every field is admitted to the general reference-counted
            // contract — the latter admits function-typed fields the older predicates decline, so such
            // a capture is deep-copied into the copy's own value instead of shared with the source a
            // coroutine loop's arena reset reclaims. Anywhere else the cell stays shared with the let
            // that stores it, which releases it once.
            TypeRef.TNamedType named => !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && (CanRuntimeManageAdt(named)
                    || CanRuntimeManageOwnedChildAdt(named)
                    || RuleSwitches.COROUTINEADMITTEDCAPTURECOPY && WrittenInsideCoroutineBody && IsGeneralRcAdmissible(named)),
            _ => false,
        };
    }

    private string SynthesizeRuntimeManagedClosureNormalizer(
        string closureLabel,
        List<(int EnvOffset, TypeRef Type)> captures,
        IReadOnlyList<int> sharedCaptureOffsets)
    {
        // Every runtime-managed closure gets a normalizer under its own label: the backend matches
        // a copy's code against the `<label>$env_normalize` function to dispatch its normalization,
        // so one body named after a single closure would leave every other closure's copies taken
        // word for word — sharing cells they do not own. The dropper stays shared by capture
        // layout: two closures over the same shapes release with the same synthesized body.
        // Synthesis is idempotent per label — a closure lowered through more than one path (a twin,
        // a second MakeClosure, a holder plan made on demand) asks once and the first body stands.
        if (_runtimeManagedClosureNormalizerLabels.TryGetValue(closureLabel, out string? existing))
        {
            return existing;
        }

        string? dropperLabel = SynthesizeDropperForNormalizerLayout(captures);
        string label = closureLabel + "$env_normalize";
        _runtimeManagedClosureNormalizerLabels[closureLabel] = label;
        EmitRuntimeManagedClosureNormalizerBody(label, closureLabel, captures, sharedCaptureOffsets, dropperLabel);
        return label;
    }

    // The dropper a capture layout's normalizer attaches, when any of its words is owned.
    private string? SynthesizeDropperForNormalizerLayout(
        List<(int EnvOffset, TypeRef Type)> captures)
    {
        List<(int EnvOffset, TypeRef Type)> ownedCaptures = captures
            .Where(capture => !CanArenaReset(Prune(capture.Type)))
            .ToList();
        return ownedCaptures.Count > 0
            ? SynthesizeRuntimeManagedClosureDropper(ownedCaptures)
            : null;
    }

    // The normalizer's body: each capture word normalized into the counted cell, the shared words
    // passed through by offset, and the dropper's address returned (zero when nothing is owned).
    private void EmitRuntimeManagedClosureNormalizerBody(
        string label,
        string closureLabel,
        List<(int EnvOffset, TypeRef Type)> captures,
        IReadOnlyList<int> sharedCaptureOffsets,
        string? dropperLabel)
    {
        SynthesizedBodyState saved = BeginSynthesizedBody();

        int sourceEnvSlot = NewLocal();
        int targetEnvSlot = NewLocal();
        int sourceEnvTemp = NewTemp();
        int targetEnvTemp = NewTemp();
        Emit(new IrInst.LoadLocal(sourceEnvTemp, sourceEnvSlot));
        Emit(new IrInst.LoadLocal(targetEnvTemp, targetEnvSlot));
        foreach ((int envOffset, TypeRef type) in captures)
        {
            EmitNormalizedClosureCapture(sourceEnvTemp, targetEnvTemp, envOffset, type);
        }

        foreach (int envOffset in sharedCaptureOffsets)
        {
            int sharedTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(sharedTemp, sourceEnvTemp, envOffset));
            Emit(new IrInst.StoreMemOffset(targetEnvTemp, envOffset, sharedTemp));
        }

        int resultTemp = NewTemp();
        if (dropperLabel is null)
        {
            Emit(new IrInst.LoadConstInt(resultTemp, 0));
        }
        else
        {
            Emit(new IrInst.LoadFuncAddr(resultTemp, dropperLabel));
        }
        Emit(new IrInst.Return(resultTemp));
        AddFunction(
            new IrFunction(label, new List<IrInst>(_inst), _nextLocalSlot, _nextTempSlot, true),
            CreateClosureNormalizerOrigin(label, closureLabel, captures));
        RestoreEnclosingBodyState(saved);
    }

    // One capture word's normalization into the counted environment cell: an empty word passes
    // through as it stands (GRC_NO_EMPTYCAPTUREWORD), otherwise the value's counted copy is stored.
    private void EmitNormalizedClosureCapture(int sourceEnvTemp, int targetEnvTemp, int envOffset, TypeRef type)
    {
        int capturedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(capturedTemp, sourceEnvTemp, envOffset));
        if (!RuleSwitches.EMPTYCAPTUREWORD)
        {
            StoreNormalizedClosureCapture(targetEnvTemp, envOffset, capturedTemp, type);
            return;
        }

        // An empty capture word — a carrier slot read before it is bound, or an environment left
        // null — holds no value to normalize: it passes into the counted cell as it stands.
        int emptyFlagTemp = NewTemp();
        Emit(new IrInst.IsNull(emptyFlagTemp, capturedTemp));
        string normalizedLabel = NewLabel("rc_capture_word_normalized");
        string wordDoneLabel = NewLabel("rc_capture_word_done");
        Emit(new IrInst.JumpIfFalse(emptyFlagTemp, normalizedLabel));
        Emit(new IrInst.StoreMemOffset(targetEnvTemp, envOffset, capturedTemp));
        Emit(new IrInst.Jump(wordDoneLabel));
        Emit(new IrInst.Label(normalizedLabel));
        StoreNormalizedClosureCapture(targetEnvTemp, envOffset, capturedTemp, type);
        Emit(new IrInst.Label(wordDoneLabel));
    }

    // The counted copy of one capture: a capture whose type inference never resolved shares the word
    // (a reference of its own for the counted cell), everything else is deep-copied as its type.
    private void StoreNormalizedClosureCapture(int targetEnvTemp, int envOffset, int capturedTemp, TypeRef type)
    {
        int normalizedTemp = RuleSwitches.UNRESOLVEDCAPTURESHARE && Prune(type) is TypeRef.TVar or TypeRef.TTypeParam
            ? EmitReferenceOrCopy(capturedTemp, () => capturedTemp)
            : EmitRuntimeManagedTcoDeepCopy(capturedTemp, type);
        Emit(new IrInst.StoreMemOffset(targetEnvTemp, envOffset, normalizedTemp));
    }

    // One capture word's release in a counted closure's dropper: an empty word has nothing to
    // release and is skipped (GRC_NO_EMPTYCAPTUREWORD); a guarded offset releases only where it
    // holds a reference-counted value.
    private void EmitClosureCaptureRelease(int targetEnvTemp, int envOffset, TypeRef type, bool guarded)
    {
        int capturedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(capturedTemp, targetEnvTemp, envOffset));
        string? releaseSkippedLabel = null;
        if (RuleSwitches.EMPTYCAPTUREWORD)
        {
            // An empty word holds nothing to release: the release is skipped when the word is null.
            int presentFlagTemp = NewTemp();
            Emit(new IrInst.IsNull(presentFlagTemp, capturedTemp));
            string releaseLabel = NewLabel("rc_capture_released");
            releaseSkippedLabel = NewLabel("rc_capture_release_skipped");
            Emit(new IrInst.JumpIfFalse(presentFlagTemp, releaseLabel));
            Emit(new IrInst.Jump(releaseSkippedLabel));
            Emit(new IrInst.Label(releaseLabel));
        }

        if (guarded)
        {
            int countedTemp = NewTemp();
            string keptLabel = NewLabel("rc_capture_not_counted");
            Emit(new IrInst.IsReferenceCounted(countedTemp, capturedTemp));
            Emit(new IrInst.JumpIfFalse(countedTemp, keptLabel));
            EmitRuntimeManagedClosureCaptureDrop(capturedTemp, type);
            Emit(new IrInst.Label(keptLabel));
        }
        else
        {
            EmitRuntimeManagedClosureCaptureDrop(capturedTemp, type);
        }

        if (releaseSkippedLabel is not null)
        {
            Emit(new IrInst.Label(releaseSkippedLabel));
        }
    }

    private string SynthesizeRuntimeManagedClosureDropper(List<(int EnvOffset, TypeRef Type)> captures, IReadOnlyCollection<int>? guardedOffsets = null)
    {
        string key = string.Join(";", captures.Select(capture => $"{capture.EnvOffset}:{Pretty(capture.Type)}{(guardedOffsets?.Contains(capture.EnvOffset) == true ? "?" : string.Empty)}"));
        if (_runtimeManagedClosureDropperLabels.TryGetValue(key, out string? existing))
        {
            return existing;
        }

        string label = $"__rc_cdrop_{_nextLambdaId++}";
        _runtimeManagedClosureDropperLabels[key] = label;
        SynthesizedBodyState saved = BeginSynthesizedBody();

        NewLocal(); // slot 0: own env (unused)
        int targetEnvSlot = NewLocal();
        int targetEnvTemp = NewTemp();
        Emit(new IrInst.LoadLocal(targetEnvTemp, targetEnvSlot));
        foreach ((int envOffset, TypeRef type) in captures)
        {
            EmitClosureCaptureRelease(targetEnvTemp, envOffset, type, guardedOffsets?.Contains(envOffset) == true);
        }

        int resultTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(resultTemp, 0));
        Emit(new IrInst.Return(resultTemp));
        AddFunction(
            new IrFunction(label, new List<IrInst>(_inst), _nextLocalSlot, _nextTempSlot, true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.RuntimeManagedClosureDropper,
                CompilerOwner: new CompilerFunctionOwner(
                    CompilerFunctionOwnerKind.RuntimeLayout,
                    key),
                StableDiscriminator: key));
        RestoreEnclosingBodyState(saved);
        return label;
    }

    private void EmitRuntimeManagedClosureCaptureDrop(int capturedTemp, TypeRef type)
    {
        TypeRef pruned = Prune(type);
        if (pruned is TypeRef.TList list)
        {
            EmitRuntimeManagedListDrop(capturedTemp, list.Element);
            return;
        }
        if (pruned is TypeRef.TTuple tuple)
        {
            EmitRuntimeManagedTupleDrop(capturedTemp, tuple);
            return;
        }
        if (pruned is TypeRef.TNamedType named)
        {
            EmitRuntimeManagedAdtDrop(capturedTemp, named);
            return;
        }
        if (pruned is TypeRef.TResourceKeeper keeper)
        {
            EmitResourceKeeperDrop(capturedTemp, keeper);
            return;
        }

        // A capture whose type inference never resolved: its copy is a counted cell of the value's
        // own shape, released generically — a concrete value stored here would have unified the
        // variable with its type, and an empty one is the null pointer, which the release passes.
        if (pruned is TypeRef.TVar or TypeRef.TTypeParam)
        {
            Emit(new IrInst.RcDrop(capturedTemp, "String", RuntimeManaged: true));
            return;
        }

        string typeName = pruned switch
        {
            TypeRef.TFun => "Function",
            TypeRef.TStr => "String",
            TypeRef.TBytes => "Bytes",
            TypeRef.TBigInt => "BigInt",
            _ => throw new InvalidOperationException("Unsupported runtime-managed closure capture."),
        };
        Emit(new IrInst.RcDrop(capturedTemp, typeName, RuntimeManaged: true));
    }

    /// <summary>
    /// Synthesizes (once per layout, cached) a function that closes the resources an escaping
    /// closure carries. It is stored at the closure's dropper slot (closure+24) and invoked when the
    /// closure is cleaned up (see CleanupResource "Function"). Called as <c>dropper(ownEnv, targetEnv)</c> — it
    /// ignores its own (empty) env and reads the closure's env (the arg), then closes each moved
    /// resource at its recorded offset. Returns the function label.
    /// </summary>
    private string SynthesizeClosureResourceDropper(List<(int EnvOffset, TypeRef Type)> resources)
    {
        var key = string.Join(";", resources.Select(r => $"{r.EnvOffset}:{Pretty(r.Type)}"));
        if (_closureDropperLabels.TryGetValue(key, out var existing))
        {
            return existing;
        }

        string label = $"__cdrop_{_nextLambdaId++}";
        _closureDropperLabels[key] = label;

        // Build the dropper body in isolation (mirrors TrySynthesizeAdtCopier's state save/restore).
        var saved = BeginSynthesizedBody();

        NewLocal(); // slot 0: own env (implicit, empty — ignored)
        int targetEnvSlot = NewLocal(); // slot 1: the dropped closure's env (the call argument)
        int targetEnvTemp = NewTemp();
        Emit(new IrInst.LoadLocal(targetEnvTemp, targetEnvSlot));
        foreach (var (envOffset, type) in resources)
        {
            int resTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(resTemp, targetEnvTemp, envOffset));
            EmitResourceBearingDrop(resTemp, type);
        }

        int retTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(retTemp, 0));
        Emit(new IrInst.Return(retTemp));

        AddFunction(
            new IrFunction(
                Label: label,
                Instructions: new List<IrInst>(_inst),
                LocalCount: _nextLocalSlot,
                TempCount: _nextTempSlot,
                HasEnvAndArgParams: true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.ResourceClosureDropper,
                CompilerOwner: new CompilerFunctionOwner(
                    CompilerFunctionOwnerKind.RuntimeLayout,
                    key),
                StableDiscriminator: key));

        // Restore the enclosing function's state.
        RestoreEnclosingBodyState(saved);

        return label;
    }

    /// <summary>
    /// Snapshot of the enclosing function's build state, captured by
    /// <see cref="BeginSynthesizedBody"/> while a synthesized helper function's body is
    /// emitted in isolation and put back by <see cref="RestoreEnclosingBodyState"/>.
    /// </summary>
    private sealed record SynthesizedBodyState(
        List<IrInst> Instructions,
        int NextTempSlot,
        int NextLocalSlot,
        Dictionary<int, string> LocalNames,
        Dictionary<int, TypeRef> LocalTypes,
        Dictionary<int, LoweredTempOwnershipFact> TempOwnershipFacts,
        Dictionary<int, Dictionary<int, (int Slot, int TotalRefs)>> ReuseTokenFieldBindings,
        Dictionary<int, int> ReuseBindingSeenBySlot,
        Dictionary<int, string> ReuseTrackedSlotNames,
        Func<int>? SharedNormalizerEnv);

    /// <summary>
    /// Saves the enclosing function's build state and resets it so a synthesized function
    /// body can be emitted in isolation.
    /// </summary>
    private SynthesizedBodyState BeginSynthesizedBody()
    {
        (List<IrInst> enclosingInstructions, Dictionary<int, LoweredTempOwnershipFact> enclosingTempFacts) = TakeEnclosingBody();
        var saved = new SynthesizedBodyState(
            enclosingInstructions,
            _nextTempSlot,
            _nextLocalSlot,
            new Dictionary<int, string>(_localNames),
            new Dictionary<int, TypeRef>(_localTypes),
            enclosingTempFacts,
            new Dictionary<int, Dictionary<int, (int Slot, int TotalRefs)>>(_reuseTokenFieldBindings),
            new Dictionary<int, int>(_reuseBindingSeenBySlot),
            new Dictionary<int, string>(_reuseTrackedSlotNames),
            _sharedNormalizerEnv);
        _sharedNormalizerEnv = null;
        _nextTempSlot = 0;
        _reuseTokenFieldBindings.Clear();
        _reuseBindingSeenBySlot.Clear();
        _reuseTrackedSlotNames.Clear();
        _nextLocalSlot = 0;
        _localNames.Clear();
        _localTypes.Clear();
        return saved;
    }

    /// <summary>
    /// Restores the enclosing function's build state saved by <see cref="BeginSynthesizedBody"/>.
    /// </summary>
    private void RestoreEnclosingBodyState(SynthesizedBodyState saved)
    {
        PutBackEnclosingBody(saved.Instructions, saved.TempOwnershipFacts);
        _sharedNormalizerEnv = saved.SharedNormalizerEnv;
        _nextTempSlot = saved.NextTempSlot;
        _reuseTokenFieldBindings.Clear();
        foreach (var kv in saved.ReuseTokenFieldBindings) _reuseTokenFieldBindings[kv.Key] = kv.Value;
        _reuseBindingSeenBySlot.Clear();
        foreach (var kv in saved.ReuseBindingSeenBySlot) _reuseBindingSeenBySlot[kv.Key] = kv.Value;
        _reuseTrackedSlotNames.Clear();
        foreach (var kv in saved.ReuseTrackedSlotNames) _reuseTrackedSlotNames[kv.Key] = kv.Value;
        _nextLocalSlot = saved.NextLocalSlot;
        _localNames.Clear();
        foreach (var kv in saved.LocalNames)
        {
            _localNames[kv.Key] = kv.Value;
        }

        _localTypes.Clear();
        foreach (var kv in saved.LocalTypes)
        {
            _localTypes[kv.Key] = kv.Value;
        }
    }

    /// <summary>
    /// Synthesizes (once per concrete type, cached) a recursive deep-copy function for an ADT and
    /// returns its label. The function takes (env, value): it reads the constructor tag, allocates a
    /// fresh node of the same constructor, and deep-copies each field — same-type fields via the
    /// self-closure in env[0] (recursion), other fields via <see cref="EmitDeepCopy"/>. Returns null
    /// for empty types or mutual-recursion cycles (caller falls back to a shallow reference).
    /// Tag-level (no constructor names), so it works regardless of constructor scope at the call site.
    /// </summary>
    private string? TrySynthesizeAdtCopier(TypeRef.TNamedType named)
    {
        var key = Pretty(named);
        if (_adtCopierLabels.TryGetValue(key, out var existing))
        {
            return existing;
        }

        if (_adtCopierInProgress.Contains(key))
        {
            return null; // mutual-recursion cycle between distinct ADT types — bail to shallow
        }

        var sym = named.Symbol;
        // A non-regular type would need one copier per instantiation, without end.
        if (sym.Constructors.Count == 0 || IsNonRegularRecursiveType(named))
        {
            return null;
        }

        Dictionary<TypeParameterSymbol, TypeRef>? typeParamMap = null;
        if (sym.TypeParameters.Count > 0 && named.TypeArgs.Count == sym.TypeParameters.Count)
        {
            typeParamMap = new Dictionary<TypeParameterSymbol, TypeRef>();
            for (int i = 0; i < sym.TypeParameters.Count; i++)
            {
                typeParamMap[sym.TypeParameters[i]] = named.TypeArgs[i];
            }
        }

        _adtCopierInProgress.Add(key);
        string label = $"__deepcopy_{_nextLambdaId++}";
        RegisterAdtCopier(key, label, named); // before the body so self-type fields resolve to it

        // Build the copier body in isolation (mirrors LowerLambdaCore's state save/restore).
        var saved = BeginSynthesizedBody();

        EmitAdtCopierBody(label, named, typeParamMap);

        AddFunction(
            new IrFunction(
                Label: label,
                Instructions: new List<IrInst>(_inst),
                LocalCount: _nextLocalSlot,
                TempCount: _nextTempSlot,
                HasEnvAndArgParams: true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.AdtDeepCopier,
                CompilerOwner: new CompilerFunctionOwner(
                    CompilerFunctionOwnerKind.Type,
                    key),
                StableDiscriminator: key));

        // Restore the enclosing function's state.
        RestoreEnclosingBodyState(saved);

        _adtCopierInProgress.Remove(key);
        return label;
    }

    /// <summary>
    /// Emits the instructions of a synthesized ADT deep-copier: read the constructor tag,
    /// switch to the live constructor's block, allocate a fresh node, and deep-copy each
    /// field (same-type fields via the self-closure in env[0], others via
    /// <see cref="EmitDeepCopy"/>).
    /// </summary>
    private void EmitAdtCopierBody(string label, TypeRef.TNamedType named, Dictionary<TypeParameterSymbol, TypeRef>? typeParamMap)
    {
        var sym = named.Symbol;

        NewLocal(); // slot 0: env (implicit)
        int argSlot = NewLocal(); // slot 1: the value to copy (implicit)

        int argTemp = NewTemp();
        Emit(new IrInst.LoadLocal(argTemp, argSlot));
        int selfTemp = NewTemp();
        Emit(new IrInst.LoadEnv(selfTemp, 0));
        int tagTemp = EmitAdtTag(argTemp, sym);

        var cases = new List<(long, string)>(sym.Constructors.Count);
        var ctorLabels = new string[sym.Constructors.Count];
        for (int i = 0; i < sym.Constructors.Count; i++)
        {
            ctorLabels[i] = $"{label}_c{i}";
            cases.Add((GetConstructorTag(sym.Constructors[i]), ctorLabels[i]));
        }

        string defaultLabel = $"{label}_default";
        Emit(new IrInst.SwitchTag(tagTemp, cases, defaultLabel));

        for (int i = 0; i < sym.Constructors.Count; i++)
        {
            Emit(new IrInst.Label(ctorLabels[i]));
            var ctor = sym.Constructors[i];
            int newTemp = NewTemp();
            Emit(new IrInst.AllocAdt(newTemp, GetConstructorTag(ctor), ctor.Arity, Tagless: IsTaglessConstructor(ctor)));
            for (int j = 0; j < ctor.Arity; j++)
            {
                int fieldTemp = NewTemp();
                Emit(new IrInst.LoadMemOffset(fieldTemp, argTemp, AdtFieldOffsetBytes(ctor, j)));
                var fieldType = ResolveFieldType(ctor.ParameterTypes[j], typeParamMap);
                int copied = CopyFieldInsideCopier(fieldTemp, fieldType, named, selfTemp);
                Emit(new IrInst.StoreMemOffset(newTemp, AdtFieldOffsetBytes(ctor, j), copied));
            }

            Emit(new IrInst.Return(newTemp));
        }

        Emit(new IrInst.Label(defaultLabel));
        Emit(new IrInst.Return(argTemp)); // unreachable fallback
    }

    private readonly Dictionary<string, string> _listCopierLabels = new(StringComparer.Ordinal);

    /// <summary>
    /// Synthesizes (once per element type, cached) a recursive function deep-copying a cons list:
    /// nil (0) passes through; otherwise the head is deep-copied (via <see cref="EmitDeepCopy"/> —
    /// e.g. through the element ADT's synthesized copier) and the tail recursed via the self-closure
    /// at env[0], rebuilding each 16-byte cell. The clone shares nothing with the source, so a
    /// <c>List(fixed-shape-ADT)</c> accumulator can cross a fixed-watermark arena reset. Returns the
    /// function label.
    /// </summary>
    private string SynthesizeListDeepCopier(TypeRef elementType)
    {
        var key = Pretty(elementType);
        if (_listCopierLabels.TryGetValue(key, out var existing))
        {
            return existing;
        }

        string label = $"__deepcopy_list_{_nextLambdaId++}";
        _listCopierLabels[key] = label;

        // Build the copier body in isolation (mirrors TrySynthesizeAdtCopier's state save/restore).
        var saved = BeginSynthesizedBody();

        EmitListDeepCopierBody(label, elementType);

        AddFunction(
            new IrFunction(
                Label: label,
                Instructions: new List<IrInst>(_inst),
                LocalCount: _nextLocalSlot,
                TempCount: _nextTempSlot,
                HasEnvAndArgParams: true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.ListDeepCopier,
                CompilerOwner: new CompilerFunctionOwner(
                    CompilerFunctionOwnerKind.Type,
                    $"List({key})"),
                StableDiscriminator: key));

        // Restore the enclosing function's state.
        RestoreEnclosingBodyState(saved);

        return label;
    }

    /// <summary>
    /// Emits the instructions of a synthesized recursive list deep-copier: nil passes
    /// through; otherwise the head is deep-copied, the tail recursed via the self-closure
    /// at env[0], and a fresh 16-byte cell rebuilt.
    /// </summary>
    private void EmitListDeepCopierBody(string label, TypeRef elementType)
    {
        if (ListCopierLoopEnabled)
        {
            EmitListDeepCopierLoop(label, elementType);
            return;
        }

        NewLocal(); // slot 0: env (implicit)
        int argSlot = NewLocal(); // slot 1: the list to copy (implicit)

        int argTemp = NewTemp();
        Emit(new IrInst.LoadLocal(argTemp, argSlot));
        int selfTemp = NewTemp();
        Emit(new IrInst.LoadEnv(selfTemp, 0));

        // if (list != nil) goto copy; return 0
        string copyLabel = $"{label}_copy";
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int isNilTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(isNilTemp, argTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(isNilTemp, copyLabel));
        int nilResult = NewTemp();
        Emit(new IrInst.LoadConstInt(nilResult, 0));
        Emit(new IrInst.Return(nilResult));

        Emit(new IrInst.Label(copyLabel));
        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(headTemp, argTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
        int tailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(tailTemp, argTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
        int copiedHead = EmitDeepCopy(headTemp, elementType);
        int copiedTail = NewTemp();
        Emit(new IrInst.CallClosure(copiedTail, selfTemp, tailTemp));
        int cellTemp = NewTemp();
        Emit(new IrInst.Alloc(cellTemp, HeapLayouts.List.FixedAllocationSizeBytes));
        Emit(new IrInst.StoreMemOffset(cellTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex), copiedHead));
        Emit(new IrInst.StoreMemOffset(cellTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex), copiedTail));
        Emit(new IrInst.Return(cellTemp));
    }

    private readonly Dictionary<string, string> _listToSpaceCopierLabels = new(StringComparer.Ordinal);

    // A to-space analogue of SynthesizeListDeepCopier/EmitListDeepCopierBody above, for a value
    // that must survive not just one arena reset but indefinitely (an argument passed to a
    // generic function's parameter — see EmitCallArgumentToSpaceCopyIfGeneric). Str-element lists
    // only for now. Each cell is built as ordinary-arena scratch, then copied whole into the
    // persistent blob region via CopyOutArenaToSpace's fixed-size branch (there is no direct
    // "allocate this many bytes in to-space" primitive for a non-ADT cell) — the scratch cell's own
    // later arena reclaim is fine since it has already been copied by then.
    private string SynthesizeListToSpaceCopier(TypeRef elementType)
    {
        var key = Pretty(elementType);
        if (_listToSpaceCopierLabels.TryGetValue(key, out var existing))
        {
            return existing;
        }

        string label = $"__tospacecopy_list_{_nextLambdaId++}";
        _listToSpaceCopierLabels[key] = label;

        var saved = BeginSynthesizedBody();

        EmitListToSpaceCopierBody(label);

        AddFunction(
            new IrFunction(
                Label: label,
                Instructions: new List<IrInst>(_inst),
                LocalCount: _nextLocalSlot,
                TempCount: _nextTempSlot,
                HasEnvAndArgParams: true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.ListDeepCopier,
                CompilerOwner: new CompilerFunctionOwner(
                    CompilerFunctionOwnerKind.Type,
                    $"List({key})"),
                StableDiscriminator: key));

        RestoreEnclosingBodyState(saved);

        return label;
    }

    private void EmitListToSpaceCopierBody(string label)
    {
        NewLocal(); // slot 0: env (implicit)
        int argSlot = NewLocal(); // slot 1: the list to copy (implicit)

        int argTemp = NewTemp();
        Emit(new IrInst.LoadLocal(argTemp, argSlot));
        int selfTemp = NewTemp();
        Emit(new IrInst.LoadEnv(selfTemp, 0));

        string copyLabel = $"{label}_copy";
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int isNilTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(isNilTemp, argTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(isNilTemp, copyLabel));
        int nilResult = NewTemp();
        Emit(new IrInst.LoadConstInt(nilResult, 0));
        Emit(new IrInst.Return(nilResult));

        Emit(new IrInst.Label(copyLabel));
        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(headTemp, argTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
        int tailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(tailTemp, argTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));

        int copiedHead = NewTemp();
        Emit(new IrInst.CopyOutArenaToSpace(copiedHead, headTemp, -1));

        int copiedTail = NewTemp();
        Emit(new IrInst.CallClosure(copiedTail, selfTemp, tailTemp));

        int scratchCell = NewTemp();
        Emit(new IrInst.Alloc(scratchCell, HeapLayouts.List.FixedAllocationSizeBytes));
        Emit(new IrInst.StoreMemOffset(scratchCell, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex), copiedHead));
        Emit(new IrInst.StoreMemOffset(scratchCell, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex), copiedTail));

        int toSpaceCell = NewTemp();
        Emit(new IrInst.CopyOutArenaToSpace(toSpaceCell, scratchCell, HeapLayouts.List.FixedAllocationSizeBytes));
        Emit(new IrInst.Return(toSpaceCell));
    }

    // Builds a one-shot, no-capture closure over the synthesized to-space list copier and applies
    // it to sourceTemp. A closure call is the only way to invoke it (it's a real recursive
    // function, not something inlinable at the call site), so every caller pays this fixed
    // MakeClosure/CallClosure overhead per list — negligible next to walking the list itself.
    private int EmitListToSpaceCopy(int sourceTemp, TypeRef elementType)
    {
        string listLabel = SynthesizeListToSpaceCopier(elementType);
        int envPtr = NewTemp();
        Emit(new IrInst.Alloc(envPtr, 8));
        int copier = NewTemp();
        Emit(new IrInst.MakeClosure(copier, listLabel, envPtr, 8));
        Emit(new IrInst.StoreMemOffset(envPtr, 0, copier));
        int result = NewTemp();
        EmitClosureCall(result, copier, sourceTemp, borrowsArgument: true);
        return result;
    }

    /// <summary>
    /// Copies one field inside a synthesized ADT copier: a field of the same recursive type uses the
    /// self-closure (env[0]) for recursion; any other field type goes through <see cref="EmitDeepCopy"/>.
    /// </summary>
    private int CopyFieldInsideCopier(int fieldTemp, TypeRef fieldType, TypeRef.TNamedType selfType, int selfTemp)
    {
        var pruned = Prune(fieldType);
        if (pruned is TypeRef.TNamedType fieldNamed
            && string.Equals(Pretty(fieldNamed), Pretty(selfType), StringComparison.Ordinal))
        {
            int copied = NewTemp();
            Emit(new IrInst.CallClosure(copied, selfTemp, fieldTemp));
            return copied;
        }

        if (IsListOfSelfField(pruned, selfType))
        {
            // The list copier's head copy finds this type's copier registered before its body.
            string listLabel = SynthesizeListDeepCopier(Prune(((TypeRef.TList)pruned).Element));
            int environmentTemp = NewTemp();
            Emit(new IrInst.Alloc(environmentTemp, 8));
            int copierTemp = NewTemp();
            Emit(new IrInst.MakeClosure(copierTemp, listLabel, environmentTemp, 8));
            Emit(new IrInst.StoreMemOffset(environmentTemp, 0, copierTemp));
            int copiedList = NewTemp();
            Emit(new IrInst.CallClosure(copiedList, copierTemp, fieldTemp));
            return copiedList;
        }

        return EmitDeepCopy(fieldTemp, pruned);
    }

    // A field holding a list of the copier's own type (`Node(List(Tree))`): copied cell by cell,
    // each head through the copier itself, so the copy shares nothing with the source
    // (GRC_NO_LISTOFSELFCOPY). ArenaCopySharesNothing admits exactly this field shape.
    private bool IsListOfSelfField(TypeRef field, TypeRef.TNamedType selfType)
        => RuleSwitches.LISTOFSELFCOPY
            && field is TypeRef.TList list
            && Prune(list.Element) is TypeRef.TNamedType element
            && string.Equals(Pretty(element), Pretty(selfType), StringComparison.Ordinal);

    // True when EmitDeepCopyToSpace can relocate every heap pointer inside a value of this type into
    // the persistent blob region: copy types (nothing to relocate), Str/Bytes, a tuple of only
    // copy-type elements (flat blob copy), a list of Str (EmitListToSpaceCopy), and a non-resource ADT
    // whose own fields are, recursively, all one of these (including a well-founded self-reference,
    // e.g. a record field of the ADT's own type). Closures, BigInt, resource types, and any other
    // heap-pointer-bearing field shape are declined — used to gate EmitDeepCopyToSpace so a caller
    // never smuggles a still-arena-owned pointer into a to-space cell.
    private bool IsToSpaceCopySafeType(TypeRef type) =>
        IsToSpaceCopySafeType(type, new HashSet<string>(StringComparer.Ordinal));

    private bool IsToSpaceCopySafeType(TypeRef type, HashSet<string> path)
    {
        TypeRef pruned = Prune(type);
        if (CanArenaReset(pruned))
        {
            return true;
        }

        return pruned switch
        {
            TypeRef.TStr or TypeRef.TBytes => true,
            TypeRef.TTuple tup => tup.Elements.All(CanArenaReset),
            TypeRef.TList list => Prune(list.Element) is TypeRef.TStr,
            TypeRef.TNamedType named when !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name) =>
                IsAdtToSpaceCopySafe(named, path),
            _ => false,
        };
    }

    private bool IsAdtToSpaceCopySafe(TypeRef.TNamedType named, HashSet<string> path)
    {
        TypeSymbol sym = named.Symbol;
        if (sym.Constructors.Count == 0 || IsResourceBearing(named) || IsNonRegularRecursiveType(named))
        {
            return false;
        }

        string key = Pretty(named);
        if (!path.Add(key))
        {
            return true; // already validating this exact instantiation further up the recursion
        }

        Dictionary<TypeParameterSymbol, TypeRef>? typeParamMap = null;
        if (sym.TypeParameters.Count > 0 && named.TypeArgs.Count == sym.TypeParameters.Count)
        {
            typeParamMap = new Dictionary<TypeParameterSymbol, TypeRef>();
            for (int i = 0; i < sym.TypeParameters.Count; i++)
            {
                typeParamMap[sym.TypeParameters[i]] = named.TypeArgs[i];
            }
        }

        bool safe = true;
        foreach (ConstructorSymbol ctor in sym.Constructors)
        {
            foreach (TypeRef fieldType in ctor.ParameterTypes)
            {
                TypeRef resolved = ResolveFieldType(fieldType, typeParamMap);
                if (!IsToSpaceCopySafeType(resolved, path))
                {
                    safe = false;
                    break;
                }
            }

            if (!safe)
            {
                break;
            }
        }

        path.Remove(key);
        return safe;
    }

    /// <summary>
    /// Deep-copies a value into the persistent blob region: recurses through the same field shapes
    /// <see cref="IsToSpaceCopySafeType(TypeRef)"/> validates (Str/Bytes, copy-type tuples, Str lists, and
    /// non-resource ADTs), so a value passed through a generic (quantified) callee parameter — which
    /// is compiled once with no static layout for the argument, and so can never normalize an
    /// arena-placed argument on entry the way a concretely-typed parameter's entry normalization does
    /// — survives past the caller's own enclosing arena scope. Callers must check
    /// <see cref="IsToSpaceCopySafeType(TypeRef)"/> first; an unsupported shape falls through unchanged here
    /// only as a defensive default, not a supported path.
    /// </summary>
    private int EmitDeepCopyToSpace(int temp, TypeRef type)
    {
        TypeRef pruned = Prune(type);
        if (CanArenaReset(pruned))
        {
            return temp;
        }

        switch (pruned)
        {
            case TypeRef.TStr or TypeRef.TBytes:
                {
                    int dest = NewTemp();
                    Emit(new IrInst.CopyOutArenaToSpace(dest, temp, -1));
                    return dest;
                }

            case TypeRef.TTuple tup when tup.Elements.All(CanArenaReset):
                {
                    int dest = NewTemp();
                    Emit(new IrInst.CopyOutArenaToSpace(dest, temp, tup.Elements.Count * HeapLayouts.WordSizeBytes));
                    return dest;
                }

            case TypeRef.TList list when Prune(list.Element) is TypeRef.TStr elementType:
                return EmitListToSpaceCopy(temp, elementType);

            case TypeRef.TNamedType named when !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name):
                {
                    string? label = TrySynthesizeAdtToSpaceCopier(named);
                    if (label is null)
                    {
                        return temp;
                    }

                    int envPtr = NewTemp();
                    Emit(new IrInst.Alloc(envPtr, 8));
                    int copier = NewTemp();
                    Emit(new IrInst.MakeClosure(copier, label, envPtr, 8));
                    Emit(new IrInst.StoreMemOffset(envPtr, 0, copier));
                    int result = NewTemp();
                    EmitClosureCall(result, copier, temp, borrowsArgument: true);
                    return result;
                }

            default:
                return temp;
        }
    }

    private readonly Dictionary<string, string> _adtToSpaceCopierLabels = new(StringComparer.Ordinal);
    private readonly HashSet<string> _adtToSpaceCopierInProgress = new(StringComparer.Ordinal);

    // A to-space analogue of TrySynthesizeAdtCopier above, for a value that must survive not just one
    // arena reset but indefinitely (see EmitDeepCopyToSpace). Each constructor's cell is built as
    // ordinary-arena scratch with its fields already relocated to to-space, then the finished cell is
    // itself flat-copied into the persistent blob region via CopyOutArenaToSpace's fixed-size branch —
    // there is no direct "allocate this many bytes in to-space" primitive for a non-reuse-specialization
    // cell (AllocAdtToSpace is reserved for in-place-reuse's own node arena; interleaving unrelated
    // cells into it would corrupt that mechanism's fixed-node-shape assumptions), so this mirrors
    // SynthesizeListToSpaceCopier's "build in arena scratch, then blob-copy the whole cell" pattern.
    private string? TrySynthesizeAdtToSpaceCopier(TypeRef.TNamedType named)
    {
        if (IsNonRegularRecursiveType(named))
        {
            return null; // one copier per instantiation would never end
        }

        string key = Pretty(named);
        if (_adtToSpaceCopierLabels.TryGetValue(key, out string? existing))
        {
            return existing;
        }

        if (_adtToSpaceCopierInProgress.Contains(key))
        {
            return null; // mutual-recursion cycle between distinct ADT types — bail to shallow
        }

        TypeSymbol sym = named.Symbol;
        if (sym.Constructors.Count == 0)
        {
            return null;
        }

        Dictionary<TypeParameterSymbol, TypeRef>? typeParamMap = null;
        if (sym.TypeParameters.Count > 0 && named.TypeArgs.Count == sym.TypeParameters.Count)
        {
            typeParamMap = new Dictionary<TypeParameterSymbol, TypeRef>();
            for (int i = 0; i < sym.TypeParameters.Count; i++)
            {
                typeParamMap[sym.TypeParameters[i]] = named.TypeArgs[i];
            }
        }

        _adtToSpaceCopierInProgress.Add(key);
        string label = $"__tospacecopy_adt_{_nextLambdaId++}";
        _adtToSpaceCopierLabels[key] = label; // register before the body so self-type fields resolve to it

        var saved = BeginSynthesizedBody();

        EmitAdtToSpaceCopierBody(label, named, typeParamMap);

        AddFunction(
            new IrFunction(
                Label: label,
                Instructions: new List<IrInst>(_inst),
                LocalCount: _nextLocalSlot,
                TempCount: _nextTempSlot,
                HasEnvAndArgParams: true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.AdtDeepCopier,
                CompilerOwner: new CompilerFunctionOwner(
                    CompilerFunctionOwnerKind.Type,
                    key),
                StableDiscriminator: key));

        RestoreEnclosingBodyState(saved);

        _adtToSpaceCopierInProgress.Remove(key);
        return label;
    }

    private void EmitAdtToSpaceCopierBody(string label, TypeRef.TNamedType named, Dictionary<TypeParameterSymbol, TypeRef>? typeParamMap)
    {
        var sym = named.Symbol;

        NewLocal(); // slot 0: env (implicit)
        int argSlot = NewLocal(); // slot 1: the value to copy (implicit)

        int argTemp = NewTemp();
        Emit(new IrInst.LoadLocal(argTemp, argSlot));
        int selfTemp = NewTemp();
        Emit(new IrInst.LoadEnv(selfTemp, 0));
        int tagTemp = EmitAdtTag(argTemp, sym);

        var cases = new List<(long, string)>(sym.Constructors.Count);
        var ctorLabels = new string[sym.Constructors.Count];
        for (int i = 0; i < sym.Constructors.Count; i++)
        {
            ctorLabels[i] = $"{label}_c{i}";
            cases.Add((GetConstructorTag(sym.Constructors[i]), ctorLabels[i]));
        }

        string defaultLabel = $"{label}_default";
        Emit(new IrInst.SwitchTag(tagTemp, cases, defaultLabel));

        for (int i = 0; i < sym.Constructors.Count; i++)
        {
            Emit(new IrInst.Label(ctorLabels[i]));
            var ctor = sym.Constructors[i];
            bool tagless = IsTaglessConstructor(ctor);
            int scratchTemp = NewTemp();
            Emit(new IrInst.AllocAdt(scratchTemp, GetConstructorTag(ctor), ctor.Arity, Tagless: tagless));
            for (int j = 0; j < ctor.Arity; j++)
            {
                int fieldTemp = NewTemp();
                Emit(new IrInst.LoadMemOffset(fieldTemp, argTemp, AdtFieldOffsetBytes(ctor, j)));
                var fieldType = ResolveFieldType(ctor.ParameterTypes[j], typeParamMap);
                int copied = CopyFieldToSpaceInsideCopier(fieldTemp, fieldType, named, selfTemp);
                Emit(new IrInst.StoreMemOffset(scratchTemp, AdtFieldOffsetBytes(ctor, j), copied));
            }

            int toSpaceTemp = NewTemp();
            Emit(new IrInst.CopyOutArenaToSpace(toSpaceTemp, scratchTemp, AdtAllocationSizeBytes(ctor)));
            Emit(new IrInst.Return(toSpaceTemp));
        }

        Emit(new IrInst.Label(defaultLabel));
        Emit(new IrInst.Return(argTemp)); // unreachable fallback
    }

    /// <summary>
    /// Copies one field inside a synthesized to-space ADT copier: a field of the same recursive type
    /// uses the self-closure (env[0]) for recursion; any other field type goes through
    /// <see cref="EmitDeepCopyToSpace"/>.
    /// </summary>
    private int CopyFieldToSpaceInsideCopier(int fieldTemp, TypeRef fieldType, TypeRef.TNamedType selfType, int selfTemp)
    {
        var pruned = Prune(fieldType);
        if (pruned is TypeRef.TNamedType fieldNamed
            && string.Equals(Pretty(fieldNamed), Pretty(selfType), StringComparison.Ordinal))
        {
            int copied = NewTemp();
            Emit(new IrInst.CallClosure(copied, selfTemp, fieldTemp));
            return copied;
        }

        return EmitDeepCopyToSpace(fieldTemp, pruned);
    }

    private CopyOutKind GetTcoCopyOutKind(TypeRef type, out int staticSizeBytes, out IrInst.ListHeadCopyKind listHeadCopy)
    {
        var pruned = Prune(type);
        listHeadCopy = IrInst.ListHeadCopyKind.Inline;
        switch (pruned)
        {
            case TypeRef.TStr:
                staticSizeBytes = -1; // dynamic: 8 + length
                return CopyOutKind.Shallow;

            case TypeRef.TBigInt:
                // Self-contained { header, limb… } buffer, no internal pointers — copy the normalized
                // prefix (size from the header) so a threaded BigInt accumulator survives the reset and
                // the iteration's BigInt garbage is reclaimed.
                staticSizeBytes = IrInst.CopyOutArena.BigIntSize;
                return CopyOutKind.Shallow;

            case TypeRef.TList list:
                return GetTcoListCopyOutKind(list, out staticSizeBytes, ref listHeadCopy);

            case TypeRef.TFun:
                staticSizeBytes = 0;
                return CopyOutKind.None;

            case TypeRef.TTuple:
                // A tuple is a fixed-shape heap record; if every element is deep-copyable, EmitDeepCopy
                // rebuilds it as a self-contained clone, so a tuple accumulator (e.g. a threaded
                // `(seed, output)`) can reset. Same DeepAdt path as a fixed-shape ADT.
                staticSizeBytes = 0;
                return IsDeepCopyOutSafeType(pruned) ? CopyOutKind.DeepAdt : CopyOutKind.None;

            case TypeRef.TNamedType named:
                if (CanCopyOutAdt(named, out staticSizeBytes))
                {
                    return CopyOutKind.Shallow;
                }

                // A pointer-bearing ADT (list/string fields) can still be carried across the reset by a
                // recursive deep copy — a self-contained clone. Lets a fixed-shape ADT accumulator reset.
                staticSizeBytes = 0;
                return CanDeepCopyOutAdt(named) ? CopyOutKind.DeepAdt : CopyOutKind.None;

            default:
                staticSizeBytes = 0;
                return CopyOutKind.None;
        }
    }

    /// <summary>
    /// The list arm of <see cref="GetTcoCopyOutKind"/>: classifies the copy-out kind for a
    /// list accumulator by its element type.
    /// </summary>
    private CopyOutKind GetTcoListCopyOutKind(TypeRef.TList list, out int staticSizeBytes, ref IrInst.ListHeadCopyKind listHeadCopy)
    {
        var elemPruned = Prune(list.Element);
        if (CanArenaReset(elemPruned))
        {
            // Copy-type heads: inline values, single cell shallow copy (16 bytes).
            staticSizeBytes = 16;
            return CopyOutKind.Shallow;
        }
        if (elemPruned is TypeRef.TStr)
        {
            // String heads: copy one cell + copy the string head value.
            staticSizeBytes = 0;
            listHeadCopy = IrInst.ListHeadCopyKind.String;
            return CopyOutKind.TcoListCell;
        }
        if (elemPruned is TypeRef.TList inner && CanArenaReset(Prune(inner.Element)))
        {
            // Inner list with copy-type elements: copy one cell + deep-copy inner list head.
            staticSizeBytes = 0;
            listHeadCopy = IrInst.ListHeadCopyKind.InnerList;
            return CopyOutKind.TcoListCell;
        }

        // A list of deep-copyable elements (fixed-shape ADT / tuple) is cloned whole by
        // the synthesized list copier — a self-contained copy, fixed-watermark safe.
        // Lets n-body's List(Body) accumulator reset instead of growing O(N).
        staticSizeBytes = 0;
        return IsDeepCopyOutSafeType(elemPruned) ? CopyOutKind.DeepAdt : CopyOutKind.None;
    }

    // A value about to be released here whose bytes the scope's result may still be naming: a view a
    // callee handed back instead of a copy. The result has to be copied before the release, or it
    // leaves the scope pointing into freed memory.
    private bool ScopeReleasesViewedValue()
    {
        if (_ownershipScopes.Count == 0)
        {
            return false;
        }

        foreach (var (_, info) in _ownershipScopes.Peek())
        {
            if (info is { IsDropped: false, ResultMayViewValue: true })
            {
                return true;
            }
        }

        return false;
    }

    private static bool CapturesScopeViews(TypeRef resultType)
        => RuleSwitches.CLOSUREVIEWKEEP && resultType is TypeRef.TFun;

    // Materializes the scope result's views against a backing that is still alive. Only the results
    // the arena deep copy reproduces completely can be copied; for anything else (a result of a
    // self-recursive type, a task body outside the ownership contract) the backing is kept instead
    // of released, because a
    // view left pointing into freed memory is read as whatever the allocator puts there next. The
    // backing then lives as long as the program: a leak is the safe side of a result this pass
    // cannot copy. A reference-counted value of the contract's types never holds a view: its string
    // and bytes children were retained or copied onto the reference-counted heap when it was built.
    // A closure the scope returns may capture a view of the backing
    // (`given (u) -> tail`, the tail of an uncons of the backing): a capture is stored in the closure's
    // environment as the value it is, a view staying a view, so the backing is kept alive for it.
    private int MaterializeScopeResultViews(TypeRef? resultType, int resultTemp)
    {
        ClearViewsOfEscapingLetCopies();
        if (OwnResultReadThroughClosureCall(resultType, resultTemp) is >= 0 and int ownedTemp)
        {
            return ownedTemp;
        }

        if (resultType is null
            || resultTemp < 0
            || !ScopeReleasesViewedValue()
            || !(TypeCarriesTextBytes(resultType, [])
                || CapturesScopeViews(Prune(resultType))
                || (!CanArenaReset(Prune(resultType)) && ScopeResultMayHoldPartOfOwner()))
            || (IsGeneralRcValueType(resultType) && IsRuntimeManagedResultTemp(resultTemp))
            || IsViewFreeStageClosureCopy(resultType, resultTemp))
        {
            return resultTemp;
        }

        if (!_inCoroutineBody && Prune(resultType) is TypeRef.TFun && ScopeViewsCopiedIntoClosures())
        {
            return resultTemp;
        }

        if (KeepsViewedBackingsOfTaskBody || !CanNormalizeRuntimeManagedResultIntoArena(resultType))
        {
            if (!_inCoroutineBody && ViewedBackingNormalizeEnabled && IsGeneralRcValueType(resultType))
            {
                return NormalizeViewingResultBeforeBackings(resultTemp, resultType);
            }

            KeepViewedBackingsAlive(resultTemp, resultType);
            return resultTemp;
        }

        int copyTemp = EmitDeepCopyBehindRelease(resultTemp, Prune(resultType), IrInst.CopyOutPurpose.ArenaResultBoundary);
        if (OwnsReferenceCountedScopeResult(resultTemp))
        {
            EmitRuntimeManagedResultDrop(resultTemp, resultType);
        }

        return copyTemp;
    }

    // A scope result holding a reference of its own (a join normalized onto the reference-counted
    // heap, or a value just produced there) is replaced by its arena copy, so the copy's source is
    // released once it is copied.
    private bool OwnsReferenceCountedScopeResult(int resultTemp)
        => RuleSwitches.VIEWCOPYRELEASE
            && IsRuntimeManagedResultTemp(resultTemp)
            && (IsNormalizedJoinTemp(resultTemp) || IsOwnedScopeJoinTemp(resultTemp) || IsNewlyProducedRcTemp(resultTemp));

    private static bool ViewedBackingNormalizeEnabled =>
        RuleSwitches.VIEWBACKINGNORMALIZE;

    // A result of the contract's types with no arena copy is normalized onto the reference-counted
    // heap instead: retained when it is already reference-counted, which holds no view, and copied
    // otherwise, the copy materializing every view. The scope then owns a reference of its own
    // either way, so the backings it might have viewed are released behind it, and the result is
    // handed on as a value just produced, owned by whoever takes the scope's result.
    private int NormalizeViewingResultBeforeBackings(int resultTemp, TypeRef resultType)
    {
        int normalizedTemp = EmitRuntimeManagedTcoDeepCopy(resultTemp, resultType);
        MarkRuntimeManagedTemp(normalizedTemp, type: Prune(resultType));
        RecordNormalizedJoinTemp(normalizedTemp);
        return normalizedTemp;
    }

    private void KeepViewedBackingsAlive(int resultTemp, TypeRef resultType)
    {
        foreach (var (_, info) in _ownershipScopes.Peek())
        {
            if (info is { IsDropped: false, ResultMayViewValue: true })
            {
                if (!KeepsViewedOwnerBehindDeclinedClosure(info, resultType))
                {
                    ParkViewedOwner(info, resultTemp, resultType);
                }

                info.ReleaseKind = ResourceReleaseKind.Moved;
            }
        }
    }

    /// <summary>
    /// Returns true if the current ownership scope contains any alive (not yet dropped) owned values.
    /// </summary>
    private bool HasAliveOwnedValuesInCurrentScope()
    {
        if (_ownershipScopes.Count == 0)
        {
            return false;
        }

        var scope = _ownershipScopes.Peek();
        foreach (var (_, info) in scope)
        {
            if (!info.IsDropped)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Tracks owned bindings created by pattern matching.
    /// Scans pattern bindings for owned types and registers them for tracking.
    /// </summary>
    private void TrackOwnedBindingsInPattern(IReadOnlyDictionary<string, TypeRef> patternBindings, Expr matchValue, Expr armBody)
    {
        foreach (var (name, type) in patternBindings)
        {
            if (_borrowedTraitDictionaryBindings.Contains(name))
            {
                continue;
            }
            var prunedType = Prune(type);
            var ownedTypeName = GetOwnedTypeName(prunedType);
            if (ownedTypeName is not null && !NotesBorrowedResourceBinder(name, IsBorrowedResourceBinder(matchValue, name, prunedType, armBody)))
            {
                // Look up the slot from the current scope
                if (Lookup(name) is Binding.Local local)
                {
                    var isResource = GetResourceTypeName(prunedType) is not null;
                    TrackOwnedValue(name, local.Slot, ownedTypeName, isResource, local.DefinitionSpan, prunedType);
                    NoteReusedResourceValue(name, armBody);
                    HandBorrowedOwnersToPartOfAlias(name, matchValue);
                    NotePartOfOwnerField(name, matchValue);
                    NoteClosureArmBody(name, matchValue, armBody);
                    NoteArmClosureOwnerProof(name, matchValue);
                }
            }
        }
    }

    /// <summary>
    /// Checks if a resource expression refers to a dropped resource and reports use-after-drop.
    /// Only applies to resource types (Socket), not general owned types.
    /// </summary>
    private void CheckUseAfterDrop(Expr expr)
    {
        if (expr is Expr.Var v)
        {
            var info = LookupOwnedValue(v.Name);
            if (info is not null && info.IsResource && info.IsDropped && !MayStillBeRead(info))
            {
                ReportResourceUseAfterRelease(GetSpan(expr), v.Name, info);
            }
            else if (info is null && IsUnownedResourceClosed(v.Name))
            {
                ReportUseOfClosedResource(GetSpan(expr), v.Name);
            }
        }
    }

    /// <summary>
    /// Reports a use of a released resource: <c>ASH008</c> when its ownership moved away,
    /// <c>ASH006</c> when it was closed.
    /// </summary>
    private void ReportResourceUseAfterRelease(TextSpan span, string name, OwnershipInfo info)
        => ReportReleasedResource(span, name, info.ReleaseKind);

    private void ReportReleasedResource(TextSpan span, string name, ResourceReleaseKind releaseKind)
    {
        if (releaseKind == ResourceReleaseKind.Moved)
        {
            ReportDiagnostic(span,
                $"Resource '{name}' has been moved and can no longer be used here. Passing a resource to a function or storing it in a data structure transfers ownership.",
                DiagnosticCodes.UseAfterMove);
        }
        else
        {
            ReportUseOfClosedResource(span, name);
        }
    }

    private void ReportUseOfClosedResource(TextSpan span, string name)
        => ReportDiagnostic(span,
            $"Resource '{name}' has already been closed. Using a resource after it has been closed is not allowed.",
            DiagnosticCodes.UseAfterDrop);

    /// <summary>
    /// A closure literal applied in place (<c>x |> (given (_) -> body)</c>) has its body lowered
    /// before its argument, yet the argument is evaluated first at run time. A resource the closure
    /// captured is therefore checked for liveness once more at the application, after the argument's
    /// lowering has recorded the moves and closes the body will run behind.
    /// </summary>
    private void CheckClosureCapturesLiveAtApplication(Expr rootExpr, int closureTemp)
    {
        if (rootExpr is not Expr.Lambda
            || !_closureResourceCaptures.TryGetValue((TempNoteScopeKey, closureTemp), out var captures))
        {
            return;
        }

        foreach (var (_, name, _) in captures)
        {
            if (LookupOwnedValue(name) is { IsResource: true, IsDropped: true } info)
            {
                ReportResourceUseAfterRelease(GetSpan(rootExpr), name, info);
            }
        }
    }
}
