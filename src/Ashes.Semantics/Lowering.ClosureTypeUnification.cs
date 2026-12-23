namespace Ashes.Semantics;

// Whether a closure of a label's type can be a closure of the type an admission is asked for. Both
// have a type without variables when the program runs, so they can be the same only when the two
// types have a common instance: when they unify, each side's variables renamed apart, under one
// substitution and with the occurs check. A label `a -> b -> (c, a, b, Str)` is no `d -> d -> d`: d
// would be a tuple holding itself. Matching each variable by itself took it for one, and a
// constrained function of three variables returning such a tuple kept its own dictionaries' type
// out of counted data. The type may be one the lowering is still inferring: binding a variable
// only replaces it by a type, so two types that do not unify do not unify after any binding either
// (GRC_NO_CLOSURETYPEUNIFICATION).
public sealed partial class Lowering
{
    private static bool ClosureTypeUnificationEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURETYPEUNIFICATION") is null;

    // Cleared for a lowering that repeats one whose finished types were judged differently.
    private bool _unifiesOpenClosureTypes = true;

    // The types admitted because a label's type did not unify with them, and those among them asked
    // for with a variable of theirs open, which are judged again once every type is final.
    private readonly HashSet<string> _admittedByUnification = new(StringComparer.Ordinal);
    private readonly HashSet<TypeRef> _openTypesAdmittedByUnification = [];
    private bool _finishedClosureTypesDisagreed;

    private bool ClosureTypesMayMeet(TypeRef labelType, TypeRef type)
        => ClosureTypeMayBe(labelType, type) && !ClosureTypesCannotUnify(labelType, type);

    private bool ClosureTypesCannotUnify(TypeRef labelType, TypeRef type)
        => ClosureTypeUnificationEnabled
            && (_unifiesOpenClosureTypes || !ValueTypeRemainsAbstract(type))
            && !new ClosureTypeUnifier().Unifies(labelType, type);

    // The comparison a type is judged by, noting the types unification kept apart from a label's.
    private bool MayMeetJudgedType(TypeRef labelType, TypeRef type, string key)
    {
        if (!ClosureTypeMayBe(labelType, type))
        {
            return false;
        }

        if (!ClosureTypesCannotUnify(labelType, type))
        {
            return true;
        }

        _admittedByUnification.Add(key);
        return false;
    }

    // Always true: the last condition of the admission it takes note of.
    private bool NoteOpenTypeAdmittedByUnification(TypeRef type)
    {
        if (_admittedByUnification.Count > 0 && ValueTypeRemainsAbstract(type) && _admittedByUnification.Contains(Pretty(type)))
        {
            _openTypesAdmittedByUnification.Add(type);
        }

        return true;
    }

    // Whether each of those types is admitted as it was finished. Asked of no program whose
    // admissions unification decided nothing of.
    private bool FinishedClosureTypesAgree(IReadOnlyList<ClosureLabelFact> facts)
    {
        foreach (TypeRef type in _openTypesAdmittedByUnification.ToList())
        {
            if (ResolveTypeDeep(type) is TypeRef.TFun finished && !IsAdmittedByFacts(finished, facts))
            {
                _finishedClosureTypesDisagreed = true;
                return false;
            }
        }

        return true;
    }

    // First-order unification over a worklist of pairs, each met once, and one walk for cycles
    // through the substitution at the end instead of an occurs check per binding. Past the budget the
    // types are taken to unify, which refuses the admission.
    private sealed class ClosureTypeUnifier
    {
        private const int MaxSteps = 4096;

        // A type as one side reads it: the two sides' variables are never the same variable.
        private readonly record struct Term(TypeRef Type, bool OfLabel);

        // The variable of an inference variable's id or of a type parameter's symbol.
        private readonly record struct Variable(object Identity, bool OfLabel);

        private readonly Dictionary<Variable, Term> _bindings = [];
        private readonly Stack<(Term Left, Term Right)> _pending = new();
        private readonly HashSet<(TypeRef Left, bool LeftOfLabel, TypeRef Right, bool RightOfLabel)> _met = new(TermPairComparer.Instance);
        private int _steps;

        public bool Unifies(TypeRef labelType, TypeRef type)
        {
            _pending.Push((new Term(labelType, true), new Term(type, false)));
            while (_pending.TryPop(out (Term Left, Term Right) pair))
            {
                if (++_steps > MaxSteps)
                {
                    return true;
                }

                Term left = Resolve(pair.Left);
                Term right = Resolve(pair.Right);
                if (_met.Add((left.Type, left.OfLabel, right.Type, right.OfLabel)) && !Meet(left, right))
                {
                    return false;
                }
            }

            return !HasCycle();
        }

