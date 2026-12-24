using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A list literal is lowered from its last cell to its first, a record literal in the order its
/// type declares the fields, and so is a record update. Where only one of the values written in
/// it can be observed (it performs a capability, or may stop the program) no other order can be
/// told apart, and the literal stays as it is. Where two or more can, each of them is bound by an
/// anonymous `let` around the literal, in the order they are written:
///
/// <c>[say(1), x, say(2)]</c> is <c>let $e0 = say(1) in let $e1 = say(2) in [$e0, x, $e1]</c>
///
/// The rewrite runs over the source before any analysis, so ownership sees the let form a program
/// could have written itself. GRC_NO_LITERALELEMENTORDER turns it off.
/// </summary>
public sealed partial class Lowering
{
    private static bool LiteralElementOrderEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LITERALELEMENTORDER") is null;

    // Set once the program's literals have been looked at, so the single expression it becomes is
    // not looked at again.
    private bool _literalElementsOrdered;
    private int _orderedLiteralElementCount;

    private Program OrderLiteralElements(Program program)
    {
        _literalElementsOrdered = true;
        if (!LiteralElementOrderEnabled)
        {
            return program;
        }

        var order = new LiteralElementOrder(this);
        IReadOnlyDictionary<Expr, bool[]> literals = order.LiteralsToOrder(program);
        if (literals.Count == 0)
        {
            return program;
        }

        List<TopLevelItem> items = [.. program.Items.Select(item => RewriteInferredTraitBindingItem(item, Order))];
        Expr? body = program.Body;
        return program with { Items = items, Body = body is null ? null! : Order(body) };

        Expr Order(Expr expression) => BindOrderedLiteralElements(expression, literals);
    }

    private Expr OrderLiteralElements(Expr expression)
    {
        if (_literalElementsOrdered || !LiteralElementOrderEnabled)
        {
            return expression;
        }

        IReadOnlyDictionary<Expr, bool[]> literals = new LiteralElementOrder(this).LiteralsToOrder(new Program(Array.Empty<TopLevelItem>(), expression));
        return literals.Count == 0 ? expression : BindOrderedLiteralElements(expression, literals);
    }

    private Expr BindOrderedLiteralElements(Expr expression, IReadOnlyDictionary<Expr, bool[]> literals)
    {
        if (expression is RecursiveGroupExpr group)
        {
            return group with
            {
                Bindings = [.. group.Bindings.Select(binding => (binding.Name, BindOrderedLiteralElements(binding.Value, literals)))],
                Body = BindOrderedLiteralElements(group.Body, literals),
            };
        }

        bool changed = false;
        Expr mapped = MapChildExpressions(expression, child =>
        {
            Expr ordered = BindOrderedLiteralElements(child, literals);
            changed |= !ReferenceEquals(ordered, child);
            return ordered;
        });
        Expr result = changed ? mapped : expression;
        return literals.TryGetValue(expression, out bool[]? observable)
            ? BindLiteralElements(expression, result, observable)
            : result;
    }

    private Expr BindLiteralElements(Expr source, Expr literal, bool[] observable)
    {
        TextSpan span = AstSpans.GetOrDefault(source);
        var bindings = new List<(string Name, Expr Value)>();
        int position = 0;
        Expr named = MapChildExpressions(literal, element =>
        {
            if (!observable[position++])
            {
                return element;
            }

            string name = $"$element{_orderedLiteralElementCount++}";
            bindings.Add((name, element));
            return CopySpan(element, new Expr.Var(name));
        });
        AstSpans.Set(named, span);
        for (int index = bindings.Count - 1; index >= 0; index--)
        {
            named = new Expr.Let(bindings[index].Name, bindings[index].Value, named);
            AstSpans.Set(named, span);
        }

        return named;
    }

    /// <summary>
    /// Decides which elements of the program's literals can be observed. The source is walked once
    /// with the names in scope; every function and every looked-at element gets a scope listing
    /// the calls in it, and the scopes are then settled together, so a function is unobservable
    /// only when all it calls is. Whatever the walk cannot name (a call through a pattern binding, a
    /// record field, a parameter of the function the literal stands in) counts as observable.
    /// </summary>
    private sealed class LiteralElementOrder(Lowering lowering)
    {
        // What is known of a value that may be called.
        private abstract class Callee
        {
            // Nothing: calling it may do anything.
            internal static readonly Callee Unknown = new Constant();

