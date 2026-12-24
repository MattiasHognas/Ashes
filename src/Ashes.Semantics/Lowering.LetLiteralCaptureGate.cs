using Ashes.Frontend;

namespace Ashes.Semantics;

// The closure gate decides per function type, because a type is all the compiler knows about the
// closures reaching a boundary. A capture slot bound to a `let` whose value is a lambda literal
// (`let h = given (y) -> tag + y in ... given (x) -> h(...)`) is known more closely: it holds only
// closures of the labels lowered from that literal, or of their arena twins, whatever other closures
// of the same type the program makes. The binding carries the let it was made for through every
// capture, and a let lowered several times gives a set of labels.
//
// Such a capture is copied with the closure capturing it, as a captured closure of an admitted type
// is, when every label of the set (and its twin) has a complete counted copy by itself: its
// normalizer copies every capture, none of them holds a closure, and applying it returns nothing
// that reads its environment. The labels are known once the program is lowered, so the first
// lowering only records them; the second relies on the lets the first found sound, and its own
// labels are checked against what it relied on, as the admitted types are
// (GRC_NO_LETLITERALCAPTURE).
public sealed partial class Lowering
{
    private readonly Dictionary<LetLiteralKey, HashSet<string>> _letLiteralClosureLabels = [];
    private readonly HashSet<LetLiteralKey> _letLiteralUnknownLets = [];
    private readonly Dictionary<string, bool> _closureLabelCapturesNoClosure = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(LetLiteralKey Definition, TypeRef Type)>> _closureLabelLetLiteralCaptures = new(StringComparer.Ordinal);
    private readonly HashSet<LetLiteralKey> _reliedLetLiterals = [];

    // The lets a previous lowering found sound; null in a first lowering, which relies on none.
    private HashSet<LetLiteralKey>? _soundLetLiterals;

    // The lets some capture was asked about: a second lowering can rely only on these.
    private readonly HashSet<LetLiteralKey> _queriedLetLiterals = [];

    private static bool LetLiteralCaptureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETLITERALCAPTURE") is null;

    // A let of a lambda literal, by its name and where the name and the literal were written. Two
    // lets may share a key (two modules, a body lowered from a copy without positions): their labels
    // are then one set, and every one must be sound.
    private static LetLiteralKey? LetLiteralKeyOf(Expr.Let let)
        => LetLiteralCaptureEnabled && let.Value is Expr.Lambda lambda
            ? new LetLiteralKey(let.Name, AstSpans.GetLetNameOrDefault(let), AstSpans.GetOrDefault(lambda))
            : null;

    // The label of the closure a `let` of a lambda literal stores, by the let. A let
    // whose stored value is anything but that literal's own closure (a dictionary abstraction of a
    // constrained binding, a shared trait method) holds no known label.
    private void RegisterLetLiteralClosureLabel(Expr.Let let, TypeScheme scheme, int valueTemp)
    {
        _registeredLetLiteral = null;
        if (!GeneralRcEnabled || let.Value is not Expr.Lambda lambda || LetLiteralKeyOf(let) is not { } definition)
        {
            return;
        }

        string? label = DefinitionOf(valueTemp) switch
        {
            IrInst.MakeClosure closure => closure.FuncLabel,
            IrInst.MakeClosureStack closure => closure.FuncLabel,
            _ => null,
        };
        if (label is null
            || scheme.Constraints.Count > 0
            || !_appliedLambdaLabels.TryGetValue(lambda, out string? literal)
            || !string.Equals(literal, label, StringComparison.Ordinal))
        {
            _letLiteralUnknownLets.Add(definition);
            return;
        }

        if (!_letLiteralClosureLabels.TryGetValue(definition, out HashSet<string>? labels))
        {
            labels = new HashSet<string>(StringComparer.Ordinal);
            _letLiteralClosureLabels[definition] = labels;
        }

        labels.Add(label);
        _registeredLetLiteral = let;
    }

    // The let whose label was registered last: only its binding carries the key, so a let bound
    // without a known label is never taken for one that shares its key.
    private Expr.Let? _registeredLetLiteral;

