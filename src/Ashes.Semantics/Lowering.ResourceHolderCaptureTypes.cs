using Ashes.Frontend;

namespace Ashes.Semantics;

// What a function holding a resource captures beside it:
//
//     let hold k r =
//         match r with
//             | Ok(file) -> given (n) -> read(file)(n) + k
//             | Error(_e) -> given (n) -> 0
//
// Whether the function literal becomes a counted closure is decided from the types of its captures
// before its body is lowered, and the type of `k` follows only from that body. A capture of an
// unsettled type keeps the literal in the region, where nothing releases the keeper it reads: the
// keeper's cell stays, and the resource stays open. The pass that discovers types records the names
// such an arm reads, and the emitting pass gives them the types settled there before it lowers the
// arms of a match that binds a keeper (GRC_NO_RESOURCEHOLDERCAPTURETYPES).
public sealed partial class Lowering
{
    private static bool ResourceHolderCaptureTypesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RESOURCEHOLDERCAPTURETYPES") is null;

    // The names read in arms that hold a binder in a function literal, with their types there.
    private readonly List<(string Key, TypeRef Type)> _pendingHolderCaptureTypes = [];

    private readonly Dictionary<string, TypeRef> _provenHolderCaptureTypes = new(StringComparer.Ordinal);

    // Called for every match before its arms are lowered. The discovery pass often does not know yet
    // that the scrutinee holds a resource, so it records every match of the shape.
    private void NoteHolderCaptureTypes(Expr.Match match, TypeRef valueType)
    {
        if (!_collectInferredTraitElaboration || GetSpan(match.Value).Length == 0)
        {
            return;
        }

        foreach (MatchCase matchCase in match.Cases)
        {
            HashSet<string> binders = new(StringComparer.Ordinal);
            CollectPatternBinders(matchCase.Pattern, binders);
            if (!binders.Any(binder => SomeLambdaMentions(matchCase.Body, binder, 0)))
            {
                continue;
            }

            _pendingHolderMatches.Add((HolderMatchKey(match), valueType));
            foreach ((string name, TypeRef type) in ValuesReadBeside(matchCase.Body, binders))
            {
                _pendingHolderCaptureTypes.Add((HolderCaptureKey(match, name), type));
            }
        }
    }

    private void SettleHolderCaptureTypes(Expr.Match match, Expr armBody, HashSet<string> binders)
    {
        if (_provenHolderCaptureTypes.Count == 0 || !ResourceHolderCaptureTypesEnabled)
        {
            return;
        }

        foreach ((string name, TypeRef type) in ValuesReadBeside(armBody, binders))
        {
            if (_provenHolderCaptureTypes.TryGetValue(HolderCaptureKey(match, name), out TypeRef? proven))
            {
                PinSettledParts(type, proven);
            }
        }
    }

    // The values of one type the arm reads and does not bind. A generalized binding has no type to settle.
    private List<(string Name, TypeRef Type)> ValuesReadBeside(Expr armBody, HashSet<string> binders)
    {
        List<(string Name, TypeRef Type)> values = [];
        foreach (string name in FreeVars(armBody, binders).Order(StringComparer.Ordinal))
        {
            if (Lookup(name) is { } binding
                && (binding is Binding.Local or Binding.Env || (binding is Binding.Self && KeeperBesideOwnNameEnabled)))
            {
                values.Add((name, binding.Type));
            }
        }

        return values;
    }

    private string HolderCaptureKey(Expr.Match match, string name)
    {
        TextSpan span = GetSpan(match.Value);
        return $"{span.Start}:{span.End}{_typeCopyPinScope}:{name}";
    }

    // A site lowered more than once with different types, or whose span another module shares, is
    // proven for neither.
    private void CopyHolderCaptureTypes(Lowering discovery)
    {
        HashSet<string> conflicting = new(StringComparer.Ordinal);
        foreach ((string key, TypeRef type) in discovery._pendingHolderCaptureTypes)
        {
            TypeRef resolved = discovery.PruneConstraintType(type);
            if (!_provenHolderCaptureTypes.TryAdd(key, resolved)
                && !TypesStructurallyEqual(_provenHolderCaptureTypes[key], resolved))
            {
                conflicting.Add(key);
            }
        }

        foreach (string key in conflicting)
        {
            _provenHolderCaptureTypes.Remove(key);
        }

        foreach ((string key, TypeRef type) in _provenHolderCaptureTypes)
        {
            if (type is TypeRef.TVar variable && discovery._unreadParameterVariables.Contains(variable.Id))
            {
                _unreadHolderCaptures.Add(key);
            }
        }
    }
}