            // A constructor or a builtin that performs nothing and never fails.
            internal static readonly Callee Harmless = new Constant();

            private sealed class Constant : Callee;
        }

        private sealed class Parameter(EffectScope owner, int index) : Callee
        {
            internal EffectScope Owner { get; } = owner;

            internal int Index { get; } = index;
        }

        private sealed class Function(EffectScope scope, IReadOnlyList<Callee> applied) : Callee
        {
            internal EffectScope Scope { get; } = scope;

            internal IReadOnlyList<Callee> Applied { get; } = applied;
        }

        // The calls of a function body or of a literal's element. CalledParameters holds the
        // function parameters it calls: its own, and those of the functions around it.
        private sealed class EffectScope(int parameterCount)
        {
            internal int ParameterCount { get; } = parameterCount;

            internal bool Observable { get; set; }

            internal HashSet<(EffectScope Owner, int Index)> CalledParameters { get; } = [];

            // Arguments is null for a callee that is handed on and called with unknown ones.
            internal List<(Callee Callee, IReadOnlyList<Callee>? Arguments)> Calls { get; } = [];
        }

        private readonly List<EffectScope> _scopes = [];
        private readonly List<(Expr Literal, EffectScope[] Elements)> _literals = [];
        private readonly Dictionary<string, EffectScope> _implementationsByMethod = new(StringComparer.Ordinal);
        private readonly Dictionary<string, EffectScope> _implementationsByTrait = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _traitByMethod = new(StringComparer.Ordinal);
        private readonly HashSet<string> _operations = new(StringComparer.Ordinal);
        private readonly List<(string Name, IReadOnlyList<string> Fields)> _records = [];

        /// <summary>The literals to rewrite, with the observable ones among their written values.</summary>
        internal IReadOnlyDictionary<Expr, bool[]> LiteralsToOrder(Program program)
        {
            WalkProgram(program);
            if (_literals.Count > 0)
            {
                Settle();
            }

            var result = new Dictionary<Expr, bool[]>(ReferenceEqualityComparer.Instance);
            foreach ((Expr literal, EffectScope[] elements) in _literals)
            {
                bool[] observable = [.. elements.Select(element => element.Observable || element.CalledParameters.Count > 0)];
                if (observable.Count(element => element) >= 2)
                {
                    result[literal] = observable;
                }
            }

            return result;
        }

        private void WalkProgram(Program program)
        {
            foreach (TypeDecl type in program.TypeDecls)
            {
                _records.AddRange(type.Constructors.Where(constructor => constructor.FieldNames.Count > 1)
                    .Select(constructor => (constructor.Name, constructor.FieldNames)));
            }

            foreach (TopLevelItem item in program.Items)
            {
                if (item is TopLevelItem.Capability capability)
                {
                    _operations.UnionWith(capability.Decl.Operations.Select(operation => operation.Name));
                }
                else if (item is TopLevelItem.Trait trait)
                {
                    foreach (TraitMethodDecl method in trait.Decl.Methods)
                    {
                        _traitByMethod[method.Name] = trait.Decl.Name;
                    }
                }
            }

            EffectScope entry = NewScope(0);
            var names = ImmutableDictionary.Create<string, Callee>(StringComparer.Ordinal);
            foreach (TopLevelItem item in program.Items)
            {
                names = WalkItem(item, names, entry);
            }

            if (program.Body is { } body)
            {
                Walk(body, names, entry);
            }
        }

        private ImmutableDictionary<string, Callee> WalkItem(TopLevelItem item, ImmutableDictionary<string, Callee> names, EffectScope entry)
        {
            switch (item)
            {
                case TopLevelItem.LetDecl { IsRecursive: false } binding:
                    return names.SetItem(binding.Name, Walk(binding.Value, names, entry));
                case TopLevelItem.LetDecl binding:
                    return WalkRecursive([(binding.Name, binding.Value)], names, entry);
                case TopLevelItem.RecursiveGroup group:
                    return WalkRecursive(group.Bindings, names, entry);
                case TopLevelItem.Provide provider:
                    foreach (ProvideBinding operation in provider.Decl.Bindings)
                    {
                        Walk(operation.Implementation, names, NewScope(0));
                    }

                    return names;
                case TopLevelItem.Trait trait:
                    foreach (TraitMethodDecl method in trait.Decl.Methods.Where(method => method.DefaultImplementation is not null))
                    {
                        WalkImplementation(trait.Decl.Name, method.Name, method.DefaultImplementation!, names);
                    }

                    return names;
                case TopLevelItem.Implementation implementation:
                    foreach (TraitImplementationMethodBinding method in implementation.Decl.Bindings)
                    {
                        WalkImplementation(implementation.Decl.TraitName, method.MethodName, method.Implementation, names);
                    }

                    return names;
                default:
                    return names;
            }
        }