    private LetLiteralKey? BoundLetLiteralKey(Expr.Let let)
        => ReferenceEquals(_registeredLetLiteral, let) ? LetLiteralKeyOf(let) : null;

    // Whether no capture of the label holds a closure: every one is a value whose type holds no
    // function, or a known function without an environment. A captured closure bound to a let of
    // a lambda literal is one too when that let is sound (GRC_NO_LETLITERALFIXPOINT): the label then
    // depends on the let.
    private void RecordClosureCapturesHoldNoClosure(string closureLabel, IReadOnlyList<string> captures)
    {
        RecordClosurePointerCaptures(closureLabel, captures);
        bool none = true;
        HashSet<LetLiteralKey> captured = [];
        foreach (string name in captures)
        {
            if (Lookup(name) is not { } binding || binding is Binding.Self)
            {
                none = false;
                break;
            }

            TypeRef type = Prune(binding.Type);
            if (IsStaticFunctionCapture(name, binding, type) || ResultCopyHoldsNoClosure(type, []))
            {
                continue;
            }

            if (LetLiteralFixpointEnabled && LetLiteralCaptureDefinition(binding, type) is { } definition)
            {
                captured.Add(definition);
                continue;
            }

            none = false;
            break;
        }

        _closureLabelCapturesNoClosure[closureLabel] = none && _closureLabelCapturesNoClosure.GetValueOrDefault(closureLabel, true);
        if (captured.Count > 0)
        {
            if (!_closureLabelCapturedLetLiterals.TryGetValue(closureLabel, out HashSet<LetLiteralKey>? existing))
            {
                existing = [];
                _closureLabelCapturedLetLiterals[closureLabel] = existing;
            }

            existing.UnionWith(captured);
        }
    }

    // The lets of lambda literals whose closures a label captures, by label.
    private readonly Dictionary<string, HashSet<LetLiteralKey>> _closureLabelCapturedLetLiterals = new(StringComparer.Ordinal);

    private static bool LetLiteralFixpointEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETLITERALFIXPOINT") is null;

    // A second lowering finds the lets whose literals capture a let it relied on sound only by its
    // own labels; each further lowering relies on those too, as long as some are new.
    private const int MaxLetLiteralLowerings = 4;

    // Each further lowering costs a whole lowering of the program in time and memory, so only a
    // program of at most this many lowered instructions is lowered more than twice; a larger one
    // keeps the lets its second lowering found sound.
    private const int LetLiteralFixpointInstructionBudget = 1_000_000;

    private static bool FitsLetLiteralFixpointBudget(IrProgram program)
    {
        int instructions = program.EntryFunction.Instructions.Count;
        foreach (IrFunction function in program.Functions)
        {
            instructions += function.Instructions.Count;
            if (instructions > LetLiteralFixpointInstructionBudget)
            {
                return false;
            }
        }

        return true;
    }

    // The let of a lambda literal a captured closure is bound to, when the capture is one.
    private LetLiteralKey? LetLiteralCaptureDefinition(Binding binding, TypeRef type)
        => LetLiteralCaptureEnabled
            && type is TypeRef.TFun
            && binding is Binding.Local or Binding.Env or Binding.Scheme or Binding.EnvScheme
            && binding.BoundLet is { } bound
            && (_letLiteralClosureLabels.ContainsKey(bound) || _letLiteralUnknownLets.Contains(bound))
                ? bound
                : null;

    // A captured closure bound to a let of a lambda literal the previous lowering found sound. A
    // first lowering answers no and asks for a second.
    private bool IsSoundLetLiteralCapture(Binding binding, TypeRef type)
    {
        if (LetLiteralCaptureDefinition(binding, type) is not { } definition)
        {
            return false;
        }

        _queriedLetLiterals.Add(definition);
        if (_soundLetLiterals is null || !_soundLetLiterals.Contains(definition))
        {
            return false;
        }

        _reliedLetLiterals.Add(definition);
        return true;
    }

