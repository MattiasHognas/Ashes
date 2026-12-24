using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

// A call of a function that answers a resource it reached from outside itself
// (`let pick c = f in let k = pick(1) in line(k)`), or a value holding one. The result is another name
// for a resource somebody else closes; the binding owned it and closed it a second time. Such a call
// is a choice between resources that stay with their owners: the binding borrows, and closing it or
// handing it on takes the resource from the owner (Lowering.BorrowedResourceChoice.cs).
//
// A function may answer the outer resource on one branch and one it opened on another. The binding
// then closes its resource at its scope's end when the handle is none of those the function reached.
// That comparison needs a plain handle and the outer resource readable at the call; without it the
// resource stays open. A function the compiler cannot name answers its own resource, unless the
// program has a function literal that answers one it captured (GRC_NO_OUTERRESOURCERESULT).
public sealed partial class Lowering
{
    private static bool OuterResourceResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OUTERRESOURCERESULT") is null;

    // Where the resources of a value may come from: the names functions reached them by, whether
    // some have no name to compare with, and whether some were made on the way.
    private sealed record ResourceOrigin(HashSet<string> OuterNames, bool Unnamed, bool Made)
    {
        public static readonly ResourceOrigin None = new([], false, false);
        public static readonly ResourceOrigin Opened = new([], false, true);

        // A function literal bound inside the walked expression, with the names it sees.
        public (Expr.Lambda Literal, Dictionary<string, ResourceOrigin> Names)? Function { get; init; }

        public bool ReachesOuter => Unnamed || OuterNames.Count > 0;

        public ResourceOrigin With(ResourceOrigin other)
            => new([.. OuterNames, .. other.OuterNames], Unnamed || other.Unnamed, Made || other.Made);
    }

    // The names function bodies read resources from outside by. A caller that does not capture such a
    // name itself cannot look its type up.
    private readonly HashSet<string> _capturedResourceNames = new(StringComparer.Ordinal);

    // The captured names function results are read from, with the results' types.
    private readonly List<(TypeRef Captured, TypeRef Result)> _capturedResultTypes = [];

    private bool _literalAnswersCapturedResource;

    // The captured names the discovery pass read before their types were settled.
    private readonly List<(string Name, TypeRef Type)> _capturedReads = [];

    private void CopyCapturedResources(Lowering discovery)
    {
        _literalAnswersCapturedResource = discovery._capturedResultTypes.Exists(
            types => discovery.HoldsResource(types.Captured) && discovery.HoldsResource(types.Result));
        _capturedResourceNames.UnionWith(discovery._capturedResourceNames);
        _capturedResourceNames.UnionWith(discovery._capturedReads.Where(read => discovery.HoldsResource(read.Type)).Select(read => read.Name));
    }

    private TypeRef? CapturedType(string name)
        => Lookup(name) is Binding.Env or Binding.EnvScheme ? Lookup(name)!.Type : null;

    private bool HoldsResource(TypeRef type)
        => TypeHoldsResource(type, 0) || GetResourceTypeName(Prune(type)) is not null || IsResourceBearing(type);

    // Called for every read of a name.
    private void NoteCapturedResourceRead(string name)
    {
        if (CapturedType(name) is not { } type)
        {
            return;
        }

        if (HoldsResource(type))
        {
            _capturedResourceNames.Add(name);
        }
        else if (_collectInferredTraitElaboration && ValueTypeRemainsAbstract(Prune(type)))
        {
            _capturedReads.Add((name, type));
        }
    }

    // Called in front of the lowering of a function's body, with the body's scope open.
    private void NoteCapturedResults(Expr body, TypeRef resultType)
    {
        if (!_collectInferredTraitElaboration)
        {
            return;
        }

        var results = new List<Expr>();
        CollectResultReads(body, results);
        Expr spine = body;
        while (spine is Expr.Let let)
        {
            results.Add(let.Value);
            spine = let.Body;
        }

        if (spine is Expr.Match match)
        {
            results.Add(match.Value);
        }

        foreach (Expr.Var result in results.OfType<Expr.Var>())
        {
            if (CapturedType(result.Name) is { } captured)
            {
                _capturedResultTypes.Add((captured, resultType));
            }
        }
    }