        private void WalkImplementation(string trait, string method, Expr implementation, ImmutableDictionary<string, Callee> names)
        {
            EffectScope scope = NewScope(0);
            Callee value = Walk(implementation, names, scope);
            scope.Calls.Add((value, null));
            var call = (Callee: (Callee)new Function(scope, []), Arguments: (IReadOnlyList<Callee>?)null);
            ImplementationsOf(_implementationsByMethod, method).Calls.Add(call);
            ImplementationsOf(_implementationsByTrait, LastPart(trait)).Calls.Add(call);
        }

        private EffectScope ImplementationsOf(Dictionary<string, EffectScope> table, string name)
        {
            if (!table.TryGetValue(name, out EffectScope? scope))
            {
                scope = NewScope(0);
                table[name] = scope;
            }

            return scope;
        }

        private static string LastPart(string name) => name[(name.LastIndexOf('.') + 1)..];

        private EffectScope NewScope(int parameterCount)
        {
            var scope = new EffectScope(parameterCount);
            _scopes.Add(scope);
            return scope;
        }

        private static ImmutableDictionary<string, Callee> Hide(ImmutableDictionary<string, Callee> names, IEnumerable<string> bound)
            => names.SetItems(bound.Select(name => KeyValuePair.Create(name, Callee.Unknown)));

        private ImmutableDictionary<string, Callee> WalkRecursive(IReadOnlyList<(string Name, Expr Value)> bindings, ImmutableDictionary<string, Callee> names, EffectScope scope)
        {
            EffectScope?[] functions = [.. bindings.Select(binding => ParametersOf(binding.Value, out _) is { Count: > 0 } parameters ? NewScope(parameters.Count) : null)];
            names = names.SetItems(bindings.Select((binding, index) => KeyValuePair.Create(
                binding.Name,
                functions[index] is { } function ? new Function(function, []) : Callee.Unknown)));
            for (int index = 0; index < bindings.Count; index++)
            {
                if (functions[index] is { } function)
                {
                    WalkFunction(bindings[index].Value, names, function);
                }
                else
                {
                    Walk(bindings[index].Value, names, scope);
                }
            }

            return names;
        }

        private static List<string> ParametersOf(Expr value, out Expr body)
        {
            var parameters = new List<string>();
            while (value is Expr.Lambda lambda)
            {
                parameters.Add(lambda.ParamName);
                value = lambda.Body;
            }

            body = value;
            return parameters;
        }

        private Function WalkFunction(Expr lambda, ImmutableDictionary<string, Callee> names, EffectScope function)
        {
            List<string> parameters = ParametersOf(lambda, out Expr body);
            for (int index = 0; index < parameters.Count; index++)
            {
                names = names.SetItem(parameters[index], new Parameter(function, index));
            }

            Walk(body, names, function);
            return new Function(function, []);
        }

        // Notes the calls evaluating the expression makes, and answers what is known of its value.
        private Callee Walk(Expr expression, ImmutableDictionary<string, Callee> names, EffectScope scope)
        {
            switch (expression)
            {
                case Expr.Var variable:
                    return NamedCallee(variable, names);
                case Expr.QualifiedVar qualified:
                    return QualifiedCallee(qualified, names);
                case Expr.Lambda:
                    return WalkFunction(expression, names, NewScope(ParametersOf(expression, out _).Count));
                case RecursiveGroupExpr group:
                    return Walk(group.Body, WalkRecursive(group.Bindings, names, scope), scope);
                case Expr.Let or Expr.LetRecursive or Expr.LetResult or Expr.Match or Expr.Handle:
                    return WalkBinding(expression, names, scope);
                case Expr.Call:
                    return WalkCall(expression, names, scope);
                case Expr.ResultPipe or Expr.ResultMapErrorPipe:
                    Callee[] operands = [.. ChildrenOf(expression).Select(operand => Walk(operand, names, scope))];
                    scope.Calls.Add((operands[1], null));
                    return Callee.Unknown;
                case Expr.ListLit list:
                    WalkElements(list, list.Elements, names, scope, ordered: list.Elements.Count > 1);
                    return Callee.Unknown;
                case Expr.RecordLit record:
                    WalkElements(record, record.Fields.Select(field => field.Value), names, scope, WrittenOutOfOrder(record));
                    return Callee.Unknown;
                case Expr.RecordUpdate update:
                    WalkElements(update, [update.Target, .. update.Updates.Select(field => field.Value)], names, scope, WrittenOutOfOrder(update));
                    return Callee.Unknown;
                default:
                    NoteOperator(expression, scope);
                    foreach (Expr child in ChildrenOf(expression))
                    {
                        Walk(child, names, scope);
                    }

                    return Callee.Unknown;
            }
        }