        private static Variable? VariableOf(Term term)
            => term.Type switch
            {
                TypeRef.TVar variable => new Variable(variable.Id, term.OfLabel),
                TypeRef.TTypeParam parameter => new Variable(parameter.Symbol, term.OfLabel),
                _ => null,
            };

        // A variable's binding, followed to a type that is none or to an unbound variable. Only an
        // unbound variable is ever bound, and never to itself, so the chain ends.
        private Term Resolve(Term term)
        {
            while (VariableOf(term) is { } variable && _bindings.TryGetValue(variable, out Term bound))
            {
                term = bound;
            }

            return term;
        }

        private bool Meet(Term left, Term right)
        {
            if (VariableOf(left) is { } leftVariable)
            {
                if (VariableOf(right) != leftVariable)
                {
                    _bindings.Add(leftVariable, right);
                }

                return true;
            }

            if (VariableOf(right) is { } rightVariable)
            {
                _bindings.Add(rightVariable, left);
                return true;
            }

            IReadOnlyList<TypeRef> leftParts = Parts(left.Type);
            IReadOnlyList<TypeRef> rightParts = Parts(right.Type);
            if (!SameHead(left.Type, right.Type) || leftParts.Count != rightParts.Count)
            {
                return false;
            }

            for (int index = 0; index < leftParts.Count; index++)
            {
                _pending.Push((new Term(leftParts[index], left.OfLabel), new Term(rightParts[index], right.OfLabel)));
            }

            return true;
        }

        private static bool SameHead(TypeRef left, TypeRef right)
            => (left, right) switch
            {
                (TypeRef.TNamedType leftNamed, TypeRef.TNamedType rightNamed) => string.Equals(leftNamed.Symbol.Name, rightNamed.Symbol.Name, StringComparison.Ordinal),
                (TypeRef.TUInt leftInteger, TypeRef.TUInt rightInteger) => leftInteger.Bits == rightInteger.Bits,
                _ => left.GetType() == right.GetType(),
            };

        private static IReadOnlyList<TypeRef> Parts(TypeRef type)
            => type switch
            {
                TypeRef.TFun function => [function.Arg, function.Ret],
                TypeRef.TList list => [list.Element],
                TypeRef.TTuple tuple => tuple.Elements,
                TypeRef.TNamedType named => named.TypeArgs,
                _ => [],
            };

        // Whether a variable's binding reaches the variable again. Each variable is entered once.
        private bool HasCycle()
        {
            Dictionary<Variable, bool> finished = [];
            foreach (Variable start in _bindings.Keys)
            {
                if (finished.ContainsKey(start))
                {
                    continue;
                }

                Stack<(Variable? Leaves, Term Term)> walk = new();
                Enter(start, finished, walk);
                while (walk.TryPop(out (Variable? Leaves, Term Term) entry))
                {
                    if (++_steps > MaxSteps)
                    {
                        return false;
                    }

                    if (entry.Leaves is { } left)
                    {
                        finished[left] = true;
                    }
                    else if (VariableOf(entry.Term) is not { } variable)
                    {
                        foreach (TypeRef part in Parts(entry.Term.Type))
                        {
                            walk.Push((null, new Term(part, entry.Term.OfLabel)));
                        }
                    }
                    else if (!finished.TryGetValue(variable, out bool done))
                    {
                        Enter(variable, finished, walk);
                    }
                    else if (!done)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        // The binding is walked before the variable is left, so a variable met again in between is
        // part of its own binding.
        private void Enter(Variable variable, Dictionary<Variable, bool> finished, Stack<(Variable? Leaves, Term Term)> walk)
        {
            if (!_bindings.TryGetValue(variable, out Term bound))
            {
                finished[variable] = true;
                return;
            }

            finished[variable] = false;
            walk.Push((variable, default));
            walk.Push((null, bound));
        }
    }

    // Pairs of type nodes by identity: comparing the types themselves would walk them every time.
    private sealed class TermPairComparer : IEqualityComparer<(TypeRef Left, bool LeftOfLabel, TypeRef Right, bool RightOfLabel)>
    {
        public static readonly TermPairComparer Instance = new();

        public bool Equals(
            (TypeRef Left, bool LeftOfLabel, TypeRef Right, bool RightOfLabel) x,
            (TypeRef Left, bool LeftOfLabel, TypeRef Right, bool RightOfLabel) y)
            => ReferenceEquals(x.Left, y.Left) && ReferenceEquals(x.Right, y.Right) && x.LeftOfLabel == y.LeftOfLabel && x.RightOfLabel == y.RightOfLabel;

        public int GetHashCode((TypeRef Left, bool LeftOfLabel, TypeRef Right, bool RightOfLabel) pair)
            => HashCode.Combine(
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(pair.Left),
                pair.LeftOfLabel,
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(pair.Right),
                pair.RightOfLabel);
    }
}
