using Ashes.Frontend;

namespace Ashes.Semantics;

// A resource a function literal captures is closed when the last holder of that function is gone.
// A match arm that binds a resource some function literal of the arm reads is lowered as if it were
// written with a keeper bound beside the resource, and held by each such literal:
//
//     | Ok(fh) -> let fh$keeper = <keeper of fh> in ... given (x) -> let fh$keeper$held = fh$keeper in ...
//
// The keeper is a reference-counted cell of a type no program can name: the resource and a flag
// saying whether releasing the cell closes it. Being ordinary source, the literal is placed by the
// rules that place a literal capturing any counted `let`; every closure that captures the keeper
// holds a reference of its own, a copy of such a closure takes another, and the arm keeps one to its
// end, so the resource is closed by whichever of them is released last and never before.
// An explicit close, or handing the resource on, clears the flag where it happens: the close stays
// immediate and the keeper closes nothing afterwards. A closure left in a region releases nothing,
// which keeps the resource open, as before (GRC_NO_RESOURCEKEEPER).
public sealed partial class Lowering
{
    private const string ResourceKeeperSuffix = "$keeper";
    private const string ResourceKeeperHeldSuffix = "$held";
    private const string ResourceKeeperIntrinsic = "$resourceKeeper";
    private const string ResourceKeeperTypeName = "ResourceKeeper";

    private readonly Dictionary<string, string> _resourceKeeperDropperLabels = new(StringComparer.Ordinal);

    private static bool ResourceKeeperEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RESOURCEKEEPER") is null;

    private static string ResourceKeeperName(string resource) => resource + ResourceKeeperSuffix;

    private static bool IsResourceKeeperName(string name)
        => name.EndsWith(ResourceKeeperSuffix, StringComparison.Ordinal);

    // Whether the name is a resource with a keeper in scope, which closes it.
    private bool IsKeptResource(string name)
        => Lookup(ResourceKeeperName(name)) is { } keeper && Prune(keeper.Type) is TypeRef.TResourceKeeper;

    private bool IsResourceKeeperCapture(string name)
        => IsResourceKeeperName(name) && Lookup(name) is { } keeper && Prune(keeper.Type) is TypeRef.TResourceKeeper;

    // The match with a keeper bound in each arm whose function literals read a binder of it.
    private Expr.Match BindResourceKeepers(Expr.Match match, TypeRef valueType)
    {
        // A coroutine's frame outlives the scopes of its body, so a resource bound in an `async` body
        // gets no keeper and stays open, as before.
        if (!ResourceKeeperEnabled || !GeneralRcEnabled || _inCoroutineBody || !TypeHoldsResource(valueType, 0))
        {
            return match;
        }

        List<MatchCase>? cases = null;
        for (int index = 0; index < match.Cases.Count; index++)
        {
            MatchCase matchCase = match.Cases[index];
            HashSet<string> binders = new(StringComparer.Ordinal);
            CollectPatternBinders(matchCase.Pattern, binders);
            Expr body = matchCase.Body;
            foreach (string binder in binders.Order(StringComparer.Ordinal))
            {
                if (!IsResourceKeeperName(binder) && SomeLambdaMentions(body, binder, 0))
                {
                    body = new Expr.Let(
                        ResourceKeeperName(binder),
                        new Expr.Call(new Expr.Var(ResourceKeeperIntrinsic), new Expr.Var(binder)),
                        HoldKeeperInLambdas(body, binder));
                }
            }

            if (!ReferenceEquals(body, matchCase.Body))
            {
                SettleHolderCaptureTypes(match, matchCase.Body, binders);
                (cases ??= [.. match.Cases])[index] = matchCase with { Body = DropUnreadCaptures(match, matchCase.Body, binders, body) };
            }
        }

        return cases is null ? match : match with { Cases = cases };
    }

