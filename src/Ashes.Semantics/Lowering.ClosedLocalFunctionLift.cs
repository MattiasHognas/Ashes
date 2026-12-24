using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A local function that reads nothing of the functions around it
/// (<c>let entriesOf (k: Int) = [("a", fromInt(k))] in ..</c> inside another function: its free names
/// are top-level names, or local functions of the same kind) is a top-level function in all but its
/// place. Lowered where it stands, it is a closure the functions beside it capture: a call of it has
/// no known label, its caller an environment, and every ownership rule that asks for a known callee
/// takes its cautious way. Such a function is declared right in front of the item that holds it, under
/// a name the source cannot write, and the reads in its scope name that
/// (<c>GRC_NO_CLOSEDLOCALFUNCTIONLIFT</c>).
/// <para>
/// The item's own name and its group's are not in scope in front of it, so a function reading one
/// stays. So does one whose annotations name a type variable, which may be the enclosing function's,
/// and every function of an item that awaits, performs or handles, or of a program that declares
/// capabilities. A function read at one type only is still lowered at that type
/// (<c>GRC_NO_SINGLEINSTANCELOCALFUNCTION</c>).
/// </para>
/// <para>
/// The functions of the standard library stay as well. Several rules read the results of its loops by
/// the closure they are captured as: with <c>foldLeft</c>'s loop lifted, <c>Map.toList</c> kept a second
/// reference to its list at every call (<c>GRC_NO_LIBRARYFUNCTIONSUNLIFTED</c>).
/// </para>
/// <para>
/// Hovers are recorded from the tree as written, and a program that reports an error is lowered
/// again as written, so names and messages are the source's.
/// </para>
/// </summary>
public sealed partial class Lowering
{
    private const string LiftedFunctionMark = "$local";

    // Set on every lowering another one makes: the functions of its program are lifted already, or
    // stay where they are because the lifted program reported an error.
    private bool _liftsNoLocalFunctions;

    private static bool ClosedLocalFunctionLiftEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSEDLOCALFUNCTIONLIFT") is null;

    private static bool IsLiftedLocalFunction(string name)
        => name.Contains(LiftedFunctionMark, StringComparison.Ordinal);

    // The name the source gave a function, for the names a debugger shows.
    private static string SourceNameOfLiftedFunction(string name)
    {
        int mark = name.IndexOf(LiftedFunctionMark, StringComparison.Ordinal);
        return mark < 0 ? name : name[..mark];
    }

    private Program LiftClosedLocalFunctions(Program program)
    {
        if (!ClosedLocalFunctionLiftEnabled
            || _liftsNoLocalFunctions
            || _configuration.CollectHoverTypes
            || program.Items.Any(item => item is TopLevelItem.Capability or TopLevelItem.Provide))
        {
            return program;
        }

        ClosedLocalFunctionLifter lifter = new(program, value => FreeVars(value, new HashSet<string>(StringComparer.Ordinal)));
        List<TopLevelItem> items = new(program.Items.Count);
        foreach (TopLevelItem item in program.Items)
        {
            TopLevelItem rewritten = lifter.Lift(item);
            items.AddRange(lifter.TakeLifted());
            items.Add(rewritten);
        }

        if (items.Count == program.Items.Count)
        {
            return program;
        }

        if (Environment.GetEnvironmentVariable("ASHES_CLOSURE_DATA_TRACE") is not null)
        {
            Console.Error.WriteLine($"closed local functions lifted: {items.Count - program.Items.Count}");
        }

        return program with { Items = items };
    }

    private IrProgram LowerAgainWithoutLiftedFunctions(Program program, int errorsBefore)
    {
        DiagnosticEntry first = _diag.StructuredErrors[errorsBefore];
        _diag.TruncateTo(errorsBefore);
        Lowering written = CreateRelowering();
        IrProgram lowered = written.Lower(program);
        System.Diagnostics.Debug.Assert(
            written._diag.StructuredErrors.Count > 0,
            $"A local function lifted to the top level brought an error the program as written does not have: {first.Message}");
        foreach (DiagnosticEntry error in written._diag.StructuredErrors)
        {
            _diag.Error(error.Span, error.Message, error.Code);
        }

        return lowered;
    }