    // What the calls answering the value reach from outside, or null when they reach nothing.
    private ResourceOrigin? OuterResourcesAnsweredBy(Expr value)
    {
        if (!OuterResourceResultEnabled || (_capturedResourceNames.Count == 0 && !_literalAnswersCapturedResource))
        {
            return null;
        }

        _originWalkSteps = 0;
        ResourceOrigin origin = OriginOf(value, new Dictionary<string, ResourceOrigin>(StringComparer.Ordinal), new OriginWalk(false, []), 0);
        return origin.ReachesOuter ? origin : null;
    }

    // Whether the walk is inside a function the value calls, and the bodies it is inside of.
    private readonly record struct OriginWalk(bool InFunction, ImmutableList<Expr> Bodies)
    {
        public bool IsInside(Expr body) => Bodies.Exists(outer => ReferenceEquals(outer, body));
    }

    // A walk goes through every function called on the way to the result; one that takes longer than
    // this is given up as one through a function the compiler cannot name.
    private const int OriginWalkLimit = 4096;

    private int _originWalkSteps;

    private ResourceOrigin OriginOf(Expr expression, Dictionary<string, ResourceOrigin> names, OriginWalk walk, int depth)
    {
        if (depth > 256 || ++_originWalkSteps > OriginWalkLimit)
        {
            return UnknownCalleeOrigin;
        }

        ResourceOrigin Of(Expr part) => OriginOf(part, names, walk, depth + 1);
        ResourceOrigin OfAll(IEnumerable<Expr> parts) => parts.Aggregate(ResourceOrigin.None, (origin, part) => origin.With(Of(part)));
        ResourceOrigin Under(Expr body, IEnumerable<string> binders, ResourceOrigin origin)
        {
            var inner = new Dictionary<string, ResourceOrigin>(names, StringComparer.Ordinal);
            foreach (string binder in binders)
            {
                inner[binder] = origin;
            }

            return OriginOf(body, inner, walk, depth + 1);
        }

        switch (expression)
        {
            case Expr.Var variable:
                return OriginOfName(variable.Name, names, walk);
            case Expr.QualifiedVar field when names.ContainsKey(field.Module) || Lookup(field.Module) is not null:
                ResourceOrigin record = OriginOfName(field.Module, names, walk);
                return record.OuterNames.Count > 0 ? new ResourceOrigin([], true, record.Made) : record;
            case Expr.Let let:
                return Under(let.Body, [let.Name], Of(let.Value));
            case Expr.LetRecursive let:
                return Under(let.Body, [let.Name], Of(let.Value));
            case Expr.LetResult let:
                ResourceOrigin result = Of(let.Value);
                return Under(let.Body, [let.Name], result);
            case Expr.If conditional:
                return Of(conditional.Then).With(Of(conditional.Else));
            case Expr.Match match:
                ResourceOrigin matched = Of(match.Value);
                return match.Cases.Aggregate(ResourceOrigin.None, (origin, matchCase) =>
                {
                    var binders = new HashSet<string>(StringComparer.Ordinal);
                    CollectPatternBinders(matchCase.Pattern, binders);
                    return origin.With(Under(matchCase.Body, binders, matched));
                });
            case Expr.TupleLit tuple:
                return OfAll(tuple.Elements);
            case Expr.ListLit list:
                return OfAll(list.Elements);
            case Expr.Cons cons:
                return Of(cons.Head).With(Of(cons.Tail));
            case Expr.RecordLit literal:
                return OfAll(literal.Fields.Select(part => part.Value));
            case Expr.RecordUpdate update:
                return Of(update.Target).With(OfAll(update.Updates.Select(part => part.Value)));
            case Expr.Lambda literal:
                return ResourceOrigin.None with { Function = (literal, names) };
            case Expr.Call call:
                return OriginOfCall(call, names, walk, depth);
            default:
                return ResourceOrigin.None;
        }
    }

    // A name read where the value stands is an owner's own, which the choice rules move; one a function
    // reads from outside itself is not.
    private ResourceOrigin OriginOfName(string name, Dictionary<string, ResourceOrigin> names, OriginWalk walk)
    {
        if (names.TryGetValue(name, out ResourceOrigin? bound))
        {
            return bound;
        }

        bool holdsResource = Lookup(name) is { } binding ? HoldsResource(binding.Type) : _capturedResourceNames.Contains(name);
        return !holdsResource ? ResourceOrigin.None
            : walk.InFunction ? new ResourceOrigin([name], false, false)
            : ResourceOrigin.Opened;
    }