        // Every direct part of an expression, in the order it is written: the rewrite visits the same
        // ones, and an expression form neither knows is refused by the mapping.
        private static List<Expr> ChildrenOf(Expr expression)
        {
            var children = new List<Expr>();
            MapChildExpressions(expression, child =>
            {
                children.Add(child);
                return child;
            });
            return children;
        }

        private Callee WalkBinding(Expr expression, ImmutableDictionary<string, Callee> names, EffectScope scope)
        {
            switch (expression)
            {
                case Expr.Let let:
                    Callee bound = Walk(let.Value, names, scope);
                    return Walk(let.Body, names.SetItem(let.Name, bound), scope);
                case Expr.LetRecursive recursive:
                    return Walk(recursive.Body, WalkRecursive([(recursive.Name, recursive.Value)], names, scope), scope);
                case Expr.LetResult result:
                    Walk(result.Value, names, scope);
                    Walk(result.Body, Hide(names, [result.Name]), scope);
                    return Callee.Unknown;
                case Expr.Match match:
                    Walk(match.Value, names, scope);
                    foreach (MatchCase matchCase in match.Cases)
                    {
                        ImmutableDictionary<string, Callee> inCase = Hide(names, PatternBinderNames(matchCase.Pattern));
                        if (matchCase.Guard is { } guard)
                        {
                            Walk(guard, inCase, scope);
                        }

                        Walk(matchCase.Body, inCase, scope);
                    }

                    return Callee.Unknown;
                case Expr.Handle handle:
                    scope.Observable = true;
                    Walk(handle.Body, names, scope);
                    foreach (HandlerArm arm in handle.Arms)
                    {
                        Walk(arm.Body, Hide(names, arm.Parameters.SelectMany(PatternBinderNames)), scope);
                    }

                    return Callee.Unknown;
                default:
                    throw new InvalidOperationException("Expected a binding expression.");
            }
        }

        // The elements of a literal whose lowering order may differ from the written one get a scope
        // each, which the scope around them calls.
        private void WalkElements(Expr literal, IEnumerable<Expr> elements, ImmutableDictionary<string, Callee> names, EffectScope scope, bool ordered)
        {
            if (!ordered)
            {
                foreach (Expr element in elements)
                {
                    Walk(element, names, scope);
                }

                return;
            }

            var scopes = new List<EffectScope>();
            foreach (Expr element in elements)
            {
                EffectScope inElement = NewScope(0);
                Walk(element, names, inElement);
                scope.Calls.Add((new Function(inElement, []), []));
                scopes.Add(inElement);
            }

            _literals.Add((literal, [.. scopes]));
        }

        private bool WrittenOutOfOrder(Expr.RecordLit record)
            => _records.Any(declared => string.Equals(declared.Name, record.TypeName, StringComparison.Ordinal)
                && !InDeclaredOrder(declared.Fields, record.Fields));

        // The type of the updated value is not known here: any record with these fields may be it.
        private bool WrittenOutOfOrder(Expr.RecordUpdate update)
            => update.Updates.Count > 1
                && _records.Any(declared => update.Updates.All(field => declared.Fields.Contains(field.Name, StringComparer.Ordinal))
                    && !InDeclaredOrder(declared.Fields, update.Updates));

        private static bool InDeclaredOrder(IReadOnlyList<string> declared, IReadOnlyList<(string Name, Expr Value)> written)
        {
            int previous = -1;
            foreach ((string name, _) in written)
            {
                int index = declared.ToList().IndexOf(name);
                if (index < previous)
                {
                    return false;
                }

                previous = index;
            }

            return true;
        }

