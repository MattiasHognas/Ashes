namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool OlderRuleBodyArenaResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OLDERRULEBODYARENARESULT") is null;

    // A task body outside the contract keeps every value in the arena and owns no counted one, while
    // the functions it calls follow the contract and would hand it a counted result. Its calls ask
    // for the arena form: the callee copies its result into the arena and releases its own.
    private bool RequestsArenaResultInOlderRuleBody(TypeRef resultType)
        => OlderRuleBodyArenaResultEnabled
            && AsyncCalleeContractEnabled
            && _inCoroutineBody
            && !_asyncBodyContract
            && Prune(resultType) is not TypeRef.TFun
            && !CanArenaReset(Prune(resultType))
            && !ContainsUnresolvedLayoutType(resultType, [])
            && CanNormalizeRuntimeManagedResultIntoArena(resultType);
}
