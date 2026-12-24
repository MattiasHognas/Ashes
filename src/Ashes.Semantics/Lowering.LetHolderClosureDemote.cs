namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A let-scoped settlement declines when the function's result reaches the let's value, so the
    // record's references stayed with arena cells nothing walks again. When that result is an arena
    // closure literal of the function's body holding the value only through a capture of the let
    // itself (every other capture unable to hold a value of the record's type), the references move
    // into the arena instead: at the let's end each taken-over first field is copied into the arena
    // the closure lives in, the copy stored over the field, and the reference released. The closure
    // stays an arena value and reads arena copies that live as long as it does
    // (`GRC_NO_LETHOLDERCLOSUREDEMOTE`).
    private static bool LetHolderClosureDemoteEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETHOLDERCLOSUREDEMOTE") is null;

    // Each lowered lambda's captures as they resolved at its creation site, by label: the binding,
    // and for a function value the label of the known function it names.
    private readonly Dictionary<string, IReadOnlyList<(Binding? Binding, string? FunctionLabel)>> _closureCaptureBindings = new(StringComparer.Ordinal);

    // Let settlements whose function returns an arena closure literal, with the closure's label.
    private readonly Dictionary<int, string> _letHolderClosureDemotes = [];

    private void RecordClosureCaptureBindings(string label, IReadOnlyList<string> captures)
    {
        if (LetHolderClosureDemoteEnabled || ReturnedClosureCaptureDemoteEnabled)
        {
            _closureCaptureBindings[label] = [.. captures.Select(name => (Lookup(name), KnownCapturedFunctionLabel(name)))];
        }
    }

    private string? KnownCapturedFunctionLabel(string name)
        => Lookup(name) is { } binding
            && binding is not Binding.Self
            && Prune(binding.Type) is TypeRef.TFun
            && TryResolveKnownFunctionLabel(name, out string label)
                ? label
                : null;

    // At the function's result: each let settlement of this body whose end is on every path to the
    // return, when the result is an arena closure literal and nothing copied it.
    private void NoteLetHolderClosureDemotes(string label, int bodyTemp, bool loop)
    {
        if (!LetHolderClosureDemoteEnabled
            || loop
            || _generalRcIndependentResultTemp >= 0
            || ReturnedClosureLiteralLabel(bodyTemp) is not { } closureLabel)
        {
            return;
        }

        foreach (LetSettleAwaitingResultCopy entry in _letSettlesAwaitingResultCopy)
        {
            int anchorIndex = _inst.FindIndex(instruction => ReferenceEquals(instruction, entry.Anchor));
            if (string.Equals(entry.Label, label, StringComparison.Ordinal)
                && ReferenceEquals(entry.Body, _inst)
                && anchorIndex >= 0
                && BranchesClosedBetween(_inst, 0, anchorIndex + 1))
            {
                _letHolderClosureDemotes[entry.Id] = closureLabel;
            }
        }
    }

    // Decided once types are final: the closure captures the let's own binding, nothing else it
    // captures can hold a value of the record's type, and the arena copy of that type is complete.
    private bool LetHolderClosureDemoteProven(int pendingId, PendingTakenOverSettle settle, TypeRef recordType)
    {
        if (settle.BehindResultCopy
            || settle.LetBinding is not { } letBinding
            || !_letHolderClosureDemotes.TryGetValue(pendingId, out string? closureLabel)
            || ContainsUnresolvedLayoutType(recordType, [])
            || !ArenaCopySharesNothing(recordType, new HashSet<string>(StringComparer.Ordinal)))
        {
            return false;
        }

        bool capturesLet = false;
        return ClosureCapturesHoldNoRecord(closureLabel, letBinding, recordType, ref capturesLet, new HashSet<string>(StringComparer.Ordinal))
            && capturesLet;
    }

    // The returned closure literal captures neither the let nor anything made after it (`let expanded =
    // expandCases(cases)(environment)([]) in given (prefix) -> prefix + render(cases)`): the
    // function's result does not reach the let's value though its reach, a closure's, is unknown, and
    // the references its cells took over are released at the let's end
    // (GRC_NO_LETHOLDERCLOSUREWITHOUTLET).
    private bool LetHolderClosureMissesLet(int pendingId, PendingTakenOverSettle settle)
        => Environment.GetEnvironmentVariable("GRC_NO_LETHOLDERCLOSUREWITHOUTLET") is null
            && !settle.BehindResultCopy
            && settle.LetBinding is { } letBinding
            && _letHolderClosureDemotes.TryGetValue(pendingId, out string? closureLabel)
            && EveryCapturePredates(closureLabel, letBinding, new HashSet<string>(StringComparer.Ordinal));

    private bool EveryCapturePredates(string closureLabel, Binding letBinding, HashSet<string> visiting)
        => !visiting.Add(closureLabel)
            || (_closureCaptureBindings.TryGetValue(closureLabel, out IReadOnlyList<(Binding? Binding, string? FunctionLabel)>? captures)
                && _closureLayoutsByLabel.TryGetValue(closureLabel, out (IReadOnlyList<string> Captures, int Records) layout)
                && layout.Records == 0
                && layout.Captures.Count == captures.Count
                && captures.All(capture => capture.Binding is { } binding
                    && (binding is Binding.Env or Binding.EnvScheme
                        || BoundBefore(binding, letBinding)
                        || CanArenaReset(Prune(binding.Type))
                        || (capture.FunctionLabel is { } functionLabel && EveryCapturePredates(functionLabel, letBinding, visiting)))));

    // Slots are numbered in the order the names of a function's body are bound.
    private static bool BoundBefore(Binding binding, Binding letBinding)
        => SlotOfBinding(binding) is int slot
            && SlotOfBinding(letBinding) is int letSlot
            && slot < letSlot;

    private static int? SlotOfBinding(Binding binding)
        => binding switch
        {
            Binding.Local local => local.Slot,
            Binding.Scheme scheme => scheme.Slot,
            _ => null,
        };

    // Every capture of the label's closure is the let itself, a value whose type cannot hold the
    // record's type, a value that predates the let, or a known function whose own captures are, recursively, the same.
    private bool ClosureCapturesHoldNoRecord(string closureLabel, Binding letBinding, TypeRef recordType, ref bool capturesLet, HashSet<string> visiting)
    {
        if (!visiting.Add(closureLabel))
        {
            return true;
        }

        if (!_closureCaptureBindings.TryGetValue(closureLabel, out IReadOnlyList<(Binding? Binding, string? FunctionLabel)>? captures)
            || !_closureLayoutsByLabel.TryGetValue(closureLabel, out (IReadOnlyList<string> Captures, int Records) layout)
            || layout.Records != 0
            || layout.Captures.Count != captures.Count)
        {
            return false;
        }

        foreach ((Binding? binding, string? functionLabel) in captures)
        {
            if (binding is null)
            {
                return false;
            }

            if (Equals(binding, letBinding))
            {
                capturesLet = true;
            }
            else if (!PredatesTheLet(binding) && ContainsResolvedType(binding.Type, recordType, new HashSet<string>(StringComparer.Ordinal))
                && (functionLabel is null || !ClosureCapturesHoldNoRecord(functionLabel, letBinding, recordType, ref capturesLet, visiting)))
            {
                return false;
            }
        }

        return true;
    }

    // A value read from the function's environment was built before the let's: it can share a record
    // with the let's cells, never point into them, and whoever keeps it holds the record without the
    // reference those cells took (`rendererDirect cases` reading `cases` beside the list expanded
    // from it) (GRC_NO_CAPTUREPREDATESTHELET).
    private static bool PredatesTheLet(Binding binding)
        => binding is Binding.Env
            && Environment.GetEnvironmentVariable("GRC_NO_CAPTUREPREDATESTHELET") is null;

    // Whether the arena copy of a value copied whole (a capture, an argument) shares nothing with it,
    // by ArenaCopySharesNothing below: a list whose elements are
    // tuples or named types of such parts is copied by a synthesized list copier deep-copying every
    // head, a tuple element by element (EmitSharesNothingArenaCopy).
    private bool ArenaCopySharesNothingValue(TypeRef type)
    {
        TypeRef pruned = Prune(type);
        return pruned switch
        {
            TypeRef.TList list => IsDeepCopyOutSafeType(pruned) || ArenaCopySharesNothingElement(Prune(list.Element)),
            TypeRef.TTuple tuple => tuple.Elements.All(element => ArenaCopySharesNothing(element, new HashSet<string>(StringComparer.Ordinal))),
            _ => ArenaCopySharesNothing(pruned, new HashSet<string>(StringComparer.Ordinal)),
        };
    }

    private bool ArenaCopySharesNothingElement(TypeRef element)
        => element is TypeRef.TTuple tuple
            ? tuple.Elements.All(part => ArenaCopySharesNothing(part, new HashSet<string>(StringComparer.Ordinal)))
            : element is TypeRef.TNamedType && ArenaCopySharesNothing(element, new HashSet<string>(StringComparer.Ordinal));

    // The arena copy ArenaCopySharesNothingValue answers for.
    private int EmitSharesNothingArenaCopy(int sourceTemp, TypeRef type)
    {
        TypeRef pruned = Prune(type);
        if (pruned is not TypeRef.TList list || IsDeepCopyOutSafeType(pruned))
        {
            return EmitDeepCopy(sourceTemp, pruned);
        }

        string listLabel = SynthesizeListDeepCopier(Prune(list.Element));
        int environmentTemp = NewTemp();
        Emit(new IrInst.Alloc(environmentTemp, 8));
        int copierTemp = NewTemp();
        Emit(new IrInst.MakeClosure(copierTemp, listLabel, environmentTemp, 8));
        Emit(new IrInst.StoreMemOffset(environmentTemp, 0, copierTemp));
        int copiedTemp = NewTemp();
        Emit(new IrInst.CallClosure(copiedTemp, copierTemp, sourceTemp));
        MarkDeepCopierArgumentBorrowed(list);
        return copiedTemp;
    }

    // Whether the arena deep copy of a value of this type shares nothing with the source, so the
    // source's reference can be released behind it: a named type's copier copies a field of its own
    // type through itself, a list of its own type cell by cell with each head through itself, and
    // any other field by its own deep copy, which is complete for a list or
    // tuple only where the deep copy says so and never for a type already being copied.
    private bool ArenaCopySharesNothing(TypeRef type, HashSet<string> path)
    {
        TypeRef pruned = Prune(type);
        if (CanArenaReset(pruned) || pruned is TypeRef.TStr or TypeRef.TBytes)
        {
            return true;
        }

        if (pruned is TypeRef.TList or TypeRef.TTuple)
        {
            return IsDeepCopyOutSafeType(pruned);
        }

        if (pruned is not TypeRef.TNamedType named
            || named.Symbol.Constructors.Count == 0
            || BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
            || IsResourceBearing(named)
            || IsNonRegularRecursiveType(named)
            || !path.Add(Pretty(named)))
        {
            return false;
        }

        bool sharesNothing = named.Symbol.Constructors.All(constructor => Enumerable.Range(0, constructor.Arity)
            .All(index => Prune(InstantiateConstructorParameterType(constructor, index, named)) is var field
                && (field is TypeRef.TNamedType fieldNamed && string.Equals(Pretty(fieldNamed), Pretty(named), StringComparison.Ordinal)
                    || IsListOfSelfField(field, named)
                    || ArenaCopySharesNothing(field, path))));
        path.Remove(Pretty(named));
        return sharesNothing;
    }
}