        private Callee WalkCall(Expr call, ImmutableDictionary<string, Callee> names, EffectScope scope)
        {
            List<Expr> arguments = [];
            Expr root = CollectCallArgs(call, arguments);
            if (root is Expr.Var { Name: AsyncBindingName } && !names.ContainsKey(AsyncBindingName))
            {
                // A body that awaits is a task started later; one that does not is evaluated here.
                EffectScope body = arguments.Any(ContainsAwaitOutsideNestedLambda) ? NewScope(0) : scope;
                foreach (Expr argument in arguments)
                {
                    Walk(argument, names, body);
                }

                return Callee.Unknown;
            }

            Callee callee = Walk(root, names, scope);
            Callee[] values = [.. arguments.Select(argument => Walk(argument, names, scope))];
            scope.Calls.Add((callee, values));
            return callee is Function function && function.Applied.Count + values.Length < function.Scope.ParameterCount
                ? new Function(function.Scope, [.. function.Applied, .. values])
                : Callee.Unknown;
        }

        private Callee NamedCallee(Expr.Var variable, ImmutableDictionary<string, Callee> names)
        {
            if (names.TryGetValue(variable.Name, out Callee? named))
            {
                return named;
            }

            if (_traitByMethod.ContainsKey(variable.Name) && !_operations.Contains(variable.Name))
            {
                return new Function(ImplementationsOf(_implementationsByMethod, variable.Name), []);
            }

            return IsConstructorName(variable.Name) ? Callee.Harmless : Callee.Unknown;
        }

        private Callee QualifiedCallee(Expr.QualifiedVar qualified, ImmutableDictionary<string, Callee> names)
        {
            if (names.ContainsKey(qualified.Module))
            {
                return Callee.Unknown;
            }

            string module = lowering.ResolveModuleAlias(qualified.Module);
            if (BuiltinRegistry.TryGetModule(module, out BuiltinRegistry.BuiltinModule? builtin)
                && builtin.Members.TryGetValue(qualified.Name, out BuiltinRegistry.BuiltinModuleMember? member))
            {
                return IsUnobservableBuiltin(member.Kind) ? Callee.Harmless : Callee.Unknown;
            }

            if (names.TryGetValue($"{ProjectSupport.SanitizeModuleBindingName(module)}_{qualified.Name}", out Callee? exported))
            {
                return exported;
            }

            if (_traitByMethod.TryGetValue(qualified.Name, out string? trait)
                && string.Equals(LastPart(module), LastPart(trait), StringComparison.Ordinal))
            {
                return new Function(ImplementationsOf(_implementationsByMethod, qualified.Name), []);
            }

            return IsConstructorName(qualified.Name) ? Callee.Harmless : Callee.Unknown;
        }

        private static bool IsConstructorName(string name) => name.Length > 0 && char.IsAsciiLetterUpper(name[0]);

        // An operator calls the implementation of its trait where its operands are of a program's
        // own type. Integer division and remainder stop the program on a zero divisor.
        private void NoteOperator(Expr expression, EffectScope scope)
        {
            switch (expression)
            {
                case Expr.Await or Expr.Perform or CapabilityPostExpr:
                    scope.Observable = true;
                    break;
                case Expr.Divide { Right: not (Expr.IntLit { Value: not 0 } or Expr.UIntLit { Value: not 0 } or Expr.FloatLit) }
                    or Expr.Modulo { Right: not (Expr.IntLit { Value: not 0 } or Expr.UIntLit { Value: not 0 } or Expr.FloatLit) }:
                    scope.Observable = true;
                    break;
                default:
                    if (OperatorTrait(expression) is { } trait)
                    {
                        scope.Calls.Add((new Function(ImplementationsOf(_implementationsByTrait, trait), []), null));
                    }

                    break;
            }
        }

        private static string? OperatorTrait(Expr expression) => expression switch
        {
            Expr.Add => "Add",
            Expr.Subtract => "Subtract",
            Expr.Multiply => "Multiply",
            Expr.BitwiseAnd => "BitAnd",
            Expr.BitwiseOr => "BitOr",
            Expr.BitwiseXor => "BitXor",
            Expr.BitwiseNot => "BitwiseNot",
            Expr.ShiftLeft => "ShiftLeft",
            Expr.ShiftRight => "ShiftRight",
            Expr.LogicalNot => "Not",
            Expr.Equal or Expr.NotEqual => "Eq",
            Expr.LessThan or Expr.LessOrEqual or Expr.GreaterThan or Expr.GreaterOrEqual => "Ord",
            _ => null,
        };

