using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static string StaticEvidenceParameterName(string kind, int ordinal) =>
        $"__{kind}_evidence_{ordinal}";

    private int ApplyStaticEvidenceArguments(int functionTemp, IEnumerable<int> evidenceTemps)
    {
        int applied = functionTemp;
        foreach (int evidenceTemp in evidenceTemps)
        {
            int next = NewTemp();
            Emit(new IrInst.CallClosure(next, applied, evidenceTemp));
            applied = next;
        }
        return applied;
    }

    private int NormalizeStaticEvidenceResult(int resultTemp, TypeRef resultType)
    {
        if (Prune(resultType) is not TypeRef.TFun)
        {
            return resultTemp;
        }

        int normalizedTemp = NewTemp();
        Emit(new IrInst.CopyOutClosure(
            normalizedTemp,
            resultTemp,
            RuntimeManaged: true,
            IrInst.CopyOutPurpose.RcNormalization));
        if (!GeneralRcEnabled || !StaticEvidenceClosureSlotEnabled)
        {
            MarkRuntimeManagedTemp(normalizedTemp, type: Prune(resultType));
            return normalizedTemp;
        }

        // The copy is the function's own: kept in an owned slot released at its exit (a loop
        // releases the slot's earlier value at its back edge), as a call result of the contract's
        // types is (LowerGeneralRcCallResult). Handed on as a fresh value, a copy passed to a curried
        // call (`setWith(cmp)(key)(value)(m)` with `cmp` applied to its dictionary) had no owner and
        // was left behind on every call.
        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot);
        Emit(new IrInst.StoreLocal(ownedSlot, normalizedTemp));
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(resultType));
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, Prune(resultType), owned.Binders, ownedSlot);
        int keptTemp = NewTemp();
        Emit(new IrInst.LoadLocal(keptTemp, ownedSlot));
        return keptTemp;
    }

    private static bool StaticEvidenceClosureSlotEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCECLOSURESLOT") is null;

    private static Expr PrependStaticEvidenceParameters(
        Expr body,
        IReadOnlyList<string> parameterNames,
        Func<int, string, Expr, Expr> bindParameter)
    {
        for (int index = parameterNames.Count - 1; index >= 0; index--)
        {
            string parameterName = parameterNames[index];
            body = new Expr.Lambda(parameterName, bindParameter(index, parameterName, body));
        }
        return body;
    }
}
