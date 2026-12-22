using Ashes.Frontend;

namespace Ashes.Semantics;

// A constrained binding's value is a dictionary entry: a closure taking the binding's dictionaries
// before anything else (`l = make(..)` is `given (dictionary) -> make(dictionary)(..)`). Its label
// keeps the binding's type variables and captures no dictionary, so it had no arena twin, and its
// type is the binding's behind the dictionary arguments, so no dispatcher of the binding's type met
// it: an arena closure capturing a counted entry kept a reference nothing released. An entry label
// has a twin like any other, lowered with the dictionary parameters its lambda was lowered with (the
// parameter names are shared by every constrained binding, each registering its own meaning for
// them); a dispatcher meets it by its type behind the dictionary arguments, and its copier copies a
// captured closure of an open type through that type's dispatcher (GRC_NO_DICTIONARYENTRYARENATWIN).
public sealed partial class Lowering
{
    private static bool DictionaryEntryArenaTwinEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DICTIONARYENTRYARENATWIN") is null;

    private sealed record DictionaryEntryTwin(
        Dictionary<string, TraitDictionaryParameterMetadata> Parameters,
        int DictionaryCount);

    private readonly Dictionary<string, DictionaryEntryTwin> _dictionaryEntryTwins = new(StringComparer.Ordinal);

    private bool IsDictionaryEntryTwinLabel(string closureLabel)
        => _dictionaryEntryTwins.ContainsKey(closureLabel);

    // Called where the label's closure is built, before its body is lowered: the parameter names
    // still stand for this binding's dictionaries.
    private void RecordDictionaryEntryTwin(string label, Expr.Lambda lambda)
    {
        if (!DictionaryEntryArenaTwinEnabled || !_traitDictionaryParameterMetadata.ContainsKey(lambda.ParamName))
        {
            return;
        }

        Dictionary<string, TraitDictionaryParameterMetadata> parameters = new(_traitDictionaryParameterMetadata, StringComparer.Ordinal);
        _dictionaryEntryTwins[label] = new DictionaryEntryTwin(parameters, DictionaryParameterCount(lambda, parameters));
        if (_activeTraitDictionaryParameters.Count > 0)
        {
            _evidenceBodyTwinDictionaries[label] = _activeTraitDictionaryParameters.ToDictionary(
                entry => entry.Key,
                entry => new List<ActiveTraitDictionaryParameter>(entry.Value),
                StringComparer.Ordinal);
        }
    }

    // The entry's leading dictionary parameters: each dictionary lambda's body destructures its
    // dictionary (a match of one case over lets) around the next lambda.
    private static int DictionaryParameterCount(Expr.Lambda lambda, Dictionary<string, TraitDictionaryParameterMetadata> parameters)
    {
        int count = 0;
        Expr? current = lambda;
        while (current is Expr.Lambda next && parameters.ContainsKey(next.ParamName))
        {
            count++;
            current = next.Body;
            while (current is Expr.Match { Cases.Count: 1 } or Expr.Let)
            {
                current = current is Expr.Match match ? match.Cases[0].Body : ((Expr.Let)current).Body;
            }
        }

        return count;
    }

    // The entry's type behind its dictionary arguments is the binding's: either may be the instance.
    private bool DictionaryEntryLabelAnswersType(string closureLabel, TypeRef labelType, TypeRef type)
    {
        if (!_dictionaryEntryTwins.TryGetValue(closureLabel, out DictionaryEntryTwin? entry))
        {
            return false;
        }

        TypeRef behind = ResolveTypeDeep(labelType);
        for (int index = 0; index < entry.DictionaryCount; index++)
        {
            if (Prune(behind) is not TypeRef.TFun function)
            {
                return false;
            }

            behind = function.Ret;
        }

        return TypeInstanceMatches(behind, type, []) || TypeInstanceMatches(type, behind, []);
    }

    // The twin of an entry label is lowered with the dictionary parameters its lambda had.
    private string? LowerArenaClosureTwinOfLabel(string closureLabel)
    {
        if (!_dictionaryEntryTwins.TryGetValue(closureLabel, out DictionaryEntryTwin? entry))
        {
            return LowerArenaClosureTwin(closureLabel);
        }

        Dictionary<string, TraitDictionaryParameterMetadata> saved = new(_traitDictionaryParameterMetadata, StringComparer.Ordinal);
        ReplaceTraitDictionaryParameterMetadata(entry.Parameters);
        try
        {
            return LowerArenaClosureTwin(closureLabel);
        }
        finally
        {
            ReplaceTraitDictionaryParameterMetadata(saved);
        }
    }

    private void ReplaceTraitDictionaryParameterMetadata(Dictionary<string, TraitDictionaryParameterMetadata> parameters)
    {
        _traitDictionaryParameterMetadata.Clear();
        foreach ((string name, TraitDictionaryParameterMetadata metadata) in parameters)
        {
            _traitDictionaryParameterMetadata[name] = metadata;
        }
    }
}
