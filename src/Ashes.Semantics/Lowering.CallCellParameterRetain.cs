using Ashes.Frontend;

namespace Ashes.Semantics;

// An arena constructor cell handed to a call inside a loop's successor holds a reference to the loop
// parameter, or to the field of one, it is built around (`loop(i + 1)(cut(use(One(st))))`). The
// frame of the call releases such a reference only when the callee's result may keep the argument;
// for any other callee it was nobody's, and so it was for a trait's method and a constrained function
// (`loop(i + 1)(Adv.adv(Run(go = st.go))(st))`), whose calls open no frame. The reference goes to an
// owned slot, released at the back edge once the successors hold references of their own
// (GRC_NO_CALLCELLPARAMETERRETAIN).
//
// A call whose body is written out in its place binds the cell with a let there and is no call any
// more (`loop(i + 1)(cut(read(Rec(txt = st, num = i))))`). What tells such a cell from the successor's
// own is its type: a successor that is a text holds no record (GRC_NO_READCELLPARAMETERRETAIN).
public sealed partial class Lowering
{
    private bool InArgumentOfCallInsideLoop
        => _loweringCallArgumentInsideSuccessor || _constrainedCallArgument is not null;

    private bool KeepsCallCellParameterRetain(TypeRef type, TypeRef cellType)
        => GeneralRcEnabled
            && !_inCoroutineBody
            && Environment.GetEnvironmentVariable("GRC_NO_CALLCELLPARAMETERRETAIN") is null
            && !CanArenaReset(Prune(type))
            && !ContainsUnresolvedLayoutType(Prune(type), [])
            && (Prune(type) is not TypeRef.TFun || OwnsDictionaryCallClosureArgument(type))
            && (InArgumentOfCallInsideLoop || IsNoPartOfSuccessor(cellType));

    // The type of the constructor field being lowered, where it is known.
    private TypeRef? _constructorFieldType;

    // Whether the parameter the self call's argument being lowered becomes cannot hold such a cell, or
    // the field of the successor it is written in (`loop(i + 1)(Rec(txt = read(st with num = i)))`).
    private bool IsNoPartOfSuccessor(TypeRef cellType)
        => Environment.GetEnvironmentVariable("GRC_NO_READCELLPARAMETERRETAIN") is null
            && _tcoArgumentDestination is { } destination
            && ReferenceEquals(destination.Loop, _tcoCtx)
            && destination.Loop.ParamTypes.TryGetValue(destination.Loop.ParamSlots.IndexOf(destination.Slot), out TypeRef? successorType)
            && Prune(cellType) is TypeRef.TNamedType cell
            && (CannotHoldCellOf(successorType, cell.Symbol)
                || (_constructorFieldType is { } fieldType && CannotHoldCellOf(fieldType, cell.Symbol)));

    private bool CannotHoldCellOf(TypeRef type, TypeSymbol cell)
        => !MayHoldCellOf(type, cell, new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance));

    // A closure may capture anything, and a type that is not known may turn out to be anything.
    private bool MayHoldCellOf(TypeRef type, TypeSymbol cell, HashSet<TypeSymbol> met)
        => Prune(type) switch
        {
            TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune
                or TypeRef.TBigInt or TypeRef.TStr or TypeRef.TBytes => false,
            TypeRef.TList list => MayHoldCellOf(list.Element, cell, met),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => MayHoldCellOf(element, cell, met)),
            TypeRef.TNamedType named => ReferenceEquals(named.Symbol, cell)
                || BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                || named.Symbol.Constructors.Count == 0
                || named.TypeArgs.Any(argument => MayHoldCellOf(argument, cell, met))
                || (met.Add(named.Symbol)
                    && named.Symbol.Constructors.Any(constructor => Enumerable.Range(0, constructor.Arity)
                        .Any(index => MayHoldCellOf(InstantiateConstructorParameterType(constructor, index, named), cell, met)))),
            _ => true,
        };

    // Called where the retain has just been emitted, in the branch that takes it.
    private bool KeepCallCellParameterRetain(int retainedTemp, TypeRef type, TypeRef cellType)
    {
        if (!KeepsCallCellParameterRetain(type, cellType) && !IsMatchedCellArgument(type))
        {
            return false;
        }

        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot);
        Emit(new IrInst.StoreLocal(ownedSlot, retainedTemp));
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(type));
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, Prune(type), owned.Binders, ownedSlot);
        NoteMatchedCellOwner(owned);
        return true;
    }

    // The unchanged fields of the parameter a record update handed to such a call takes over
    // (`loop(i + 1)(Adv.adv(st with num = i)(st))`): the updated record is an arena cell as well. A
    // retain that waits for the parameter's placement takes its store away with it when the
    // parameter stays in the arena.
    private bool KeepCallCellUpdateFieldRetain(int loadedTemp, int retainedTemp, TypeRef type, TypeRef recordType)
    {
        if (retainedTemp == loadedTemp || DefinitionOf(retainedTemp) is not IrInst.RcDup retain)
        {
            return false;
        }

        if (retain.RuntimeManaged)
        {
            return KeepCallCellParameterRetain(retainedTemp, type, recordType);
        }

        if (!KeepsCallCellParameterRetain(type, recordType) || !IsPendingTcoParameterAggregateRetain(retainedTemp))
        {
            return false;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, retainedTemp));
        _ = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(type));
        _markerIterationUpdateFieldOwners.Add((TempNoteScopeKey, retainedTemp, ownedSlot));
        return true;
    }
}
