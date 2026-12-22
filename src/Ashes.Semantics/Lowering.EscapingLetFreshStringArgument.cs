using Ashes.Frontend;

namespace Ashes.Semantics;

// A let bound to a closure of a declined type built over a string computed from an owner (`let s = ..
// in let g = tailOf(s + "x") in .. g`). Its value names the owner, so the let was taken to view the
// owner's bytes, and the owner was kept for the program behind the scope's result. A string the
// caller owns on the reference-counted heap, or one it has just built, holds its bytes itself and is
// never a view: whatever the closure reads out of it, no byte of the owner is among it. An owner every occurrence of which
// in the let's value sits in such an argument, or was handed over as an arena copy, is not viewed
// (GRC_NO_ESCAPINGLETFRESHSTRINGARGUMENT).
public sealed partial class Lowering
{
    private static bool EscapingLetFreshStringArgumentEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGLETFRESHSTRINGARGUMENT") is null;

    // The owned string arguments of the calls an escaping let's value is made by, with their call.
    private readonly Dictionary<Expr, Expr.Call> _escapingLetOwnedStringArguments = new(ReferenceEqualityComparer.Instance);

    private void NoteOwnedStringArgumentOfEscapingLet(Expr.Call call, Expr argument, int argumentTemp, TypeRef argumentType, TypeRef finalResultType)
    {
        if (EscapingLetFreshStringArgumentEnabled
            && _escapingLetValueCalls.Contains(call)
            && Prune(argumentType) is TypeRef.TStr or TypeRef.TBytes
            && (IsFreshRuntimeArgument(argument, argumentTemp) || IsBuiltString(argumentTemp))
            && IsDeclinedClosureResult(finalResultType))
        {
            _escapingLetOwnedStringArguments[argument] = call;
        }
    }

    // A concatenation or a rendered number is written into an allocation of its own in the arena too.
    private bool IsBuiltString(int temp)
        => DefinitionOf(temp) is IrInst.ConcatStr or IrInst.TextFromInt or IrInst.TextFromFloat;

    // Removes the arguments of these calls and returns the occurrences of each name in them.
    private Dictionary<string, int> TakeOwnedStringArgumentOccurrences(List<Expr.Call> calls)
    {
        Dictionary<string, int> total = new(StringComparer.Ordinal);
        foreach ((Expr argument, Expr.Call call) in _escapingLetOwnedStringArguments.ToList())
        {
            if (!calls.Contains(call, ReferenceEqualityComparer.Instance))
            {
                continue;
            }

            _escapingLetOwnedStringArguments.Remove(argument);
            Dictionary<string, int> occurrences = FreeVars(argument, new HashSet<string>(StringComparer.Ordinal)).ToDictionary(name => name, _ => 0, StringComparer.Ordinal);
            CountNameOccurrences(argument, occurrences);
            foreach ((string name, int count) in occurrences)
            {
                total[name] = total.GetValueOrDefault(name) + count;
            }
        }

        return total;
    }
}
