namespace Ashes.Semantics;

// A closure label lowered inside a dictionary-taking body may capture a value of the body's type
// variable (`given (y) -> (y + x, tag)` with `x : a`): no copy covers a value of an unknown type, so
// the label had no environment copier and a dispatcher meeting its closure answered no copy. A
// dispatcher of a concrete type that the label's type has as an instance knows what the variable
// stands for: it gets a copier of its own for the label, each such capture copied at the type the
// instance gives it, over the same twin (GRC_NO_INSTANCEARENAENVIRONMENTCOPIER). Only dispatchers
// that accept arena closures ask: they copy a result's closure so the stages it borrowed are released.
public sealed partial class Lowering
{
    private static bool InstanceArenaEnvironmentCopierEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_INSTANCEARENAENVIRONMENTCOPIER") is null;

    // A counted closure a returned arena aggregate or a chain's next stage takes is copied through a
    // dispatcher that leaves arena closures as they are; meeting such a label it needs the same
    // copier, or the counted closure is kept for the rest of the program
    // (GRC_NO_COUNTEDINSTANCEENVIRONMENTCOPIER).
    private static bool CountedInstanceCopierEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDINSTANCEENVIRONMENTCOPIER") is null;

    // Copier labels by closure label and the dispatcher's printed type; null when none exists.
    private readonly Dictionary<string, string?> _instanceArenaEnvironmentCopierLabels = new(StringComparer.Ordinal);

    // The labels an arena-accepting dispatcher of a concrete type meets through a copier of its own.
    private List<(string ClosureLabel, string Copier)> InstanceArenaEnvironmentCopierCandidates(string dispatcherLabel, TypeRef type, HashSet<string> covered)
    {
        List<(string ClosureLabel, string Copier)> candidates = [];
        if (!InstanceArenaEnvironmentCopierEnabled
            || !(_arenaAcceptingClosureCopyDispatchers.Contains(dispatcherLabel) || CountedInstanceCopierEnabled)
            || HasFreeTypeVariables(type))
        {
            return candidates;
        }

        foreach (string closureLabel in _arenaClosureTwinSources.Keys.Order(StringComparer.Ordinal).ToList())
        {
            Dictionary<int, TypeRef> bound = [];
            if (!covered.Contains(closureLabel)
                && IsEvidenceBodyTwinLabel(closureLabel)
                && _closureLabelTypes.TryGetValue(closureLabel, out TypeRef? closureType)
                && TypeInstanceMatches(ResolveTypeDeep(closureType), type, bound)
                && ArenaEnvironmentCopierLabel(closureLabel) is null
                && InstanceArenaEnvironmentCopierLabel(closureLabel, type, bound) is { } copier)
            {
                candidates.Add((closureLabel, copier));
            }
        }

        return candidates;
    }

    private string? InstanceArenaEnvironmentCopierLabel(string closureLabel, TypeRef type, Dictionary<int, TypeRef> bound)
    {
        string key = closureLabel + "|" + Pretty(type);
        if (_instanceArenaEnvironmentCopierLabels.TryGetValue(key, out string? existing))
        {
            return existing;
        }

        List<TypeRef>? plan = InstanceArenaEnvironmentCopyPlan(closureLabel, bound);
        string? twin = plan is null ? null : ArenaClosureTwinLabel(closureLabel);
        string? label = twin is null ? null : $"{closureLabel}$arena_twin_copy${_instanceArenaEnvironmentCopierLabels.Count}";
        _instanceArenaEnvironmentCopierLabels.Add(key, label);
        if (label is not null)
        {
            SynthesizeEvidenceAwareEnvironmentCopier(closureLabel, label, twin!, plan!);
        }

        return label;
    }

    // As the label's own plan, a capture that is not a closure taken at the instance's type; a
    // captured closure keeps its type, whose dispatcher meets every label of an instance of it.
    private List<TypeRef>? InstanceArenaEnvironmentCopyPlan(string closureLabel, Dictionary<int, TypeRef> bound)
    {
        if (!_arenaClosureTwinSources.TryGetValue(closureLabel, out ArenaClosureTwinSource? source)
            || !_closureLayoutsByLabel.TryGetValue(closureLabel, out (IReadOnlyList<string> Captures, int Records) layout)
            || layout.Records != 0
            || layout.Captures.Count == 0)
        {
            return null;
        }

        List<TypeRef> plan = [];
        foreach (string capture in layout.Captures)
        {
            if (LookupInScopes(source.Scopes, capture) is not { } binding
                || binding is Binding.Self or Binding.Intrinsic or Binding.ExternalFunction or Binding.PreludeValue)
            {
                return null;
            }

            TypeRef type = binding switch
            {
                Binding.Scheme scheme => scheme.S.Body,
                Binding.EnvScheme scheme => scheme.S.Body,
                _ => binding.Type,
            };
            TypeRef resolved = Prune(ResolveTypeDeep(type));
            bool dictionary = IsCapturedDictionary(capture, resolved);
            if (resolved is not TypeRef.TFun && !dictionary)
            {
                resolved = Prune(ResolveTypeDeep(SubstituteTypeVariables(resolved, bound)));
            }

            if (!dictionary && !ArenaEnvironmentCaptureCopyable(resolved))
            {
                return null;
            }

            plan.Add(resolved);
        }

        return plan;
    }
}
