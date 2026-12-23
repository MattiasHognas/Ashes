namespace Ashes.Semantics;

/// <summary>
/// The hand-over of kept owners to a caller that cannot name the function it calls (a closure
/// parameter, or a function whose contract is not known yet). Such a caller knows neither the
/// function's identity nor the type of what it hands over, so its request cell names no one (a
/// cleared second word) and the function answers with an owner of any type: a reference-counted
/// closure that is never applied, whose environment holds the kept owners and whose dropper
/// releases them. The caller keeps, releases and hands on that closure like any other owner.
/// </summary>
public sealed partial class Lowering
{
    private static bool ErasedKeptOwnerEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ERASEDKEPTOWNER") is null;

    private const long UnnamedKeptOwnerIdentity = 0;

    private static readonly KeptOwnerContract ErasedKeptOwnerContract =
        new(UnnamedKeptOwnerIdentity, new TypeRef.TFun(new TypeRef.TInt(), new TypeRef.TInt()));

    private string? _erasedKeptOwnerBodyLabel;

    // The contract of a call whose callee has none this lowering knows.
    private KeptOwnerContract? UnnamedKeptOwnerContract(TypeRef resultType)
        => ErasedKeptOwnerEnabled
            && KeptOwnerHandOverEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && Prune(resultType) is not TypeRef.TFun
            && ResultHandsKeptOwnersOver(resultType)
            ? ErasedKeptOwnerContract
            : null;

    // Whether the request cell's second word names this function, or no one.
    private int EmitKeptOwnerNamedHere(int namedTemp, int identityTemp)
    {
        int mineTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(mineTemp, namedTemp, identityTemp));
        if (!ErasedKeptOwnerEnabled)
        {
            return mineTemp;
        }

        int unnamedTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(unnamedTemp, UnnamedKeptOwnerIdentity));
        int anyoneTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(anyoneTemp, namedTemp, unnamedTemp));
        int acceptedTemp = NewTemp();
        Emit(new IrInst.OrInt(acceptedTemp, mineTemp, anyoneTemp));
        return acceptedTemp;
    }

    // What the function writes into the cell: the kept owners as they are for a caller that named
    // it, and the closure owning them for one that did not.
    private int EmitErasedKeptOwnerWhenUnnamed(int cellTemp, int bagTemp, TypeRef bagType)
    {
        if (!ErasedKeptOwnerEnabled)
        {
            return bagTemp;
        }

        int answerSlot = NewLocal();
        Emit(new IrInst.StoreLocal(answerSlot, bagTemp));
        string namedLabel = NewLabel("kept_owners_named");
        int namedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(namedTemp, cellTemp, 8));
        int unnamedTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(unnamedTemp, UnnamedKeptOwnerIdentity));
        int anyoneTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(anyoneTemp, namedTemp, unnamedTemp));
        Emit(new IrInst.JumpIfFalse(anyoneTemp, namedLabel));
        // An empty answer owns nothing and stays empty.
        EmitSkipUnlessReferenceCounted(bagTemp, namedLabel);
        Emit(new IrInst.StoreLocal(answerSlot, EmitOwningClosure(bagTemp, bagType)));
        Emit(new IrInst.Label(namedLabel));
        int answerTemp = NewTemp();
        Emit(new IrInst.LoadLocal(answerTemp, answerSlot));
        return answerTemp;
    }

    // A reference-counted closure nothing applies, whose dropper releases the counted value it owns.
    private int EmitOwningClosure(int ownedTemp, TypeRef ownedType)
    {
        int environmentTemp = NewTemp();
        Emit(new IrInst.Alloc(environmentTemp, 8, RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(environmentTemp, 0, ownedTemp));
        int closureTemp = NewTemp();
        Emit(new IrInst.MakeClosure(closureTemp, ErasedKeptOwnerBody(), environmentTemp, 8, RuntimeManaged: true));
        int dropperTemp = NewTemp();
        Emit(new IrInst.LoadFuncAddr(dropperTemp, SynthesizeRuntimeManagedClosureDropper([(0, ownedType)])));
        Emit(new IrInst.StoreMemOffset(closureTemp, 24, dropperTemp));
        return closureTemp;
    }

    // The body of the owning closure, which nothing applies.
    private string ErasedKeptOwnerBody()
    {
        if (_erasedKeptOwnerBodyLabel is { } existing)
        {
            return existing;
        }

        string label = $"__rc_kept_owner_{_nextLambdaId++}";
        _erasedKeptOwnerBodyLabel = label;
        SynthesizedBodyState saved = BeginSynthesizedBody();
        NewLocal(); // slot 0: env (implicit)
        NewLocal(); // slot 1: argument (implicit)
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(resultTemp, 0));
        Emit(new IrInst.Return(resultTemp));
        AddFunction(
            new IrFunction(label, new List<IrInst>(_inst), _nextLocalSlot, _nextTempSlot, true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.StructuralOwnerDropper,
                CompilerOwner: new CompilerFunctionOwner(CompilerFunctionOwnerKind.RuntimeLayout, "kept-owner"),
                StableDiscriminator: "kept-owner"));
        RestoreEnclosingBodyState(saved);
        return label;
    }
}
