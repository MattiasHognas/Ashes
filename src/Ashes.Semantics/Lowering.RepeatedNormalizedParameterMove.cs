namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The entry-normalized parameter is owned once, and a reference-counted aggregate storing a read
    // of it takes that reference over without a retain. An aggregate literal naming it twice
    // (`EQual(name, name)`, `(name, name)`, `Pair(name, EVar(name))`) handed one reference to two
    // fields, and releasing the aggregate released the parameter twice. The reads of one literal nest
    // (an aggregate and the aggregates among its arguments) are counted, and every read after the
    // first takes a reference of its own.
    private int _normalizedParameterMovesInNest = -1;

    private static bool RepeatedNormalizedParameterMoveEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_REPEATEDNORMALIZEDPARAMMOVE") is null;

    private int EnterNormalizedParameterMoveNest()
    {
        int saved = _normalizedParameterMovesInNest;
        if (saved < 0)
        {
            _normalizedParameterMovesInNest = 0;
        }

        return saved;
    }

    private void LeaveNormalizedParameterMoveNest(int saved)
    {
        if (saved < 0)
        {
            _normalizedParameterMovesInNest = -1;
        }
    }

    // A function body starts outside any literal nest: a lambda lowered inside an aggregate's
    // argument has its own parameter and its own reads.
    private int SuspendNormalizedParameterMoveNest()
    {
        int saved = _normalizedParameterMovesInNest;
        _normalizedParameterMovesInNest = -1;
        return saved;
    }

    private void ResumeNormalizedParameterMoveNest(int saved)
        => _normalizedParameterMovesInNest = saved;

    private int RetainRepeatedNormalizedParameterMove(int temp, TypeRef type)
    {
        if (!RepeatedNormalizedParameterMoveEnabled || _normalizedParameterMovesInNest < 0)
        {
            return temp;
        }

        _normalizedParameterMovesInNest++;
        if (_normalizedParameterMovesInNest == 1)
        {
            return temp;
        }

        if (MayUseEmptyListRepresentation(Prune(type)))
        {
            return EmitRuntimeManagedNullableDup(temp);
        }

        int duplicatedTemp = NewTemp();
        Emit(new IrInst.RcDup(duplicatedTemp, temp, RuntimeManaged: true));
        MarkRuntimeManagedTemp(duplicatedTemp);
        return duplicatedTemp;
    }
}