    private ResourceOrigin OriginOfCall(Expr.Call call, Dictionary<string, ResourceOrigin> names, OriginWalk walk, int depth)
    {
        var arguments = new List<Expr>();
        Expr callee = CollectCallArgs(call, arguments);
        List<ResourceOrigin> given = arguments.ConvertAll(argument =>
            !walk.InFunction && argument is Expr.Var passed && !names.ContainsKey(passed.Name)
                && CapturedType(passed.Name) is { } captured && HoldsResource(captured)
                    ? new ResourceOrigin([passed.Name], false, false)
                    : OriginOf(argument, names, walk, depth + 1));
        ResourceOrigin parts = given.Aggregate(ResourceOrigin.None, (origin, part) => origin.With(part));
        if (callee is Expr.QualifiedVar operation)
        {
            // The operations on resources answer none they were given.
            string module = ResolveModuleAlias(operation.Module);
            return string.Equals($"{module}.{operation.Name}", "Ashes.IO.panic", StringComparison.Ordinal) ? ResourceOrigin.None
                : module is "Ashes.IO.File" or "Ashes.IO.Process" or "Ashes.Net.Tcp" or "Ashes.Net.Tcp.Server" or "Ashes.Net.Tls" or "Ashes.Net.Tls.Server" ? ResourceOrigin.Opened
                : parts.With(ResourceOrigin.Opened);
        }

        if (callee is Expr.Var { Name: { } name })
        {
            if (string.Equals(name, ResourceKeeperIntrinsic, StringComparison.Ordinal))
            {
                return ResourceOrigin.None;
            }

            if (names.TryGetValue(name, out ResourceOrigin? local))
            {
                return local.Function is { } inner
                    ? OriginOfApplied(inner.Literal, inner.Names, given, walk, depth)
                    : parts.With(UnknownCalleeOrigin);
            }

            if (Lookup(name) is null && _constructorSymbols.ContainsKey(name))
            {
                return parts;
            }

            if (Lookup(name)?.Type is { } type && Prune(type) is TypeRef.TFun function
                && FinalResultType(function) is not TypeRef.TVar and { } answered && !HoldsResource(answered))
            {
                return ResourceOrigin.None;
            }
        }

        if (callee is Expr.Lambda literal)
        {
            return OriginOfApplied(literal, names, given, walk, depth);
        }

        if (KnownCallee(callee) is not { } known)
        {
            return parts.With(UnknownCalleeOrigin);
        }

        return walk.IsInside(known.Body)
            ? parts
            : OriginOfKnown(known, given, parts, new OriginWalk(true, walk.Bodies.Add(known.Body)), depth);
    }

    // The function literals lowered so far, and those bound by a `let`, by name; null for a name bound
    // more than once.
    private readonly Dictionary<string, Expr.Lambda> _literalsByLabel = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Expr.Lambda?> _literalsByName = new(StringComparer.Ordinal);

    // The same by the place of the name in the source, which a captured binding keeps.
    private readonly Dictionary<(string Name, TextSpan Definition), Expr.Lambda> _literalsByDefinition = [];

    private void NoteBoundLiteral(Expr.Let let)
    {
        Expr.Lambda? literal = let.Value is Expr.Var alias ? BoundLiteral(alias.Name) : let.Value as Expr.Lambda;
        if (literal is null)
        {
            return;
        }

        _literalsByName[let.Name] = _literalsByName.ContainsKey(let.Name) ? null : literal;
        if (AstSpans.GetLetNameOrDefault(let) is { Length: > 0 } definition)
        {
            _literalsByDefinition[(let.Name, definition)] = literal;
        }
    }

    // The literal the name is bound to. One the caller does not see itself, being called by the
    // function it calls, is known by its name only.
    private Expr.Lambda? BoundLiteral(string name)
        => Lookup(name) is not { } binding ? _literalsByName.GetValueOrDefault(name)
            : binding.DefinitionSpan is { Length: > 0 } definition ? _literalsByDefinition.GetValueOrDefault((name, definition))
            : null;

