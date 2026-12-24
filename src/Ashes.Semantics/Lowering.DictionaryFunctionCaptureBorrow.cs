using Ashes.Frontend;

namespace Ashes.Semantics;

// A let-bound trait-constrained function (`let pairUp x = (x + x, tag)`) is compiled as an arena
// closure taking its dictionaries, and that closure reads the let owners it captured. Applying its
// evidence builds a reference-counted closure whose environment takes references of its own to the
// same captures; the dictionary-taking closure itself never leaves the scope unless a reference
// reads it raw (captured by another closure, stored, passed on or returned without its evidence).
// When every arena closure borrowing an owner is such a closure and every reference to it in scope
// applied its evidence, nothing outside the scope reads the owner through a borrow, so the owner is
// released at the end of its let as usual (GRC_NO_DICTIONARYFUNCTIONCAPTUREBORROW).
public sealed partial class Lowering
{
    private static bool DictionaryFunctionCaptureBorrowEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DICTIONARYFUNCTIONCAPTUREBORROW") is null;

    // The arena closures that borrowed an owner; null once any borrower is not a listed closure.
    private readonly Dictionary<OwnershipInfo, List<Expr.Lambda>?> _arenaClosureBorrowers = new(ReferenceEqualityComparer.Instance);

    // The dictionary-taking closure literal of each let-bound constrained function, by the
    // function's definition (an alias registered with the same dictionaries names it too).
    private readonly Dictionary<Expr.Lambda, (string Path, int Offset)> _dictionaryFunctionLetLambdas = new(ReferenceEqualityComparer.Instance);

    // Constrained functions some reference read without applying the evidence.
    private readonly HashSet<(string Path, int Offset)> _rawReadDictionaryFunctions = [];

    // The root of the call or value being lowered that applies the function's evidence right away.
    private Expr? _evidenceApplicationRoot;

    private static (string Path, int Offset) DictionaryFunctionDefinition(TraitDictionaryFunctionInfo info)
        => (info.SourcePath, info.SourceOffset);

    // A capture that is an arena binding lending the parts of counted owners (`let s = x.name in
    // Run(.., given (u) -> s)`) is read out of those owners, so the closure borrows from each of
    // them: taken for no owner's value, the text was released with `x` while the closure in the
    // record still named it (GRC_NO_PARTCAPTUREBORROWSOWNER).
    private void NoteOwnersOfCapturedPart(OwnershipInfo? owned, Expr.Lambda borrower)
    {
        if (owned is not { RuntimeManaged: false, IsDropped: false, BorrowedRuntimeOwners: { Count: > 0 } lenders }
            || Environment.GetEnvironmentVariable("GRC_NO_PARTCAPTUREBORROWSOWNER") is not null)
        {
            return;
        }

        foreach (OwnershipInfo lender in lenders.Where(lender => lender.FrameDepth == owned.FrameDepth))
        {
            NoteArenaClosureBorrowBy(lender, borrower);
        }
    }

    private void NoteArenaClosureBorrowBy(OwnershipInfo? owned, Expr.Lambda borrower)
    {
        NoteOwnersOfCapturedPart(owned, borrower);
        NoteArenaClosureBorrow(owned);
        if (owned is not { BorrowedByArenaClosure: true })
        {
            return;
        }

        bool listed = _dictionaryFunctionLetLambdas.ContainsKey(borrower);
        if (!_arenaClosureBorrowers.TryGetValue(owned, out List<Expr.Lambda>? borrowers))
        {
            _arenaClosureBorrowers[owned] = listed ? [borrower] : null;
        }
        else if (!listed)
        {
            _arenaClosureBorrowers[owned] = null;
        }
        else
        {
            borrowers?.Add(borrower);
        }
    }

    private void NoteUnlistedArenaClosureBorrow(OwnershipInfo? owned)
    {
        NoteArenaClosureBorrow(owned);
        if (owned is { BorrowedByArenaClosure: true })
        {
            _arenaClosureBorrowers[owned] = null;
        }
    }

    private void RegisterDictionaryFunctionLetLambda(Expr loweredValue, TraitDictionaryFunctionInfo info)
    {
        if (loweredValue is Expr.Lambda lambda)
        {
            _dictionaryFunctionLetLambdas[lambda] = DictionaryFunctionDefinition(info);
            RegisterDictionaryStageLambdas(lambda, info);
        }
    }

    private T WithEvidenceApplicationRoot<T>(Expr rootExpression, Func<T> lower)
    {
        Expr? saved = _evidenceApplicationRoot;
        _evidenceApplicationRoot = rootExpression;
        try
        {
            return lower();
        }
        finally
        {
            _evidenceApplicationRoot = saved;
        }
    }

    // A reference lowered as a plain load of the dictionary-taking closure, other than as the root
    // of an application, reads it raw. Every reference of a constrained let is recorded, whether its
    // closure literal is lowered before or after it.
    private void NoteRawDictionaryFunctionRead(Expr.Var reference, Binding binding)
    {
        if (DictionaryFunctionCaptureBorrowEnabled
            && (!ReferenceEquals(_evidenceApplicationRoot, reference) || _constrainedRoutingDepth > 0)
            && binding is Binding.Scheme or Binding.EnvScheme
            && TryGetTraitDictionaryInfo(reference.Name, binding, out TraitDictionaryFunctionInfo? info))
        {
            if (CapturedByDictionaryFunctionLetLambda() is { } capturer)
            {
                AddCapturingDictionaryFunction(DictionaryFunctionDefinition(info!), capturer);
                return;
            }

            _rawReadDictionaryFunctions.Add(DictionaryFunctionDefinition(info!));
        }
    }

    private bool BorrowersAllApplyTheirEvidence(OwnershipInfo owner)
        => DictionaryFunctionCaptureBorrowEnabled
            && _arenaClosureBorrowers.TryGetValue(owner, out List<Expr.Lambda>? borrowers)
            && borrowers is { Count: > 0 }
            && borrowers.All(borrower => _dictionaryFunctionLetLambdas.TryGetValue(borrower, out (string Path, int Offset) definition)
                && !IsRawReadThroughCapturers(definition, [])
                && _appliedLambdaLabels.TryGetValue(borrower, out string? label)
                && _bodyRuntimeManagedByLabel.GetValueOrDefault(label));
}