        private void Settle()
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (EffectScope scope in _scopes)
                {
                    int calledBefore = scope.CalledParameters.Count;
                    bool observableBefore = scope.Observable;
                    foreach ((Callee callee, IReadOnlyList<Callee>? arguments) in scope.Calls)
                    {
                        if (scope.Observable)
                        {
                            break;
                        }

                        NoteCall(scope, callee, arguments);
                    }

                    changed |= scope.Observable != observableBefore || scope.CalledParameters.Count != calledBefore;
                }
            }
        }

        private static void NoteCall(EffectScope scope, Callee callee, IReadOnlyList<Callee>? arguments)
        {
            if (ReferenceEquals(callee, Callee.Harmless))
            {
                return;
            }

            if (callee is Parameter parameter)
            {
                scope.CalledParameters.Add((parameter.Owner, parameter.Index));
                return;
            }

            if (callee is not Function function)
            {
                scope.Observable = true;
                return;
            }

            IReadOnlyList<Callee> given = arguments is null ? function.Applied : [.. function.Applied, .. arguments];
            if (arguments is not null && given.Count < function.Scope.ParameterCount)
            {
                return;
            }

            // Arguments beyond the parameters call what the function returned.
            if (function.Scope.Observable || (arguments is { Count: > 0 } && given.Count > function.Scope.ParameterCount && function.Scope.ParameterCount > 0))
            {
                scope.Observable = true;
                return;
            }

            foreach ((EffectScope owner, int index) in function.Scope.CalledParameters.ToArray())
            {
                if (!ReferenceEquals(owner, function.Scope))
                {
                    scope.CalledParameters.Add((owner, index));
                }
                else
                {
                    NoteCall(scope, index < given.Count ? given[index] : Callee.Unknown, null);
                }
            }
        }

        // Builtins that perform no capability and never stop the program. Creating a network task
        // is one of them: the operation starts where the task is awaited.
        private static bool IsUnobservableBuiltin(BuiltinRegistry.BuiltinValueKind kind) => kind switch
        {
            >= BuiltinRegistry.BuiltinValueKind.TextUncons and <= BuiltinRegistry.BuiltinValueKind.BigIntCompare => true,
            >= BuiltinRegistry.BuiltinValueKind.HttpGet and <= BuiltinRegistry.BuiltinValueKind.NetTcpAccept => true,
            >= BuiltinRegistry.BuiltinValueKind.NetTlsConnect and <= BuiltinRegistry.BuiltinValueKind.NetTlsServerHandshake => true,
            >= BuiltinRegistry.BuiltinValueKind.UIntToInt and <= BuiltinRegistry.BuiltinValueKind.RegexSubstitute => true,
            BuiltinRegistry.BuiltinValueKind.InternalDeepCopy
                or BuiltinRegistry.BuiltinValueKind.AsyncTask
                or BuiltinRegistry.BuiltinValueKind.AsyncFromResult
                or BuiltinRegistry.BuiltinValueKind.AsyncSleep
                or BuiltinRegistry.BuiltinValueKind.AsyncAll
                or BuiltinRegistry.BuiltinValueKind.AsyncRace
                or BuiltinRegistry.BuiltinValueKind.BytesEmpty
                or BuiltinRegistry.BuiltinValueKind.BytesSingleton
                or BuiltinRegistry.BuiltinValueKind.BytesLength
                or BuiltinRegistry.BuiltinValueKind.BytesIndexOf
                or BuiltinRegistry.BuiltinValueKind.BytesCompare
                or BuiltinRegistry.BuiltinValueKind.BytesSubText
                or BuiltinRegistry.BuiltinValueKind.BytesSubView
                or BuiltinRegistry.BuiltinValueKind.BytesAppend
                or BuiltinRegistry.BuiltinValueKind.BytesAppendByte
                or BuiltinRegistry.BuiltinValueKind.BytesFromList
                or BuiltinRegistry.BuiltinValueKind.BytesFromText
                or BuiltinRegistry.BuiltinValueKind.BytesHash
                or BuiltinRegistry.BuiltinValueKind.BytesU16Le
                or BuiltinRegistry.BuiltinValueKind.BytesU32Le
                or BuiltinRegistry.BuiltinValueKind.BytesU64Le
                or BuiltinRegistry.BuiltinValueKind.TextByteLength => true,
            _ => false,
        };
    }
}
