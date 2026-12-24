using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A let owner an arena closure reads (a closure literal that captured it without taking it over,
    // or a closure a call returned from it as an argument) stays unreleased at the end of the let when
    // the let's value can hold a closure: the closure may outlive the let and read the owner later. A
    // closure that took the owner over moved it already, and a closure copied onto the
    // reference-counted heap holds references of its own; any other arena closure keeps the arena
    // lifetime, so the owner is kept for the rest of the program (GRC_NO_ARENACLOSUREOWNERKEPT).
    private static bool ArenaClosureOwnerKeptEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACLOSUREOWNERKEPT") is null;

    private void NoteArenaClosureBorrow(OwnershipInfo? owned)
    {
        NoteBorrowPath(owned);
        if (ArenaClosureOwnerKeptEnabled
            && owned is { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, IsDropped: false })
        {
            owned.BorrowedByArenaClosure = true;
        }
    }

    // A call whose result can hold an arena closure may have built it over a variable argument.
    private void NoteCallResultClosureBorrows(List<Expr> arguments, int resultTemp, TypeRef resultType)
    {
        if (!ArenaClosureOwnerKeptEnabled
            || HoldsNoArenaClosure(resultType, new HashSet<string>(StringComparer.Ordinal))
            || (Prune(resultType) is TypeRef.TFun && IsRuntimeManagedResultTemp(resultTemp))
            || IsCountedResultOwningItsClosures(resultTemp, resultType))
        {
            return;
        }

        foreach (Expr argument in arguments)
        {
            if (WasPassedAsDeepCopy(argument))
            {
                continue;
            }

            if (argument is Expr.Var variable && !_arenaCopiedClosureArguments.Remove(argument))
            {
                KeepArenaCellRetainsWithCapture(LookupOwnedValue(variable.Name));
                NoteUnlistedArenaClosureBorrow(LookupOwnedValue(variable.Name));
            }
            else if (argument is Expr.TupleLit tuple && TupleArgumentClosureBorrowEnabled)
            {
                NoteCallResultClosureBorrows([.. tuple.Elements], resultTemp, resultType);
            }
            else if (BuiltCellArgumentParts(argument) is { Count: > 0 } parts)
            {
                NoteCallResultClosureBorrows(parts, resultTemp, resultType);
            }
        }
    }

    // A callee handing over a counted aggregate copied the closures in it onto the counted heap when
    // their type is admitted to counted data, each with references of its own to what it captured
    // from the arguments (`facts(rest)(Some(reaches))`, a list of closures): the arguments' owners
    // are released at the end of their lets (GRC_NO_COUNTEDAGGREGATERESULTOWNS).
    private bool IsCountedResultOwningItsClosures(int resultTemp, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDAGGREGATERESULTOWNS") is null
            && IsRuntimeManagedResultTemp(resultTemp)
            && CountedResultOwnsItsClosures(resultType, new HashSet<string>(StringComparer.Ordinal));

    // The values a cell built as the argument itself holds as they are: `countOf("0" :: xs)` makes an
    // arena cell over `xs`, and the closure over the cell reads `xs` through it. With the owner taken
    // for unread, a closure returned in a tuple or a constructor outlived the list it walked. The
    // same holds for a list literal, a record and a constructor (GRC_NO_CELLARGUMENTCLOSUREBORROW).
    private List<Expr> BuiltCellArgumentParts(Expr argument)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CELLARGUMENTCLOSUREBORROW") is not null)
        {
            return [];
        }

        return argument switch
        {
            Expr.Cons or Expr.ListLit or Expr.RecordLit or Expr.RecordUpdate => [.. EnumerateChildren(argument)],
            Expr.Call call when IsConstructorApplication(call, out List<Expr> fields) => [.. fields.Where(field => !_letOwnerReadsWithOwnValue.Contains(field))],
            _ => [],
        };
    }

    // A tuple literal argument is an arena tuple holding its elements as they are: a closure the
    // call builds over it (`capturePair((a, b))`) reads the let owners named in it, so they are
    // borrowed as a variable argument is (GRC_NO_TUPLEARGUMENTCLOSUREBORROW).
    private static bool TupleArgumentClosureBorrowEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TUPLEARGUMENTCLOSUREBORROW") is null;

    private void KeepOwnerBorrowedByEscapingArenaClosure(string name, (int Temp, TypeRef Type) result)
    {
        if (!ArenaClosureOwnerKeptEnabled
            || LookupOwnedValue(name) is not { BorrowedByArenaClosure: true, ReleaseKind: ResourceReleaseKind.None } owner
            || (IsRuntimeManagedResultTemp(result.Temp)
                && (Prune(result.Type) is TypeRef.TFun || CountedResultOwnsItsClosures(result.Type, new HashSet<string>(StringComparer.Ordinal))))
            || HoldsNoArenaClosure(result.Type, new HashSet<string>(StringComparer.Ordinal))
            || LeavesLoopOwnerToOuterScope(owner)
            || ProgramEntryPlacesOwnerRelease(owner)
            || ResultIsRetainingClosureOfLocalCall(result.Temp, result.Type)
            || ResultIsRetainingClosureJoin(result.Temp, result.Type)
            || ResultIsTupleOfRetainingClosures(result.Temp, result.Type)
            || BorrowersAllApplyTheirEvidence(owner)
            || TryReleaseOwnerBehindSelfCallProof(owner)
            || TryKeepAppliedClosureInOwnedSlot(owner)
            || TryKeepMatchArmOwnerInOwnedSlot(owner))
        {
            return;
        }

        _keptOwnerScopeResultType = result.Type;
        NoteKeptOwnerAwaitingResultCopy(owner);
        KeepLoopLetBehindEscapingClosure(owner, result.Temp);
        owner.ReleaseKind = ResourceReleaseKind.Moved;
        NoteEscapingArenaClosureKeptOwner(owner);
    }

    // An external opaque handle is a foreign word: no foreign function takes or returns an Ashes
    // closure, so a handle (or an aggregate of handles and closure-free values) never holds one that
    // read the owner (GRC_NO_OPAQUEHANDLEHOLDSNOCLOSURE).
    private bool HoldsNoArenaClosure(TypeRef type, HashSet<string> visiting)
        => visiting.Count == 0
            ? RememberedTypeAnswer(TypeQuestion.HoldsNoArenaClosure, type, static (lowering, asked) =>
                lowering.WalkHoldsNoArenaClosure(asked, new HashSet<string>(StringComparer.Ordinal)))
            : WalkHoldsNoArenaClosure(type, visiting);

    private bool WalkHoldsNoArenaClosure(TypeRef type, HashSet<string> visiting)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_OPAQUEHANDLEHOLDSNOCLOSURE") is not null)
        {
            return ResultCopyHoldsNoClosure(type, visiting);
        }

        return Prune(type) switch
        {
            TypeRef.TOpaque => true,
            TypeRef.TList list => HoldsNoArenaClosure(list.Element, visiting),
            TypeRef.TTuple tuple => tuple.Elements.All(element => HoldsNoArenaClosure(element, visiting)),
            TypeRef.TNamedType named => !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && !IsNonRegularRecursiveType(named)
                && (!visiting.Add(Pretty(named))
                    || named.Symbol.Constructors.All(constructor => Enumerable.Range(0, constructor.Arity).All(index =>
                        HoldsNoArenaClosure(InstantiateConstructorParameterType(constructor, index, named), visiting)))),
            TypeRef pruned => ResultCopyHoldsNoClosure(pruned, visiting),
        };
    }

    // In the program entry no closure outlives the function, and an owner released by one RcDrop
    // marker has that marker moved by lifetime placement behind the last read of every value
    // aliasing it, the closure included. A list, tuple or constructor release is an expanded walk
    // placement keeps at the scope's end, and a marker already placed (-1) is not moved.
    private bool ProgramEntryPlacesOwnerRelease(OwnershipInfo owner)
        => _lambdaDepth == 0
            && _activeFunctionOrigin is { Kind: IrFunctionOriginKind.ProgramEntry }
            && owner is
            {
                RuntimeManaged: true,
                PerceusPatternOwner: false,
                PlacedPatternOwnerRelease: null,
                ResultMayViewValue: false,
                Type: { } type,
            }
            && Prune(type) is TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt;
}