    private bool TypeHoldsResource(TypeRef type, int depth)
    {
        TypeRef pruned = Prune(type);
        if (depth > 16)
        {
            return false;
        }

        return pruned switch
        {
            TypeRef.TNamedType named => BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                || named.TypeArgs.Any(argument => TypeHoldsResource(argument, depth + 1)),
            TypeRef.TOpaque opaque => _externalResourceTypes.ContainsKey(opaque.Name),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => TypeHoldsResource(element, depth + 1)),
            TypeRef.TList list => TypeHoldsResource(list.Element, depth + 1),
            _ => false,
        };
    }

    private static bool SomeLambdaMentions(Expr expression, string name, int depth)
    {
        if (depth > 256)
        {
            return false;
        }

        if (expression is Expr.Lambda lambda)
        {
            return ExprMentionsName(lambda.Body, name, 0);
        }

        // The mapper is the one walk that reaches every child of every expression form.
        bool mentioned = false;
        _ = MapChildExpressions(expression, child =>
        {
            mentioned = mentioned || SomeLambdaMentions(child, name, depth + 1);
            return child;
        });
        return mentioned;
    }

    // Rebuilds only the path to each function literal reading the resource; the innermost such
    // literal holds the keeper, and the ones around it capture it for that one.
    private static Expr HoldKeeperInLambdas(Expr expression, string resource)
    {
        if (expression is Expr.Lambda lambda)
        {
            if (!ExprMentionsName(lambda.Body, resource, 0))
            {
                return expression;
            }

            Expr inner = HoldKeeperInLambdas(lambda.Body, resource);
            string keeper = ResourceKeeperName(resource);
            return CopyLambdaSpans(lambda, lambda with
            {
                Body = ReferenceEquals(inner, lambda.Body)
                    ? new Expr.Let(keeper + ResourceKeeperHeldSuffix, new Expr.Var(keeper), lambda.Body)
                    : inner,
            });
        }

        return SomeLambdaMentions(expression, resource, 0)
            ? MapChildExpressions(expression, child => HoldKeeperInLambdas(child, resource))
            : expression;
    }

    // The keeper of a resource the arm owns: a counted cell holding it, armed. Of anything else, a
    // plain zero nothing releases.
    private (int Temp, TypeRef Type)? TryLowerResourceKeeper(Expr rootExpr, List<Expr> arguments)
    {
        if (rootExpr is not Expr.Var { Name: ResourceKeeperIntrinsic } || arguments is not [Expr.Var resource])
        {
            return null;
        }

        int keeperTemp = NewTemp();
        int resourceSlot = Lookup(resource.Name) switch
        {
            Binding.Local local => local.Slot,
            Binding.Scheme bound => bound.Slot,
            _ => -1,
        };
        if (resourceSlot < 0
            || !ScopeOfKeptResources().TryGetValue(resource.Name, out OwnershipInfo? info)
            || info is not { IsResource: true, IsDropped: false, KeeperName: null })
        {
            Emit(new IrInst.LoadConstInt(keeperTemp, 0));
            return (keeperTemp, new TypeRef.TInt());
        }

        int resourceTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resourceTemp, resourceSlot));
        Emit(new IrInst.Alloc(keeperTemp, 16, RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(keeperTemp, 0, resourceTemp));
        int armedTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(armedTemp, 1));
        Emit(new IrInst.StoreMemOffset(keeperTemp, 8, armedTemp));

        TypeRef keeperType = new TypeRef.TResourceKeeper(info.TypeName);
        MarkRuntimeManagedTemp(keeperTemp, type: keeperType, ownership: LoweredTempOwnershipKind.NewlyProduced);
        string keeperName = ResourceKeeperName(resource.Name);
        info.KeeperName = keeperName;
        info.HandedOn = () => EmitResourceKeeperDisarm(keeperName);
        return (keeperTemp, keeperType);
    }

    // The scope that binds the resource a keeper is made for: the innermost one behind the keepers bound
    // in front of it. An arm with two captured resources (`| (Ok(f), Ok(g)) -> given (n) -> ..`) binds
    // two, and the second was looked up in the scope of the first, so its resource stayed open
    // (GRC_NO_SECONDKEEPER).
    private Dictionary<string, OwnershipInfo> ScopeOfKeptResources()
        => Environment.GetEnvironmentVariable("GRC_NO_SECONDKEEPER") is not null
            ? _ownershipScopes.Peek()
            : _ownershipScopes.FirstOrDefault(scope => scope.Count == 0 || !scope.Keys.All(IsResourceKeeperName)) ?? _ownershipScopes.Peek();

    // An explicit close of a kept resource, under whatever name and in whichever function reads it:
    // the closure that closes the resource it captured disarms the keeper it captured beside it.
    private void DisarmResourceKeeperOf(string name)
    {
        string resource = ResolveOwnershipAlias(name);
        if (IsKeptResource(resource))
        {
            EmitResourceKeeperDisarm(ResourceKeeperName(resource));
        }
    }

    // The resource was closed or handed on here: its keeper closes nothing any more.
    private void EmitResourceKeeperDisarm(string keeperName)
    {
        int keeperTemp = NewTemp();
        switch (Lookup(keeperName))
        {
            case Binding.Local local:
                Emit(new IrInst.LoadLocal(keeperTemp, local.Slot));
                break;
            case Binding.Scheme bound:
                Emit(new IrInst.LoadLocal(keeperTemp, bound.Slot));
                break;
            case Binding.Env captured:
                Emit(new IrInst.LoadEnv(keeperTemp, captured.Index));
                break;
            case Binding.EnvScheme captured:
                Emit(new IrInst.LoadEnv(keeperTemp, captured.Index));
                break;
            default:
                return;
        }

        int disarmedTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(disarmedTemp, 0));
        Emit(new IrInst.StoreMemOffset(keeperTemp, 8, disarmedTemp));
    }

    // Releases one reference of a keeper; the last one closes the resource if the keeper is armed.
    private void EmitResourceKeeperDrop(int keeperTemp, TypeRef.TResourceKeeper keeper, int ownerSlot = -1)
        => Emit(new IrInst.RcDrop(
            keeperTemp,
            ResourceKeeperTypeName,
            ownerSlot,
            RuntimeManaged: true,
            StructuralDropperLabel: SynthesizeResourceKeeperDropper(keeper.Resource)));

    private string SynthesizeResourceKeeperDropper(string resourceTypeName)
    {
        if (_resourceKeeperDropperLabels.TryGetValue(resourceTypeName, out string? existing))
        {
            return existing;
        }

        string label = $"__rcdrop_keeper_{_nextLambdaId++}";
        _resourceKeeperDropperLabels[resourceTypeName] = label;

        SynthesizedBodyState saved = BeginSynthesizedBody();
        NewLocal(); // slot 0: env (implicit)
        int argSlot = NewLocal(); // slot 1: the keeper (implicit)
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, argSlot));
        string releaseLabel = NewLabel("keeper_release");
        int uniqueTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(uniqueTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(uniqueTemp, releaseLabel));
        int armedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(armedTemp, valueTemp, 8));
        Emit(new IrInst.JumpIfFalse(armedTemp, releaseLabel));
        int resourceTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(resourceTemp, valueTemp, 0));
        EmitResourceCleanup(resourceTemp, resourceTypeName);
        Emit(new IrInst.Label(releaseLabel));
        Emit(new IrInst.RcDrop(valueTemp, ResourceKeeperTypeName, RuntimeManaged: true));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(resultTemp, 0));
        Emit(new IrInst.Return(resultTemp));
        AddFunction(
            new IrFunction(
                Label: label,
                Instructions: new List<IrInst>(_inst),
                LocalCount: _nextLocalSlot,
                TempCount: _nextTempSlot,
                HasEnvAndArgParams: true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.StructuralOwnerDropper,
                CompilerOwner: new CompilerFunctionOwner(
                    CompilerFunctionOwnerKind.Type,
                    ResourceKeeperTypeName + ":" + resourceTypeName),
                StableDiscriminator: ResourceKeeperTypeName + ":" + resourceTypeName));
        RestoreEnclosingBodyState(saved);
        return label;
    }

    // A reference of its own for whoever stores the keeper. A keeper is never copied: whoever would
    // hold a copy holds a reference.
    private int EmitResourceKeeperRetain(int keeperTemp)
    {
        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, keeperTemp, RuntimeManaged: true));
        MarkRuntimeManagedTemp(retainedTemp);
        return retainedTemp;
    }

    // Whether the closure being filled is stack-allocated: one bound by a `let` that only calls it.
    private bool _fillsStackClosure;

    // The value an environment stores for the keeper it captures. A counted closure holds a reference
    // of its own, which its dropper releases. Any other closure borrows the keeper, as it borrows a
    // counted text: one in a region is noted as a borrower of the keeper's `let`, which then stays
    // unreleased when the value leaving the `let` may hold such a closure, so the resource stays open;
    // a stack-allocated one cannot leave the `let` that calls it; and one built by another closure's
    // body out of that closure's environment is read only while that closure is held.
    private int StoreKeeperCapture(Expr.Lambda lambda, string keeper, int keeperTemp, LoweredValueRequest request)
    {
        if (request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure))
        {
            return EmitResourceKeeperRetain(keeperTemp);
        }

        if (!_fillsStackClosure && Lookup(keeper) is not (Binding.Env or Binding.EnvScheme))
        {
            NoteArenaClosureBorrowBy(LookupOwnedValue(keeper), lambda);
        }

        return keeperTemp;
    }

    // A keeper whose region closure was written inside a constructor or a list literal of the arm
    // (`| Ok(fh) -> Some(given (n) -> ...)`) is kept like a text such a closure reads: released
    // behind the function's counted result copy, whose closures retained it when they were copied
    // A closure that is itself the scope's result has rules of its own and is not answered for here
    // (GRC_NO_KEEPERBEHINDRESULTCOPY).
    private bool IsKeeperReleasedBehindResultCopy(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_KEEPERBEHINDRESULTCOPY") is null
            && Prune(type) is TypeRef.TResourceKeeper
            && _keptOwnerScopeResultType is { } resultType
            && Prune(resultType) is not TypeRef.TFun;

    // The type of the scope result the owner being kept may be read through.
    private TypeRef? _keptOwnerScopeResultType;

    // A kept resource stays listed among the closure's resource captures, which is what a use after
    // close or after a move is reported from where the closure is applied; its keeper keeps it out
    // of the closure's own resource dropper.
    private void NoteKeptResourceCapture(string capture, int environmentOffset, OwnershipInfo? owned, List<(int EnvOffset, string Name, TypeRef Type)> resourceCaptures)
    {
        if (owned is { IsResource: true, Type: { } type } && IsKeptResource(capture))
        {
            resourceCaptures.Add((environmentOffset, ResolveOwnershipAlias(capture), type));
        }
    }

    // Whether a counted copy of a closure owns this capture through a keeper: the keeper itself, which
    // the copy retains, or the resource, a word the copy shares while it holds the keeper captured
    // beside it. A program whose closures over resources all have keepers is then no reason to refuse
    // their function types to counted data, and such a closure is released wherever one reading a text
    // is (`loop(3)(reader(path))(0)`). One that captures evidence has no copier
    // (ClassifyClosureNormalizerCapture) and stays refused (GRC_NO_KEEPERCOVEREDCLOSURE).
    private bool IsCaptureCoveredByKeeper(string name, IReadOnlyList<string> captures)
        => (IsResourceKeeperCapture(name)
                || (IsKeptResource(name) && captures.Contains(ResourceKeeperName(name), StringComparer.Ordinal)))
            && Environment.GetEnvironmentVariable("GRC_NO_KEEPERCOVEREDCLOSURE") is null
            && !captures.Any(capture => _borrowedTraitDictionaryBindings.Contains(capture)
                || _traitDictionaryParameterMetadata.ContainsKey(capture)
                || _selectedTraitMethodBindings.Contains(capture));

    // A counted closure over a kept resource owns all it captures: a reference to the keeper, and the
    // resource through it. A function answering such a closure from one branch
    // (`if n < 5 then given (u) -> read(file) else given (u) -> ""`) beside an arena closure from
    // another was not seen to have made it, so the caller copied the closure and the made one, with
    // the file, was released by nobody. A top-level function read beside them lives as long as the
    // program, also where its arena closure has an owner in the entry function
    // (GRC_NO_KEPTCAPTUREOWNED).
    private bool IsKeptCaptureOwned(string name, IReadOnlyList<string> captures)
        => Environment.GetEnvironmentVariable("GRC_NO_KEPTCAPTUREOWNED") is null
            && (IsCaptureCoveredByKeeper(name, captures)
                || (captures.Any(IsResourceKeeperCapture)
                    && LookupOwnedValue(name) is { RuntimeManaged: false } owner
                    && IsFunctionOwnership(owner)
                    && Lookup(name)?.DefinitionSpan is { } definition
                    && definition != default
                    && _topLevelFunctionDefinitionSpans.Contains(definition)));

    // A kept resource in an environment is a word that is only read: the keeper captured beside it
    // owns the resource. The keeper's reference is the environment's own, which only a counted
    // closure releases.
    private bool IsKeptCapture(string capture, int environmentOffset, bool countedClosure, List<(int EnvOffset, TypeRef Type)> countedCaptures)
    {
        if (IsKeptResource(capture))
        {
            return true;
        }

        if (!IsResourceKeeperCapture(capture))
        {
            return false;
        }

        if (countedClosure)
        {
            countedCaptures.Add((environmentOffset, Prune(Lookup(capture)!.Type)));
        }

        return true;
    }
}
