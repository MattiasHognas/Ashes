using Ashes.Frontend;

namespace Ashes.Semantics;

// An `if` or `match` choosing between a counted closure an arm produced (a literal over a value the
// function owns, a call's owned closure) and a closure literal that captures nothing (`| [] -> given
// (u) -> "n"`): the literal was built in the arena, so the join owned its value on some arms only, the
// function could not promise its caller an owned result, and the counted closure leaked with
// everything it captured. The literal has no environment, so it is built on the reference-counted heap
// instead, and the join owns its value on every arm (GRC_NO_CAPTURELESSCLOSUREARM). A literal beside an
// arm that leaves by a loop's back edge joins no counted closure and stays in the arena.
public sealed partial class Lowering
{
    private bool PromotesCapturelessClosureArms(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_CAPTURELESSCLOSUREARM") is null
            && GeneralRcEnabled
            && !_inCoroutineBody
            && AllowsAsyncIndependentRcPlacement
            && AllowsOrdinaryRcPlacement
            && Prune(resultType) is TypeRef.TFun;

    private void PromoteCapturelessClosureArms(IReadOnlyList<(int Temp, Expr Body)> arms, TypeRef resultType)
    {
        if (!PromotesCapturelessClosureArms(resultType))
        {
            return;
        }

        List<int> literals = [];
        foreach ((int temp, Expr body) in arms)
        {
            if (body is Expr.Lambda && DefinitionOf(temp) is IrInst.MakeClosure { RuntimeManaged: false, EnvSizeBytes: 0 })
            {
                literals.Add(temp);
            }
            else if (!IsRuntimeManagedResultTemp(temp) || !(IsNewlyProducedRcTemp(temp) || IsFreshRuntimeManagedClosure(temp, 0)))
            {
                return;
            }
        }

        if (literals.Count == arms.Count)
        {
            return;
        }

        foreach (int literal in literals)
        {
            int index = _inst.FindLastIndex(instruction => instruction is IrInst.MakeClosure make && make.Target == literal);
            _inst[index] = (IrInst.MakeClosure)_inst[index] with { RuntimeManaged = true };
            MarkRuntimeManagedTemp(literal, type: Prune(resultType), ownership: LoweredTempOwnershipKind.NewlyProduced);
        }
    }

    // The arms of a match, their ownership read again once a literal was promoted.
    private List<MatchArmResultOwnership>? PromoteCapturelessClosureMatchArms(
        List<MatchArmResultOwnership>? arms,
        IReadOnlyList<MatchCase> cases,
        TypeRef resultType)
    {
        if (arms is null || arms.Count != cases.Count || arms.Any(arm => arm.Store is null) || !PromotesCapturelessClosureArms(resultType))
        {
            return arms;
        }

        PromoteCapturelessClosureArms([.. arms.Select((arm, index) => (arm.Store!.Source, cases[index].Body))], resultType);
        return [.. arms.Select(arm => arm with
        {
            RuntimeManaged = arm.RuntimeManaged || IsRuntimeManagedResultTemp(arm.Store!.Source),
            NewlyProduced = arm.NewlyProduced || IsNewlyProducedRcTemp(arm.Store!.Source),
        })];
    }
}
