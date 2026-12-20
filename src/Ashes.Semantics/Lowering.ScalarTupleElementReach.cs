using Ashes.Frontend;

namespace Ashes.Semantics;

// A tuple element of a scalar type (`(renderer(cases)(env), length(render(cases)))`'s Int) holds no
// pointer, whatever its value was computed from. The walk for the owned slots a function's result
// reaches (LocalSlotsReachingTemps) followed every operand back from the element: through the call
// computing the length into the owned slot it read, which was then never released behind the result
// (GRC_NO_SCALARTUPLEELEMENTREACH). Temps are numbered per function, so the set is kept per
// instruction list.
public sealed partial class Lowering
{
    private static bool ScalarTupleElementReachEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SCALARTUPLEELEMENTREACH") is null;

    private readonly Dictionary<List<IrInst>, HashSet<int>> _scalarTupleElementTemps = new(ReferenceEqualityComparer.Instance);

    private void RecordTupleElementProvenance(int tupleTemp, List<LoweredValue> elements)
    {
        RecordAggregateBytesProvenance(tupleTemp, elements);
        NoteScalarTupleElements(elements);
    }

    private void NoteScalarTupleElements(List<LoweredValue> elements)
    {
        if (!ScalarTupleElementReachEnabled)
        {
            return;
        }

        foreach (LoweredValue element in elements)
        {
            if (Prune(element.Type) is TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune)
            {
                if (!_scalarTupleElementTemps.TryGetValue(_inst, out HashSet<int>? temps))
                {
                    temps = [];
                    _scalarTupleElementTemps.Add(_inst, temps);
                }

                temps.Add(element.Temp);
            }
        }
    }

    private bool IsScalarTupleElementTemp(int temp)
        => _scalarTupleElementTemps.TryGetValue(_inst, out HashSet<int>? temps) && temps.Contains(temp);
}