    private sealed class ClosedLocalFunctionLifter
    {
        // The top-level names an item in front of the present one does not bring into scope: the
        // present item's own and those of later ones.
        private readonly Dictionary<string, int> _pendingNames = new(StringComparer.Ordinal);

        // The names bound around the expression being walked, counted.
        private readonly Dictionary<string, int> _localNames = new(StringComparer.Ordinal);

        private List<TopLevelItem> _lifted = [];
        private int _lambdaDepth;
        private int _count;

        private readonly Func<Expr, HashSet<string>> _freeNamesOf;

        public ClosedLocalFunctionLifter(Program program, Func<Expr, HashSet<string>> freeNamesOf)
        {
            _freeNamesOf = freeNamesOf;
            foreach (string name in program.Items.SelectMany(NamesOf))
            {
                _pendingNames[name] = _pendingNames.GetValueOrDefault(name) + 1;
            }
        }

        public List<TopLevelItem> TakeLifted()
        {
            List<TopLevelItem> lifted = _lifted;
            _lifted = [];
            return lifted;
        }

        public TopLevelItem Lift(TopLevelItem item)
        {
            TopLevelItem rewritten = item switch
            {
                _ when IsOfStandardLibrary(item) => item,
                TopLevelItem.LetDecl declaration when Liftable(declaration.Value) => LiftIn(declaration),
                TopLevelItem.RecursiveGroup group when group.Bindings.All(member => Liftable(member.Value)) => LiftIn(group),
                _ => item,
            };
            foreach (string name in NamesOf(item))
            {
                Leave(_pendingNames, name);
            }

            return rewritten;
        }

        // A module's declarations carry its path in front of their names (`Ashes_Collection_List_map`).
        private static bool IsOfStandardLibrary(TopLevelItem item)
            => Environment.GetEnvironmentVariable("GRC_NO_LIBRARYFUNCTIONSUNLIFTED") is null
                && NamesOf(item).Any(name => name.StartsWith("Ashes_", StringComparison.Ordinal));

        private static IEnumerable<string> NamesOf(TopLevelItem item)
            => item switch
            {
                TopLevelItem.LetDecl declaration => [declaration.Name],
                TopLevelItem.RecursiveGroup group => group.Bindings.Select(member => member.Name),
                _ => [],
            };

        private TopLevelItem.LetDecl LiftIn(TopLevelItem.LetDecl declaration)
        {
            Expr value = LiftIn(declaration.Value);
            if (ReferenceEquals(value, declaration.Value))
            {
                return declaration;
            }

            TopLevelItem.LetDecl rewritten = declaration with { Value = value };
            AstSpans.Set(rewritten, AstSpans.GetOrDefault(declaration));
            AstSpans.SetLetDeclExtent(rewritten, AstSpans.GetLetDeclExtentOrDefault(declaration));
            return rewritten;
        }

        private TopLevelItem.RecursiveGroup LiftIn(TopLevelItem.RecursiveGroup group)
        {
            List<(string Name, Expr Value)> bindings = [.. group.Bindings.Select(member => (member.Name, LiftIn(member.Value)))];
            if (bindings.Zip(group.Bindings).All(pair => ReferenceEquals(pair.First.Value, pair.Second.Value)))
            {
                return group;
            }

            TopLevelItem.RecursiveGroup rewritten = group with { Bindings = bindings };
            AstSpans.Set(rewritten, AstSpans.GetOrDefault(group));
            AstSpans.SetRecursiveGroupExtent(rewritten, AstSpans.GetRecursiveGroupExtentOrDefault(group));
            AstSpans.SetRecursiveGroupBindingNames(rewritten, AstSpans.GetRecursiveGroupBindingNamesOrDefault(group));
            return rewritten;
        }

