using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // Labels of the closures whose environment owns every capture its dropper releases and whose
    // other captures live as long as the program: beside the retained and copied ones, an owner of
    // the closure's own frame it took over whose type holds no
    // closure, and a top-level function, whose closure the dropper never releases.
    private readonly HashSet<string> _ownsEveryCaptureLabels = new(StringComparer.Ordinal);
    private readonly HashSet<string> _borrowsSomeCaptureLabels = new(StringComparer.Ordinal);

    private void NoteClosureOwnsEveryCapture(string label, bool everyCapture)
        => (everyCapture ? _ownsEveryCaptureLabels : _borrowsSomeCaptureLabels).Add(label);

    private bool IsTakenOverCompleteCapture(OwnershipInfo? owned)
        => owned is
        {
            RuntimeManaged: true,
            CapturedByClosure: true,
            ReleaseKind: ResourceReleaseKind.Moved,
            IsResource: false,
            IsResourceBearing: false,
            Type: { } type,
        }
            && owned.FrameDepth >= _lambdaDepth
            && ResultCopyHoldsNoClosure(type, []);

    // The name spans of the program's top-level function declarations: their closures are built in
    // the entry function's frame before anything reads them and live as long as the program.
    private readonly HashSet<TextSpan> _topLevelFunctionDefinitionSpans = [];

    private void NoteTopLevelFunctionDefinitions(IReadOnlyList<TopLevelItem> valueItems)
    {
        foreach (TopLevelItem item in valueItems)
        {
            NoteTopLevelPartialStage(item);
            switch (item)
            {
                case TopLevelItem.LetDecl { Value: Expr.Lambda } declaration:
                    _topLevelFunctionDefinitionSpans.Add(AstSpans.GetOrDefault(declaration));
                    break;
                case TopLevelItem.RecursiveGroup group:
                    IReadOnlyList<TextSpan> names = AstSpans.GetRecursiveGroupBindingNamesOrDefault(group);
                    for (int index = 0; index < group.Bindings.Count && index < names.Count; index++)
                    {
                        if (group.Bindings[index].Value is Expr.Lambda)
                        {
                            _topLevelFunctionDefinitionSpans.Add(names[index]);
                        }
                    }

                    break;
            }
        }
    }

    // The dictionary a counted closure captures, or its function's own name: the environment holds a
    // counted copy or a reference of its own, released by the closure's dropper
    // (GRC_NO_COPIEDFUNCTIONCAPTUREOWNS).
    private bool IsCopiedFunctionCapture(string capture, LoweredValueRequest request)
        => Environment.GetEnvironmentVariable("GRC_NO_COPIEDFUNCTIONCAPTUREOWNS") is null
            && (CountedClosureDictionaryCaptureType(capture, request) ?? CountedClosureSelfCaptureType(capture, request)) is not null;

    private bool IsTopLevelFunctionCapture(string capture)
        => LookupOwnedValue(capture) is null
            && Lookup(capture)?.DefinitionSpan is { } definition
            && definition != default
            && _topLevelFunctionDefinitionSpans.Contains(definition);

    // A top-level function whose arena closure has an owner in the entry function lives as long as the
    // program too. A counted closure reading it (`else given (u) -> name(u)`) beside a branch that
    // holds a file was taken for one that borrows: nobody answered for it, the caller copied it, and
    // the made one was left behind (GRC_NO_ENTRYOWNEDFUNCTIONCAPTURE).
    private bool IsEntryOwnedFunctionCapture(string capture)
        => Environment.GetEnvironmentVariable("GRC_NO_ENTRYOWNEDFUNCTIONCAPTURE") is null
            && LookupOwnedValue(capture) is { RuntimeManaged: false } owner
            && IsFunctionOwnership(owner)
            && Lookup(capture)?.DefinitionSpan is { } definition
            && definition != default
            && _topLevelFunctionDefinitionSpans.Contains(definition);
}