    private void NoteLetLiteralCaptureDependency(string closureLabel, LetLiteralKey definition, TypeRef type)
    {
        if (!_closureLabelLetLiteralCaptures.TryGetValue(closureLabel, out List<(LetLiteralKey Definition, TypeRef Type)>? captured))
        {
            captured = [];
            _closureLabelLetLiteralCaptures[closureLabel] = captured;
        }

        captured.Add((definition, type));
    }

    // Whether every closure the let can hold has a complete counted copy by itself, by this
    // lowering's labels.
    private bool IsSoundLetLiteral(LetLiteralKey definition)
        => IsSoundLetLiteral(definition, []);

    // Each let is decided once: a chain of functions, each calling the two before it, reaches its
    // first one along more paths than anyone can walk. A let reached again while its soundness is
    // being decided is taken as unsound, and it is: it captures itself, whichever let was asked first.
    private bool IsSoundLetLiteral(LetLiteralKey definition, Dictionary<LetLiteralKey, bool> decided)
    {
        if (!decided.TryAdd(definition, false))
        {
            return decided[definition];
        }

        if (!_letLiteralUnknownLets.Contains(definition)
            && _letLiteralClosureLabels.TryGetValue(definition, out HashSet<string>? labels)
            && labels.Count > 0
            && labels.All(label => IsSelfContainedClosureLabel(label, decided)
                && (!_arenaClosureTwinLabels.TryGetValue(label, out string? twin) || twin is null || IsSelfContainedClosureLabel(twin, decided))))
        {
            decided[definition] = true;
        }

        return decided[definition];
    }

    private bool IsSelfContainedClosureLabel(string label, Dictionary<LetLiteralKey, bool> decided)
    {
        if (!_closureLayoutsByLabel.TryGetValue(label, out (IReadOnlyList<string> Captures, int Records) layout) || layout.Records != 0)
        {
            return false;
        }

        return layout.Captures.Count == 0
            || (IsEnvironmentOwnedWhenCopiedLabel(label)
                && _closureLabelCapturesNoClosure.GetValueOrDefault(label)
                && !AppliedResultMayBorrowEnvironment(label)
                && (!_closureLabelCapturedLetLiterals.TryGetValue(label, out HashSet<LetLiteralKey>? captured)
                    || captured.All(let => IsSoundLetLiteral(let, decided))));
    }

    private HashSet<LetLiteralKey> SoundLetLiterals()
    {
        Dictionary<LetLiteralKey, bool> decided = [];
        return [.. _letLiteralClosureLabels.Keys.Where(definition => IsSoundLetLiteral(definition, decided))];
    }

    // Whether a capture this lowering asked about is bound to a let it found sound: only then can a
    // second lowering rely on a let, and with no function type to admit either, it would lower the
    // program again only to throw the result away.
    private bool QueriedLetLiteralIsSound(HashSet<LetLiteralKey> sound)
        => _queriedLetLiterals.Any(sound.Contains);

    // The function types a label's coverage still depends on through captures bound to lets of
    // lambda literals: none for a let found sound, the captured closure's type otherwise.
    private IEnumerable<TypeRef> UnsoundLetLiteralCaptureTypes(string label)
        => _closureLabelLetLiteralCaptures.TryGetValue(label, out List<(LetLiteralKey Definition, TypeRef Type)>? captured)
            ? captured.Where(capture => !IsSoundLetLiteral(capture.Definition)).Select(capture => capture.Type)
            : [];

    // A let this lowering relied on whose labels, as it made them, are not all sound would leave an
    // arena pointer in a counted closure.
    private bool AgreesWithLetLiteralCaptures()
    {
        foreach (LetLiteralKey definition in _reliedLetLiterals)
        {
            if (!IsSoundLetLiteral(definition))
            {
                if (Environment.GetEnvironmentVariable("ASHES_CLOSURE_DATA_TRACE") is not null)
                {
                    Console.Error.WriteLine($"closure-data disagreement: let literal {definition.Name}");
                }

                return false;
            }
        }

        return true;
    }
}
