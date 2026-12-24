using Ashes.Frontend;

namespace Ashes.Semantics;

// The stage of a generic function that captures a list of functions whose type stays open:
//
//     let recursive sum fs acc = match fs with | [] -> acc | f :: rest -> sum(rest)(acc + f(1))
//
// The closure of the second stage captures `fs: List(Int -> a)`. The label's coverage judges the
// elements' open type by the facts, as it does a single captured closure of an open type, and
// promised a complete copy; the normalizer was then refused, because the list's own layout rule
// admits closed function types only. The label lacked the bit its coverage promised, its type
// (`a -> a`) can be any function type, and every admission of the program was given up for it. The
// list is copied cell by cell with each closure through its own normalizer, whatever its type, so
// the normalizer takes the list where the coverage does. Like a single closure of an open type it is
// refused in the lowering made without such answers (GRC_NO_OPENCLOSURELISTCAPTURE).
public sealed partial class Lowering
{
    private static bool OpenClosureListCaptureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OPENCLOSURELISTCAPTURE") is null;

    private bool IsListOfOpenAdmittedClosures(TypeRef type)
        => OpenClosureListCaptureEnabled
            && !_refusesOpenCaptures
            && ListCaptureNormalizeEnabled
            && ClosureListHeadRuleEnabled
            && CapturedClosureNormalizeEnabled
            && Prune(type) is TypeRef.TList list
            && Prune(list.Element) is TypeRef.TFun element
            && ValueTypeRemainsAbstract(ResolveTypeDeep(element))
            && IsCapturedClosureTypeAdmitted(element);

    // The function type a captured closure, or a captured list of closures, is copied under.
    private TypeRef CapturedFunctionType(TypeRef type)
        => Prune(type) is TypeRef.TList list ? Prune(list.Element) : type;
}
