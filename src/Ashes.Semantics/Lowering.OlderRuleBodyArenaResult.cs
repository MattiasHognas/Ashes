namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool OlderRuleBodyArenaResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OLDERRULEBODYARENARESULT") is null;

    // An await-free body keeps to the older rules wherever it stands. Written inside a suspending
    // body that follows the contract (`await Ashes.Task.task(build(n))`), it was still taken for a
    // part of that body: its calls did not ask for the arena form, and the counted result a callee
    // handed over was copied into the arena and left (GRC_NO_NESTEDTASKBODYOLDERRULES).
    private T OutsideAsyncBodyContract<T>(Func<T> lower)
    {
        bool saved = _asyncBodyContract;
        if (Environment.GetEnvironmentVariable("GRC_NO_NESTEDTASKBODYOLDERRULES") is null)
        {
            _asyncBodyContract = false;
        }

        T lowered = lower();
        _asyncBodyContract = saved;
        return lowered;
    }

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
