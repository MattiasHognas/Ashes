namespace Ashes.Semantics;

// A function literal returned by a member of a recursive group that captures a resource's keeper and
// calls a member of the group (`| Ok(fh) -> given (x) -> read(fh)(both(x - 1))`). The member's name
// read there is a closure rebuilt over the running function's environment, which the literal's
// counted copy copies through that function's own copier. The literal therefore owns everything it
// captures as soon as the member's function type is admitted, which is asked of every label of the
// type, the member's own among them. Taken as never covered, it kept its own type out of counted
// data, and the closure, with its keeper, had no owner in the caller. A function's own type is still
// open where the literal is placed, so the discovery pass settles it like that of any other capture
// (ValuesReadBeside) (GRC_NO_KEEPERBESIDEOWNNAME).
public sealed partial class Lowering
{
    private static bool KeeperBesideOwnNameEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_KEEPERBESIDEOWNNAME") is null;

    private bool IsOwnNameBesideKeeper(Binding binding, IReadOnlyList<string> captures)
        => KeeperBesideOwnNameEnabled
            && binding is Binding.Self
            && Prune(binding.Type) is TypeRef.TFun
            && captures.Any(capture => IsResourceKeeperCapture(capture) && IsCaptureCoveredByKeeper(capture, captures));

    // Whether a normalizer copies the group members the closure captures as it does any other
    // captured closure of an admitted type. The name of a function generic in a parameter it only
    // hands on is judged by its open type, as a captured closure of an open type is.
    private bool OwnsCapturedOwnNames(IReadOnlyList<string> captures, List<Binding> bindings)
        => bindings.TrueForAll(binding => binding is not Binding.Self
            || (IsOwnNameBesideKeeper(binding, captures)
                && (IsClosureTypeAdmitted(binding.Type)
                    || (UnreadCapturedValueEnabled && IsOpenCapturedClosureTypeAdmitted(binding.Type)))));
}