    // The function a call runs.
    private (List<string> Params, Expr Body)? KnownCallee(Expr callee)
    {
        Expr.Lambda? literal = callee is Expr.Var { Name: { } name } ? BoundLiteral(name) : null;
        if (literal is null && TryResolveKnownFunctionLabel(callee, out string label))
        {
            _ = _literalsByLabel.TryGetValue(label, out literal);
        }

        return literal is not null ? (CollectLambdaParams(literal), GetInnermostBody(literal))
            : GetOwnershipSummaryForCallRoot(callee) is { } summary ? AnalyzedFunction(summary)
            : null;
    }

    private ResourceOrigin OriginOfKnown(
        (List<string> Params, Expr Body) function,
        List<ResourceOrigin> given,
        ResourceOrigin parts,
        OriginWalk walk,
        int depth)
    {
        var parameters = new Dictionary<string, ResourceOrigin>(StringComparer.Ordinal);
        for (int index = 0; index < function.Params.Count; index++)
        {
            parameters[function.Params[index]] = index < given.Count ? given[index] : ResourceOrigin.None;
        }

        ResourceOrigin answer = OriginOf(function.Body, parameters, walk, depth + 1);
        return given.Count > function.Params.Count ? answer.With(parts).With(UnknownCalleeOrigin) : answer;
    }

    private ResourceOrigin OriginOfApplied(
        Expr.Lambda literal,
        Dictionary<string, ResourceOrigin> outer,
        List<ResourceOrigin> given,
        OriginWalk walk,
        int depth)
    {
        var parameters = new Dictionary<string, ResourceOrigin>(outer, StringComparer.Ordinal);
        Expr body = literal;
        foreach (ResourceOrigin argument in given)
        {
            if (body is not Expr.Lambda stage)
            {
                return given.Aggregate(UnknownCalleeOrigin, (origin, part) => origin.With(part));
            }

            parameters[stage.ParamName] = argument;
            body = stage.Body;
        }

        return OriginOf(body, parameters, walk with { InFunction = true }, depth + 1);
    }

    private ResourceOrigin UnknownCalleeOrigin
        => _literalAnswersCapturedResource ? new ResourceOrigin([], true, true) : ResourceOrigin.Opened;

    // Behind the value of a binding that borrows: it owns its resource when a branch opened it and no
    // function answered one from outside.
    private void EmitOwnsWhatNoFunctionReached(BorrowedResourceChoice choice, int bindingSlot, TypeRef type)
    {
        if (choice.Reached is not { } reached)
        {
            return;
        }

        if (!reached.Made
            || reached.Unnamed
            || GetResourceTypeName(Prune(type)) is null
            || reached.OuterNames.Any(name => ComparableHandleSlot(name) is null))
        {
            EmitFlag(choice.OwnFlagSlot, 0);
            return;
        }

        foreach (string name in reached.OuterNames)
        {
            int takenTemp = NewTemp();
            Emit(new IrInst.LoadLocal(takenTemp, bindingSlot));
            int outerTemp = NewTemp();
            Emit(new IrInst.LoadLocal(outerTemp, ComparableHandleSlot(name)!.Value));
            int otherTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(otherTemp, takenTemp, outerTemp));
            int ownedTemp = NewTemp();
            Emit(new IrInst.LoadLocal(ownedTemp, choice.OwnFlagSlot));
            int stillOwnedTemp = NewTemp();
            Emit(new IrInst.AndInt(stillOwnedTemp, ownedTemp, otherTemp));
            Emit(new IrInst.StoreLocal(choice.OwnFlagSlot, stillOwnedTemp));
        }
    }

    // The slot of this function holding the handle the name stands for. A closed one may share its
    // number with a resource opened since, so an owner that let go of its resource has none.
    private int? ComparableHandleSlot(string name)
        => LookupOwnedValue(name) is { ReleaseKind: not ResourceReleaseKind.None }
            ? null
            : Lookup(name) switch
            {
                Binding.Local local when GetResourceTypeName(Prune(local.Type)) is not null => local.Slot,
                Binding.Scheme bound when GetResourceTypeName(Prune(bound.Type)) is not null => bound.Slot,
                _ => null,
            };
}