        // Control leaves such an item's functions and comes back into them: a coroutine's frame and a
        // handler's scope are laid out around the closures that stand in them.
        private static bool Liftable(Expr value)
            => !AllNodesOf(value).Exists(node => node is Expr.Await or Expr.Perform or Expr.Handle
                || (node is Expr.Var variable && string.Equals(variable.Name, AsyncBindingName, StringComparison.Ordinal)));

        private Expr LiftIn(Expr expression)
        {
            switch (expression)
            {
                case Expr.Lambda lambda:
                    _lambdaDepth++;
                    Expr body = InScopeOf([lambda.ParamName], lambda.Body);
                    _lambdaDepth--;
                    return ReferenceEquals(body, lambda.Body) ? lambda : CopyLambdaSpans(lambda, lambda with { Body = body });
                case Expr.Let let:
                    return LiftLet(let);
                case Expr.LetRecursive recursive:
                    return LiftLetRecursive(recursive);
                case Expr.LetResult let:
                    Expr resultValue = LiftIn(let.Value);
                    Expr resultBody = InScopeOf([let.Name], let.Body);
                    return ReferenceEquals(resultValue, let.Value) && ReferenceEquals(resultBody, let.Body)
                        ? let
                        : CopyLetResultSpans(let, let with { Value = resultValue, Body = resultBody });
                case Expr.Match match:
                    return LiftInMatch(match);
                default:
                    bool changed = false;
                    Expr mapped = MapChildExpressions(expression, child =>
                    {
                        Expr lifted = LiftIn(child);
                        changed |= !ReferenceEquals(lifted, child);
                        return lifted;
                    });
                    return changed ? mapped : expression;
            }
        }

        private Expr LiftInMatch(Expr.Match match)
        {
            Expr value = LiftIn(match.Value);
            bool changed = !ReferenceEquals(value, match.Value);
            List<MatchCase> cases = new(match.Cases.Count);
            foreach (MatchCase matchCase in match.Cases)
            {
                HashSet<string> binders = new(StringComparer.Ordinal);
                CollectPatternBinders(matchCase.Pattern, binders);
                Expr? guard = matchCase.Guard is null ? null : InScopeOf(binders, matchCase.Guard);
                Expr body = InScopeOf(binders, matchCase.Body);
                bool same = ReferenceEquals(guard, matchCase.Guard) && ReferenceEquals(body, matchCase.Body);
                changed |= !same;
                cases.Add(same ? matchCase : matchCase with { Body = body, Guard = guard });
            }

            if (!changed)
            {
                return match;
            }

            Expr.Match rewritten = match with { Value = value, Cases = cases };
            AstSpans.Set(rewritten, AstSpans.GetOrDefault(match));
            return rewritten;
        }

        private Expr LiftLet(Expr.Let let)
        {
            Expr value = LiftIn(let.Value);
            if (!let.IsAwaitBinding && NamesNoTypeVariable(let.TypeAnnotation, let.Requires) && ReadsNothingAround(value, null))
            {
                string name = NextName(let.Name);
                Declare(new TopLevelItem.LetDecl(name, value, IsRecursive: false) { SugarParams = let.SugarParams, TypeAnnotation = let.TypeAnnotation },
                    AstSpans.GetLetNameOrDefault(let), AstSpans.GetOrDefault(let));
                return LiftIn(RenameVariable(let.Body, let.Name, name));
            }

            Expr body = InScopeOf([let.Name], let.Body);
            return ReferenceEquals(value, let.Value) && ReferenceEquals(body, let.Body)
                ? let
                : CopyLetSpans(let, let with { Value = value, Body = body });
        }

