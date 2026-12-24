namespace Ashes.Semantics;

/// <summary>
/// A function whose closure reads nothing that can die before the program does: its environment is
/// empty, or holds nothing but local functions lifted to the top level that are such functions
/// themselves (<c>let length xs = (let recursive go .. in go(0)(xs))</c>, whose <c>go</c> is lifted). A
/// closure capturing it owns nothing of it. Before the lift such a function captured nothing. Taken
/// for one with an environment of its own, it cost every closure reading it the counted form: the
/// closure stayed in the arena and its owners with it, and a counted copy of it was made without its
/// captures (<c>GRC_NO_LIFTEDFUNCTIONSTATICCAPTURE</c>).
/// </summary>
public sealed partial class Lowering
{
    private readonly HashSet<string> _staticClosureLabels = new(StringComparer.Ordinal);

    // Asked where the function's closure is made, whose scopes know the functions it captures.
    private void NoteStaticClosureLabel(string label, IReadOnlyList<string> captures, int recordCount)
    {
        bool isStatic = recordCount == 0 && captures.All(IsLiftedStaticFunction);
        if (isStatic)
        {
            _ = _staticClosureLabels.Add(label);
        }
        else
        {
            _ = _staticClosureLabels.Remove(label);
        }
    }

    private bool IsLiftedStaticFunction(string name)
        => IsLiftedLocalFunction(name)
            && Environment.GetEnvironmentVariable("GRC_NO_LIFTEDFUNCTIONSTATICCAPTURE") is null
            && Lookup(name) is not Binding.Self
            && TryResolveKnownFunctionLabel(name, out string label)
            && IsStaticClosureLabel(label);

    private bool IsStaticClosureLabel(string label) => _staticClosureLabels.Contains(label);
}
