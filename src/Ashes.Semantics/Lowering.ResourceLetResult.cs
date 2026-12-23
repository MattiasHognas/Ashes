using Ashes.Frontend;

namespace Ashes.Semantics;

// `let? name = value in body` whose payload type holds a resource, lowered as the match it
// abbreviates (`match value with | Ok(name) -> body | Error(e) -> Error(e)`). The plain tag test
// bound the payload to a local with no owner, so a file opened by a `let?` was closed by nobody.
// The match's arm owns the resource as any arm does: closed at the arm's end unless it was closed
// explicitly, moved, or returned, with the same diagnostics, and kept for a function that captured
// it. The payload's type is known only once the value is lowered, so the pass that discovers types
// before the emitting one records the sites, by span, and the emitting pass asks
// (GRC_NO_RESOURCELETRESULTMATCH).
public sealed partial class Lowering
{
    private static bool ResourceLetResultMatchEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RESOURCELETRESULTMATCH") is null;

    // The sites the discovery pass lowered, with the payload type each had there.
    private readonly List<(string Key, TypeRef PayloadType)> _letResultPayloadTypes = [];

    // The sites whose payload holds a resource, as the discovery pass settled them.
    private readonly HashSet<string> _resourceLetResultSites = new(StringComparer.Ordinal);

    private static string? LetResultSiteKey(Expr.LetResult letResult)
    {
        TextSpan span = GetSpan(letResult);
        return span.Length == 0 ? null : $"{span.Start}:{span.End}:{letResult.Name}";
    }

    private void NoteLetResultPayloadType(Expr.LetResult letResult, TypeRef payloadType)
    {
        if (_collectInferredTraitElaboration && LetResultSiteKey(letResult) is { } key)
        {
            _letResultPayloadTypes.Add((key, payloadType));
        }
    }

    private void CopyResourceLetResultSites(Lowering discovery)
    {
        foreach ((string key, TypeRef payloadType) in discovery._letResultPayloadTypes)
        {
            if (discovery.TypeHoldsResource(payloadType, 0))
            {
                _resourceLetResultSites.Add(key);
            }
        }
    }

    private Expr.Match? ResourceLetResultMatch(Expr.LetResult letResult, ConstructorSymbol okConstructor, ConstructorSymbol errorConstructor)
        => ResourceLetResultMatchEnabled
            && GeneralRcEnabled
            && !_collectInferredTraitElaboration
            && LetResultSiteKey(letResult) is { } key
            && _resourceLetResultSites.Contains(key)
            && _constructorSymbols.TryGetValue(okConstructor.Name, out ConstructorSymbol? ok) && ReferenceEquals(ok, okConstructor)
            && _constructorSymbols.TryGetValue(errorConstructor.Name, out ConstructorSymbol? error) && ReferenceEquals(error, errorConstructor)
                ? LetResultAsMatch(letResult, okConstructor, errorConstructor)
                : null;

    private Expr.Match LetResultAsMatch(Expr.LetResult letResult, ConstructorSymbol okConstructor, ConstructorSymbol errorConstructor)
    {
        string errorName = $"__let_result_error_{_letResultErrorBinderCount++}";
        Pattern.Var okBinder = new(letResult.Name);
        AstSpans.Set(okBinder, AstSpans.GetLetResultNameOrDefault(letResult));
        Expr.Match match = new(
            letResult.Value,
            [
                new MatchCase(new Pattern.Constructor(okConstructor.Name, [okBinder]), letResult.Body),
                new MatchCase(
                    new Pattern.Constructor(errorConstructor.Name, [new Pattern.Var(errorName)]),
                    new Expr.Call(new Expr.Var(errorConstructor.Name), new Expr.Var(errorName))),
            ]);
        AstSpans.Set(match, GetSpan(letResult));
        return match;
    }
}
