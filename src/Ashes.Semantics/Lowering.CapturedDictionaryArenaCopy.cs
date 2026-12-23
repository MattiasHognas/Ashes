namespace Ashes.Semantics;

// A closure a constrained function returns that passes its evidence on whole (`given (y) -> pick(x)`,
// `pick` constrained as well) captures the dictionary itself, a tuple of the trait's methods and of
// its supertraits' dictionaries, where one that calls a method captures that method alone. No copy
// covered a tuple of functions, so the closure had no arena copy, the result it was returned in was
// kept as it was, and with it every stage and evidence closure the call had made. The dictionary is
// copied into an arena cell of its own, each method as a captured method is, each supertrait's
// dictionary in turn (GRC_NO_CAPTUREDDICTIONARYARENACOPY).
public sealed partial class Lowering
{
    private bool IsCapturedDictionary(string capture, TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDDICTIONARYARENACOPY") is null
            && capture.StartsWith("__trait_", StringComparison.Ordinal)
            && IsTupleOfFunctions(type);

    private static bool IsTupleOfFunctions(TypeRef type)
        => type is TypeRef.TTuple { Elements.Count: > 0 } tuple
            && tuple.Elements.All(element => element is TypeRef.TFun || IsTupleOfFunctions(element));

    private static IEnumerable<TypeRef> FunctionsOf(TypeRef type)
        => type switch
        {
            TypeRef.TFun => [type],
            TypeRef.TTuple tuple when IsTupleOfFunctions(tuple) => tuple.Elements.SelectMany(FunctionsOf),
            _ => [],
        };

    private int EmitCapturedDictionaryCopy(int dictionaryTemp, TypeRef.TTuple type, int zeroTemp, string noCopyLabel)
    {
        int copyTemp = NewTemp();
        Emit(new IrInst.Alloc(copyTemp, type.Elements.Count * 8));
        for (int index = 0; index < type.Elements.Count; index++)
        {
            int partTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(partTemp, dictionaryTemp, index * 8));
            Emit(new IrInst.StoreMemOffset(copyTemp, index * 8, EmitArenaEnvironmentCaptureCopy(partTemp, type.Elements[index], zeroTemp, noCopyLabel)));
        }

        return copyTemp;
    }
}
