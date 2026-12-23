using Ashes.Frontend;

namespace Ashes.Semantics;

// A list cell naming a let's counted value takes a reference of its own, since the let releases the
// value on the way out. Two cells left that reference to nobody:
//
// - An arena cell inside another holder (`let f = mk(n) in Some([f])`). A copy of the list out of the
//   arena takes references of its own and the arena cell releases nothing. A head of a general type
//   was kept in an owned slot; a closure of an admitted function type is kept the same way
//   (GRC_NO_ESCAPINGCELLNAMEDCLOSURE).
// - A counted cell over a fresh tail (`let f = mk(n) in f :: build(n)`). The cell took a second
//   reference of its own to the head. It takes over the first one instead, as it does a head produced
//   right there (GRC_NO_FRESHTAILCELLLETHEAD).
public sealed partial class Lowering
{
    private static bool EscapingCellNamedClosureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGCELLNAMEDCLOSURE") is null;

    private static bool FreshTailCellLetHeadEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FRESHTAILCELLLETHEAD") is null;

    // The head is a reference taken right here of a counted value a let owns, and no other rule
    // releases it.
    private bool IsCellReferenceOfCountedLet(Expr headExpression, int headTemp)
        => headExpression is Expr.Var variable
            && LookupOwnedValue(variable.Name) is { RuntimeManaged: true, PerceusPatternOwner: false, IsResource: false, IsResourceBearing: false }
            && DefinitionOf(headTemp) is IrInst.RcDup { RuntimeManaged: true }
            && !CollectsCallArgumentRetain(headTemp)
            && !IsNotedFunctionTemp(_freshHeadsOwnedBySlot, headTemp);

    private bool IsEscapingCellNamedClosureHead(TypeRef type)
        => EscapingCellNamedClosureEnabled && IsLiteralFreshClosureHead(type);

    // A literal's cell naming a let's text inside another holder (`let s = join(xs) in Box("odd")([s])`)
    // is the same arena cell: the holder's copy takes a reference of its own to the text, and the
    // cell's was released by nobody. Only a literal's cell: a cons settles the text it names by rules
    // of its own, and a slot given here released it a second time (`x :: h :: t` over the matched
    // result of the function's own call) (GRC_NO_ESCAPINGCELLNAMEDTEXT).
    private bool IsEscapingCellNamedTextHead(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGCELLNAMEDTEXT") is null
            && IsFlatCountedType(type);

    // A value of one counted block that holds no references.
    private bool IsFlatCountedType(TypeRef type)
        => Prune(type) is TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt;

    private bool FreshTailCellTakesOverLetReference(Expr.Cons cons, int headTemp)
        => FreshTailCellLetHeadEnabled && IsCellReferenceOfCountedLet(cons.Head, headTemp);
}
