namespace Ashes.Semantics;

/// <summary>
/// What the lowering asks about a type at every call, argument and result, answered by walking the
/// constructors of everything the type reaches. A compiler's syntax tree or state reaches hundreds
/// of types, and each question was a walk of all of them. Declarations do not change while a program
/// is lowered, so the answer for a type without open parts is found once and remembered.
/// </summary>
public sealed partial class Lowering
{
    private enum TypeQuestion
    {
        HoldsNoArenaClosure,
        ResultCopyHoldsNoClosure,
        ReachesNonRegularType,
        ContainsFunctionOrBigInt,
        MayHoldHiddenReference,
        HoldsClosurePart,
        HoldsClosureInField,
        CanDropValueGraph,
        HoldsDeclinedClosure,
        HoldsMixedHolder,
    }

    private readonly Dictionary<TypeRef, bool>?[] _rememberedTypeAnswers = new Dictionary<TypeRef, bool>?[Enum.GetValues<TypeQuestion>().Length];

    // The labels the admission of a closure type was judged by when the answers were remembered: some
    // of the questions ask for it.
    private IReadOnlyList<ClosureLabelFact>? _rememberedTypeAnswersFacts;

    // The answer of a walk that starts at the type. The walk itself gets sets of its own: a caller
    // going on with an empty set of its own walks again what this one passed, to the same answer.
    private bool RememberedTypeAnswer(TypeQuestion question, TypeRef type, Func<Lowering, TypeRef, bool> walk)
    {
        TypeRef pruned = Prune(type);
        if (!HasLastingTypeAnswers(pruned))
        {
            return walk(this, pruned);
        }

        if (!ReferenceEquals(_rememberedTypeAnswersFacts, _closureLabelFacts))
        {
            Array.Clear(_rememberedTypeAnswers);
            _rememberedTypeAnswersFacts = _closureLabelFacts;
        }

        Dictionary<TypeRef, bool> answers = _rememberedTypeAnswers[(int)question] ??= new(ConcreteTypeRefEqualityComparer.Instance);
        if (!answers.TryGetValue(pruned, out bool answer))
        {
            answer = walk(this, pruned);
            answers[pruned] = answer;
        }

        return answer;
    }

    // A type with a variable may answer otherwise once the variable is bound, and so may a function
    // type with a capability row, by which its admission is told apart.
    private bool HasLastingTypeAnswers(TypeRef type)
    {
        switch (Prune(type))
        {
            case TypeRef.TVar or TypeRef.TTypeParam or TypeRef.TRow or TypeRef.TCapability:
                return false;
            case TypeRef.TFun function:
                return function.Row is null && HasLastingTypeAnswers(function.Arg) && HasLastingTypeAnswers(function.Ret);
            case TypeRef.TList list:
                return HasLastingTypeAnswers(list.Element);
            case TypeRef.TPtr pointer:
                return HasLastingTypeAnswers(pointer.Pointee);
            case TypeRef.TTuple tuple:
                return HaveLastingTypeAnswers(tuple.Elements);
            case TypeRef.TNamedType named:
                return HaveLastingTypeAnswers(named.TypeArgs);
            default:
                return true;
        }
    }

    private bool HaveLastingTypeAnswers(IReadOnlyList<TypeRef> types)
    {
        for (int index = 0; index < types.Count; index++)
        {
            if (!HasLastingTypeAnswers(types[index]))
            {
                return false;
            }
        }

        return true;
    }
}