public sealed partial class Lowering
{
    // A captured top-level function with an empty environment is a code pointer the closure never
    // owns: a closure capturing it still qualifies for the counted heap, so its environment can take
    // the let owners it reads over (GRC_NO_EMPTYENVFUNCTIONCAPTUREOWNS).
    private bool IsEmptyEnvironmentFunctionCapture(string name, OwnershipInfo owned)
        => Environment.GetEnvironmentVariable("GRC_NO_EMPTYENVFUNCTIONCAPTUREOWNS") is null
            && IsFunctionOwnership(owned)
            && !owned.IsResource
            && !owned.IsResourceBearing
            && Lookup(name) is not Binding.Self
            && TryResolveKnownFunctionLabel(name, out string label)
            && _closureLayoutsByLabel.TryGetValue(label, out var layout)
            && layout.Captures.Count == 0
            && layout.Records == 0;
}

public sealed partial class Lowering
{
    // A counted value holds a closure only of a type admitted to counted data, whose copy onto the
    // counted heap gave the closure references of its own to what it captured: such a value no longer
    // reads the let's owner. A type variable or a declined closure type may still hold a borrow.
    private bool CountedResultOwnsItsClosures(TypeRef type, HashSet<string> visiting)
        => Prune(type) switch
        {
            TypeRef.TFun function => IsClosureDataAdmissible(function),
            TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TRune or TypeRef.TBool => true,
            TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt => true,
            TypeRef.TList list => CountedResultOwnsItsClosures(list.Element, visiting),
            TypeRef.TTuple tuple => tuple.Elements.All(element => CountedResultOwnsItsClosures(element, visiting)),
            TypeRef.TNamedType named => !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && !IsNonRegularRecursiveType(named)
                && (!visiting.Add(Pretty(named))
                    || named.Symbol.Constructors.All(constructor => Enumerable.Range(0, constructor.Arity).All(index =>
                        CountedResultOwnsItsClosures(InstantiateConstructorParameterType(constructor, index, named), visiting)))),
            _ => false,
        };
}

