using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The owners behind an arena record holding a closure (`Box(names = h, run = (given (n) -> ...h...))`
/// built over `[s, "z"]`). The record owns nothing, so the reference its argument took of a string,
/// and a string parameter the function owns but cannot prove out of the record's reach, were left
/// with nobody. Both are kept beside the record until the function returns, and handed to a caller
/// that names the function when it returns the record (GRC_NO_OWNERSBEHINDCLOSURERECORD).
/// </summary>
public sealed partial class Lowering
{
    private static bool OwnersBehindClosureRecordEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNERSBEHINDCLOSURERECORD") is null;

    // A named type with a function in one of its fields, directly or through other parts, or a
    // list of such values: a loop collecting the records its calls return
    // (`collect(i - 1)(carried(0)(n)(Apply(f)) :: acc)`) keeps the owners each call handed over, and
    // its list borrows them as one record does (GRC_NO_CLOSURERECORDLISTOWNERS).
    private bool IsRecordHoldingClosure(TypeRef type)
        => OwnersBehindClosureRecordEnabled
            && RecordOf(Prune(type)) is TypeRef.TNamedType named
            && HoldsClosureInField(named, new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance));

    private TypeRef RecordOf(TypeRef type)
        => type is TypeRef.TList list && Environment.GetEnvironmentVariable("GRC_NO_CLOSURERECORDLISTOWNERS") is null
            ? RecordOf(Prune(list.Element))
            : type;

    private bool HoldsClosureInField(TypeRef type, HashSet<TypeSymbol> visited)
        => visited.Count == 0
            ? RememberedTypeAnswer(TypeQuestion.HoldsClosureInField, type, static (lowering, asked) =>
                lowering.WalkHoldsClosureInField(asked, new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance)))
            : WalkHoldsClosureInField(type, visited);

    private bool WalkHoldsClosureInField(TypeRef type, HashSet<TypeSymbol> visited)
        => Prune(type) switch
        {
            TypeRef.TFun => true,
            TypeRef.TList list => HoldsClosureInField(list.Element, visited),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => HoldsClosureInField(element, visited)),
            TypeRef.TNamedType named => visited.Add(named.Symbol)
                && named.Symbol.Constructors.Any(constructor => Enumerable.Range(0, constructor.Arity)
                    .Any(index => HoldsClosureInField(InstantiateConstructorParameterType(constructor, index, named), visited))),
            _ => false,
        };

    // The references a call's arena argument took, when the call's result may still read them: they
    // used to be kept for good.
    private void KeepArgumentRetainsBehindClosureRecord(CallArgumentRetainFrame frame, (int Temp, TypeRef Type) result)
    {
        if (!GeneralRcEnabled || _inCoroutineBody || !(IsRecordHoldingClosure(result.Type) || IsClosureReadingArgumentRetains(result) || IsBytesHolderReadingArgumentRetains(result.Type)))
        {
            return;
        }

        foreach ((int temp, TypeRef type, int pendingSlot) in frame.Retains)
        {
            if (pendingSlot < 0 && !ContainsUnresolvedLayoutType(Prune(type), []) && !StoredIntoOwnedSlot(temp))
            {
                KeepOwnerBehindArenaValue(temp, Prune(type), result.Temp);
                _ = _argumentRetainLists.Add((_inst, _generalRcOwnedSlots[^1].Slot));
            }
        }
    }

    private readonly HashSet<(List<IrInst> Body, int Slot)> _argumentRetainLists = [];

    // Behind a record of a closure and counted fields a slot goes to the asking caller only for what it
    // is known to hold, since it may hold the returned record itself. The references a call's
    // argument took (`inner(0)(m)(let x = Run(name = "n", go = f, jobs = js) in Run(name = "p", go = g,
    // jobs = x.jobs))`, `js` the tail of a list the round owns) were left out of that, and the caller
    // got the round's other owners only. Each is a reference the argument's cell took for itself
    // (GRC_NO_ARGUMENTRETAINLISTHANDED).
    private bool IsArgumentRetainList(GeneralRcOwnedSlot owned)
        => Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTRETAINLISTHANDED") is null
            && _argumentRetainLists.Contains((_inst, owned.Slot));

    // A call returning a bare closure that is not its own owner (`let o = mk(xs) in pick([o])`, the
    // function type declined by the closure data gate, `pick` answering the head as it found it)
    // may read the references its arena argument took just as a record does, and they were kept for
    // good the same way: the closure the literal's cell retained, with all it captures, on every
    // call (GRC_NO_ARGUMENTRETAINSBEHINDCLOSURERESULT).
    private bool IsClosureReadingArgumentRetains((int Temp, TypeRef Type) result)
        => Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTRETAINSBEHINDCLOSURERESULT") is null
            && Prune(result.Type) is TypeRef.TFun function
            && !ContainsUnresolvedLayoutType(function, []);

    // A pair or list with Bytes in it stays in the arena where the bytes are a text read under
    // another type (`let w = fromText(s) in keep((w, "m"))`, `keep` answering its argument): the
    // reference the argument's cell took of the text was left to nobody behind such a result as well
    // (GRC_NO_ARGUMENTRETAINSBEHINDBYTESRESULT).
    private bool IsBytesHolderReadingArgumentRetains(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTRETAINSBEHINDBYTESRESULT") is null
            && !ContainsUnresolvedLayoutType(resultType, [])
            && ContainsBytesLayout(resultType, new HashSet<TypeSymbol>());

    // At the return, an owned string parameter the record may hold or view.
    private void KeepStringParameterBehindClosureRecord(int argumentSlot, TypeRef parameterType, int bodyTemp, TypeRef resultType)
    {
        if (!GeneralRcEnabled || _inCoroutineBody || Prune(parameterType) is not TypeRef.TStr || !IsRecordHoldingClosure(resultType))
        {
            return;
        }

        if (ReturnsCountedCopyOfStringRecord(parameterType, resultType, bodyTemp))
        {
            ShareStringParameterWithRecordClosures(argumentSlot, bodyTemp);
        }

        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, argumentSlot));
        KeepOwnerBehindArenaValue(ownedTemp, Prune(parameterType), bodyTemp);

        // The list holds the parameter's own reference and nothing else, so it goes to a caller that asks
        // with the other owners (`let trimmedPair h = Pair2(first = "p", inner = trimmed(h), again =
        // h)` called through a function a loop received): the caller got those of `trimmed` only, and
        // the text was left behind on every call (GRC_NO_STRINGPARAMETERLISTHANDED).
        if (Environment.GetEnvironmentVariable("GRC_NO_STRINGPARAMETERLISTHANDED") is null)
        {
            _ = _argumentRetainLists.Add((_inst, _generalRcOwnedSlots[^1].Slot));
        }
    }
}