        private Expr LiftLetRecursive(Expr.LetRecursive recursive)
        {
            Expr value = InScopeOf([recursive.Name], recursive.Value);
            if (NamesNoTypeVariable(recursive.TypeAnnotation, recursive.Requires) && ReadsNothingAround(value, recursive.Name))
            {
                string name = NextName(recursive.Name);
                Declare(new TopLevelItem.LetDecl(name, RenameVariable(value, recursive.Name, name), IsRecursive: true) { SugarParams = recursive.SugarParams, TypeAnnotation = recursive.TypeAnnotation },
                    AstSpans.GetLetRecursiveNameOrDefault(recursive), AstSpans.GetOrDefault(recursive));
                return LiftIn(RenameVariable(recursive.Body, recursive.Name, name));
            }

            Expr body = InScopeOf([recursive.Name], recursive.Body);
            return ReferenceEquals(value, recursive.Value) && ReferenceEquals(body, recursive.Body)
                ? recursive
                : CopyLetRecursiveSpans(recursive, recursive with { Value = value, Body = body });
        }

        private string NextName(string name) => $"{name}{LiftedFunctionMark}{++_count}";

        private void Declare(TopLevelItem.LetDecl declaration, TextSpan name, TextSpan extent)
        {
            AstSpans.Set(declaration, name);
            AstSpans.SetLetDeclExtent(declaration, extent);
            _lifted.Add(declaration);
        }

        // A function literal under another function, whose free names are neither bound around it nor
        // declared by its own item or a later one, and none of whose annotations names a type variable.
        private bool ReadsNothingAround(Expr value, string? self)
            => _lambdaDepth > 0
                && value is Expr.Lambda
                && _freeNamesOf(value)
                    .All(name => string.Equals(name, self, StringComparison.Ordinal) || !IsBoundAround(name))
                && !AllNodesOf(value).Exists(node => NamesTypeVariable(node) || (node is Expr.QualifiedVar field && IsBoundAround(field.Module)));

        // A field read (`r.tags`) names its record as it would a module, which is no free name.
        private bool IsBoundAround(string name)
            => _localNames.ContainsKey(name) || _pendingNames.ContainsKey(name);

        private static bool NamesNoTypeVariable(TypeExpr? annotation, IReadOnlyList<TraitConstraintSyntax> requirements)
            => requirements.Count == 0 && (annotation is null || !HoldsTypeVariable(annotation));

        private static bool NamesTypeVariable(Expr node)
            => node switch
            {
                Expr.Lambda { ParamAnnotation: { } annotation } => HoldsTypeVariable(annotation),
                Expr.Let { TypeAnnotation: { } annotation } => HoldsTypeVariable(annotation),
                Expr.LetRecursive { TypeAnnotation: { } annotation } => HoldsTypeVariable(annotation),
                _ => false,
            };

        // A type's name starts with a capital letter, except an unsigned integer's (`u8`).
        private static bool HoldsTypeVariable(TypeExpr type)
            => type switch
            {
                TypeExpr.Named named => IsTypeVariableName(named.Name),
                TypeExpr.Applied applied => IsTypeVariableName(applied.Name) || applied.Args.Any(HoldsTypeVariable),
                TypeExpr.Arrow arrow => arrow.Needs is not null || HoldsTypeVariable(arrow.From) || HoldsTypeVariable(arrow.To),
                TypeExpr.TupleType tuple => tuple.Elements.Any(HoldsTypeVariable),
                _ => false,
            };

        private static bool IsTypeVariableName(string name)
            => name.Length > 0 && char.IsLower(name[0]) && !(name[0] == 'u' && name.Length > 1 && name.Skip(1).All(char.IsAsciiDigit));

        private Expr InScopeOf(IReadOnlyCollection<string> names, Expr expression)
        {
            foreach (string name in names)
            {
                _localNames[name] = _localNames.GetValueOrDefault(name) + 1;
            }

            Expr lifted = LiftIn(expression);
            foreach (string name in names)
            {
                Leave(_localNames, name);
            }

            return lifted;
        }

        private static void Leave(Dictionary<string, int> names, string name)
        {
            if (names[name] == 1)
            {
                _ = names.Remove(name);
            }
            else
            {
                names[name]--;
            }
        }
    }
}