public sealed partial class Lowering
{
    // A closure an arena aggregate stores holds an arena copy of each reference-counted owner it
    // captured: its body reads the copy, which has no reference count, so the owner of the enclosing
    // function is not the owner of what the body sees. A retain or hand-over of the read would write
    // a count into arena memory (GRC_NO_ARENACOPIEDCAPTUREVIEW).
    private readonly Dictionary<OwnershipInfo, int> _arenaCopiedCaptureOwners = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expr.Lambda, List<OwnershipInfo>> _arenaCopiedCapturesByLambda = new(ReferenceEqualityComparer.Instance);

    private void HideArenaCopiedCapture(Expr.Lambda lambda, OwnershipInfo owner)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENACOPIEDCAPTUREVIEW") is not null)
        {
            return;
        }

        if (!_arenaCopiedCapturesByLambda.TryGetValue(lambda, out List<OwnershipInfo>? owners))
        {
            owners = [];
            _arenaCopiedCapturesByLambda.Add(lambda, owners);
        }

        owners.Add(owner);
        _arenaCopiedCaptureOwners[owner] = _arenaCopiedCaptureOwners.GetValueOrDefault(owner) + 1;
    }

    private int RevealArenaCopiedCaptures(Expr.Lambda lambda, int closureTemp)
    {
        RevealArenaCopiedCaptures(lambda);
        return closureTemp;
    }

    private void RevealArenaCopiedCaptures(Expr.Lambda lambda)
    {
        if (!_arenaCopiedCapturesByLambda.Remove(lambda, out List<OwnershipInfo>? owners))
        {
            return;
        }

        foreach (OwnershipInfo owner in owners)
        {
            int remaining = _arenaCopiedCaptureOwners[owner] - 1;
            if (remaining == 0)
            {
                _arenaCopiedCaptureOwners.Remove(owner);
            }
            else
            {
                _arenaCopiedCaptureOwners[owner] = remaining;
            }
        }
    }

    // Inside the body of such a closure (or a closure nested in it) the captured name reads the copy.
    private bool IsArenaCopiedCaptureView(OwnershipInfo owner)
        => _arenaCopiedCaptureOwners.Count > 0
            && owner.FrameDepth < _lambdaDepth
            && _arenaCopiedCaptureOwners.ContainsKey(owner);
}
