using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A back edge that hands an arena closure built over an owner of the iteration to the next
    // iteration keeps that owner (Lowering.LoopHandedStageClosureOwner.cs): one owner per iteration
    // when every iteration builds a new closure. The owner kept for a parameter's closure is stored
    // in a slot of that parameter instead. A later back edge whose successors name nothing derived
    // from the parameter replaces the closure, leaving the owner no reader, and releases it; one
    // handing the parameter's value on in its own position keeps the slot as it is; one handing it to
    // another position forgets the slot, leaving that owner unreleased as before. An exit releases
    // the slot unless it may return a value derived from the parameter
    // (GRC_NO_LOOPKEPTSTAGECLOSUREOWNERSLOT).
    private static bool LoopKeptStageClosureOwnerSlotEnabled
        => LoopHandedStageClosureOwnerEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_LOOPKEPTSTAGECLOSUREOWNERSLOT") is null;

    // At loop entry: a slot, zeroed, for each parameter that can hold an arena closure, in a loop
    // whose self calls name a `let` of the iteration.
    private void PrepareKeptOwnerSlots(Expr.Lambda lambda, TcoContext tco, IReadOnlyDictionary<string, Binding> scope)
    {
        int count = tco.ParamSlots.Count;
        if (!LoopKeptStageClosureOwnerSlotEnabled
            || _inCoroutineBody
            || tco.ParamNames.Count != count
            || !KeptOwnerSlotBody(tco.SelfName, count, lambda.Body, [], out bool namesTailLet)
            || !namesTailLet)
        {
            return;
        }

        TypeRef?[] types = ResolveTcoParamTypes(scope, tco);
        int[] slots = new int[count];
        bool any = false;
        for (int i = 0; i < count; i++)
        {
            slots[i] = types[i] is { } type && !HoldsNoArenaClosure(type, new HashSet<string>(StringComparer.Ordinal)) ? NewLocal() : -1;
            any |= slots[i] >= 0;
        }

        if (!any)
        {
            return;
        }

        List<(IReadOnlyList<string> Names, HashSet<string> Uses)> binders = [];
        CollectKeptOwnerBinders(lambda.Body, binders);
        tco.KeptOwnerBinders = binders;
        tco.KeptOwnerSlots = slots;
        tco.KeptOwnerDerivedNames = new HashSet<string>[count];
        tco.KeptOwnerExitMayReturn = new bool[count];
        tco.KeptOwnerExitReturnsParameter = new bool[count];
        tco.KeptOwnerPlans = new OwnershipInfo?[count];
        int zero = NewTemp();
        Emit(new IrInst.LoadConstInt(zero, 0));
        for (int i = 0; i < count; i++)
        {
            tco.KeptOwnerDerivedNames[i] = DerivedNames(tco.ParamNames[i], binders);
            bool bare = false;
            tco.KeptOwnerExitMayReturn[i] = ExitMayReturn(tco.SelfName, count, lambda.Body, tco.KeptOwnerDerivedNames[i], tco.ParamNames[i], ref bare);
            bool rebound = binders.Any(binder => binder.Names.Contains(tco.ParamNames[i], StringComparer.Ordinal));
            tco.KeptOwnerExitMayReturn[i] |= bare && rebound;
            tco.KeptOwnerExitReturnsParameter[i] = bare;
            if (slots[i] >= 0)
            {
                Emit(new IrInst.StoreLocal(slots[i], zero));
            }
        }
    }

    // The tail positions of the body, true when every node is one the walk follows; namesTailLet
    // when a self call names a `let` bound on its tail path.
    private bool KeptOwnerSlotBody(string self, int arity, Expr expression, HashSet<string> lets, out bool namesTailLet)
    {
        namesTailLet = false;
        if (!KeptOwnerSlotSupported(expression))
        {
            return false;
        }

        switch (expression)
        {
            case Expr.If conditional:
                {
                    bool then = KeptOwnerSlotBody(self, arity, conditional.Then, lets, out bool thenNames);
                    bool otherwise = KeptOwnerSlotBody(self, arity, conditional.Else, lets, out bool elseNames);
                    namesTailLet = thenNames || elseNames;
                    return then && otherwise;
                }
            case Expr.Match match:
                {
                    foreach (MatchCase arm in match.Cases)
                    {
                        if (!KeptOwnerSlotBody(self, arity, arm.Body, lets, out bool armNames))
                        {
                            return false;
                        }

                        namesTailLet |= armNames;
                    }

                    return true;
                }
            case Expr.Let binding:
                return KeptOwnerSlotBody(self, arity, binding.Body, [.. lets, binding.Name], out namesTailLet);
            case Expr.LetRecursive recursive:
                return KeptOwnerSlotBody(self, arity, recursive.Body, lets, out namesTailLet);
            default:
                namesTailLet = SelfCallArguments(self, arity, expression) is { } arguments
                    && arguments.Any(argument => FreeVars(argument, []).Overlaps(lets));
                return true;
        }
    }

    // No handler, effect or suspension anywhere in the body: their bindings are not followed.
    private static bool KeptOwnerSlotSupported(Expr expression)
        => expression is not (Expr.Handle or Expr.Perform or Expr.Await or CapabilityPostExpr)
            && KeptOwnerChildren(expression).All(KeptOwnerSlotSupported);

    private static IEnumerable<Expr> KeptOwnerChildren(Expr expression)
        => expression switch
        {
            Expr.If conditional => [conditional.Cond, conditional.Then, conditional.Else],
            Expr.Call call => [call.Func, call.Arg],
            Expr.Lambda lambda => [lambda.Body],
            Expr.Let binding => [binding.Value, binding.Body],
            Expr.LetResult binding => [binding.Value, binding.Body],
            Expr.LetRecursive binding => [binding.Value, binding.Body],
            Expr.Match match => [match.Value, .. match.Cases.SelectMany(arm => arm.Guard is null ? [arm.Body] : new[] { arm.Guard, arm.Body })],
            Expr.Handle or Expr.Perform or CapabilityPostExpr => [],
            _ => EnumerateChildren(expression),
        };

    // The arguments of a saturated self call, or null.
    private static List<Expr>? SelfCallArguments(string self, int arity, Expr expression)
    {
        List<Expr> arguments = [];
        Expr head = expression;
        while (head is Expr.Call call)
        {
            arguments.Add(call.Arg);
            head = call.Func;
        }

        arguments.Reverse();
        return head is Expr.Var variable && string.Equals(variable.Name, self, StringComparison.Ordinal) && arguments.Count == arity
            ? arguments
            : null;
    }

    // Every binding of the body with the names its value (or scrutinee) reads.
    private void CollectKeptOwnerBinders(Expr expression, List<(IReadOnlyList<string> Names, HashSet<string> Uses)> binders)
    {
        switch (expression)
        {
            case Expr.Let binding:
                binders.Add(([binding.Name], FreeVars(binding.Value, [])));
                break;
            case Expr.LetResult binding:
                binders.Add(([binding.Name], FreeVars(binding.Value, [])));
                break;
            case Expr.LetRecursive binding:
                binders.Add(([binding.Name], FreeVars(binding.Value, [])));
                break;
            case Expr.Match match:
                binders.Add(([.. match.Cases.SelectMany(arm => PatternBindings(arm.Pattern))], FreeVars(match.Value, [])));
                break;
            default:
                break;
        }

        foreach (Expr child in KeptOwnerChildren(expression))
        {
            CollectKeptOwnerBinders(child, binders);
        }
    }

    // The parameter and every name bound, anywhere in the body, from a value reading one of them.
    private static HashSet<string> DerivedNames(string parameter, List<(IReadOnlyList<string> Names, HashSet<string> Uses)> binders)
    {
        HashSet<string> derived = new(StringComparer.Ordinal) { parameter };
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach ((IReadOnlyList<string> names, HashSet<string> uses) in binders)
            {
                if (uses.Overlaps(derived))
                {
                    foreach (string name in names)
                    {
                        changed |= derived.Add(name);
                    }
                }
            }
        }

        return derived;
    }

    // Whether a value the body returns (any tail position other than a self call) reads a derived
    // name, other than the parameter itself returned as it is (`bare`, when given, says whether one does).
    private bool ExitMayReturn(string self, int arity, Expr expression, HashSet<string> derived, string parameter, ref bool bare)
    {
        switch (expression)
        {
            case Expr.If conditional:
                {
                    bool then = ExitMayReturn(self, arity, conditional.Then, derived, parameter, ref bare);
                    return ExitMayReturn(self, arity, conditional.Else, derived, parameter, ref bare) || then;
                }
            case Expr.Match match:
                {
                    bool any = false;
                    foreach (MatchCase arm in match.Cases)
                    {
                        any |= ExitMayReturn(self, arity, arm.Body, derived, parameter, ref bare);
                    }

                    return any;
                }
            case Expr.Let binding:
                return ExitMayReturn(self, arity, binding.Body, derived, parameter, ref bare);
            case Expr.LetRecursive recursive:
                return ExitMayReturn(self, arity, recursive.Body, derived, parameter, ref bare);
            case Expr.Var variable when string.Equals(variable.Name, parameter, StringComparison.Ordinal):
                bare = true;
                return false;
            default:
                return SelfCallArguments(self, arity, expression) is null && FreeVars(expression, []).Overlaps(derived);
        }
    }

    // A parameter an exit may return as it is is told apart at run time, by comparing the result
    // with it, only where the parameter stays an arena value: the result is then the very value.
    private void RecordKeptOwnerExitResult(TcoContext? tco, int bodyTemp)
    {
        if (tco is not null)
        {
            tco.KeptOwnerExitResult = bodyTemp;
        }
    }

    // At a back edge, per parameter with a slot, per successor: whether it reads a name derived from
    // the parameter that can hold a reference (a number cannot).
    private bool[][] KeptOwnerMentionsAt(TcoContext tco, List<Expr> arguments)
    {
        if (tco.KeptOwnerSlots.Length == 0 || arguments.Count != tco.KeptOwnerSlots.Length)
        {
            return [];
        }

        bool[][] mentions = new bool[tco.KeptOwnerSlots.Length][];
        HashSet<string>[] reads = [.. arguments.Select(argument => FreeVars(argument, []))];
        for (int i = 0; i < mentions.Length; i++)
        {
            HashSet<string> derived = tco.KeptOwnerDerivedNames[i];
            string parameter = tco.ParamNames[i];
            mentions[i] = [.. reads.Select(names => names.Any(name => derived.Contains(name)
                && (string.Equals(name, parameter, StringComparison.Ordinal) || !NamesScalarValue(name))))];
        }

        return mentions;
    }

    private sealed record KeptOwnerEdgeFacts(bool[][] Mentions, IReadOnlySet<OwnershipInfo> Unreached, int[] BareParameters);

    private KeptOwnerEdgeFacts KeptOwnerEdgeAt(TcoContext tco, List<Expr> arguments, (int[] Temps, TypeRef[] Types) lowered, IReadOnlyList<OwnershipInfo> owners)
        => new(
            KeptOwnerMentionsAt(tco, arguments),
            OwnersUnreachedByHandedClosures(tco, arguments, HandedOnArenaClosureArguments(tco, arguments, lowered), owners),
            BareParameterArguments(tco, arguments));

    // At a back edge of a loop with slots: the owners a closure borrows that no successor handing on
    // an arena closure reaches, by any name derived from the owner's own. Such an owner is released
    // as at a back edge handing on no closure.
    private HashSet<OwnershipInfo> OwnersUnreachedByHandedClosures(TcoContext tco, List<Expr> arguments, bool[] handed, IReadOnlyList<OwnershipInfo> owners)
    {
        HashSet<OwnershipInfo> unreached = [];
        if (tco.KeptOwnerSlots.Length == 0)
        {
            return unreached;
        }

        HashSet<string> reads = new(StringComparer.Ordinal);
        for (int i = 0; i < arguments.Count && i < handed.Length; i++)
        {
            if (handed[i])
            {
                reads.UnionWith(FreeVars(arguments[i], []));
            }
        }

        foreach (OwnershipInfo owned in owners)
        {
            if (owned.BorrowedByArenaClosure
                && NameOfLocalSlot(owned.Slot) is { } name
                && !DerivedNames(name, tco.KeptOwnerBinders).Overlaps(reads))
            {
                unreached.Add(owned);
            }
        }

        return unreached;
    }

    private string? NameOfLocalSlot(int slot)
    {
        foreach ((string name, Binding binding) in _scopes.Peek())
        {
            if (binding is Binding.Local { Slot: var local } && local == slot
                || binding is Binding.Scheme { Slot: var scheme } && scheme == slot)
            {
                return name;
            }
        }

        return null;
    }

    private bool NamesScalarValue(string name)
        => Lookup(name) is { } binding
            && Prune(binding.Type) is TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune;
}

public sealed partial class Lowering
{
    // An owner a slot can hold: a reference-counted value released by one marker, with nothing
    // else (retains its cell holds, a resource, a constructor's own fields) to release beside it.
    private bool IsKeptOwnerSlotDroppable(OwnershipInfo owned)
        => owned.BorrowedByArenaClosure
            && owned.RuntimeManaged
            && !owned.IsResource
            && !owned.IsResourceBearing
            && !owned.PerceusPatternOwner
            && owned.PlacedPatternOwnerRelease is null
            && owned.ArenaCellRetains is null
            && owned.ParkedArenaCellRetains is null
            && owned.Type is { } type
            && Prune(type) switch
            {
                TypeRef.TList or TypeRef.TTuple or TypeRef.TFun or TypeRef.TVar => false,
                TypeRef.TNamedType named => !HasRuntimeManagedChildFields(named),
                _ => true,
            };

    private bool SameKeptOwnerDrop(OwnershipInfo plan, OwnershipInfo owned)
        => string.Equals(plan.TypeName, owned.TypeName, StringComparison.Ordinal)
            && string.Equals(Pretty(Prune(plan.Type!)), Pretty(Prune(owned.Type!)), StringComparison.Ordinal);

    // The one owner a back edge provisionally keeps for the closure it hands to `position` alone.
    private OwnershipInfo? ProvisionalKeptOwner(PendingTcoReset info, int position)
    {
        int[] handed = [.. Enumerable.Range(0, info.HandsOnArenaClosure.Length).Where(index => info.HandsOnArenaClosure[index])];
        if (handed is not [int only] || only != position)
        {
            return null;
        }

        OwnershipInfo[] kept = [.. info.IterationOwnedDrops.Where(owned => owned.BorrowedByArenaClosure)];
        return kept is [OwnershipInfo owner] && IsKeptOwnerSlotDroppable(owner) ? owner : null;
    }

    // At the function's end, every back edge lowered: the owner each slot's releases repeat.
    private void DecideKeptOwnerPlans(TcoContext tco)
    {
        PendingTcoReset[] edges = [.. _pendingTcoResets.Values.Where(reset => ReferenceEquals(reset.Tco, tco))];
        for (int i = 0; i < tco.KeptOwnerSlots.Length; i++)
        {
            OwnershipInfo? plan = null;
            bool consistent = true;
            foreach (PendingTcoReset edge in edges)
            {
                if (ProvisionalKeptOwner(edge, i) is { } owner)
                {
                    consistent &= plan is null || SameKeptOwnerDrop(plan, owner);
                    plan ??= owner;
                }
            }

            tco.KeptOwnerPlans[i] = tco.KeptOwnerSlots[i] >= 0 && consistent ? plan : null;
        }

        PropagateKeptOwnerPlans(tco, edges);
    }

    // Releases the owner a slot holds, when it holds one.
    private void EmitKeptOwnerSlotRelease(int slot, OwnershipInfo plan)
    {
        int held = NewTemp();
        Emit(new IrInst.LoadLocal(held, slot));
        int zero = NewTemp();
        Emit(new IrInst.LoadConstInt(zero, 0));
        int present = NewTemp();
        Emit(new IrInst.CmpIntNe(present, held, zero));
        string skip = NewLabel("rc_kept_owner_slot_empty");
        Emit(new IrInst.JumpIfFalse(present, skip));
        Emit(new IrInst.RcDrop(held, plan.TypeName, -1, RuntimeManaged: true));
        Emit(new IrInst.Label(skip));
    }

    private void EmitKeptOwnerSlotStore(int slot, OwnershipInfo? owner)
    {
        int value = NewTemp();
        if (owner is null)
        {
            Emit(new IrInst.LoadConstInt(value, 0));
        }
        else
        {
            Emit(new IrInst.LoadLocal(value, owner.Slot));
        }

        Emit(new IrInst.StoreLocal(slot, value));
    }

    // Before an exit: a slot whose parameter the exit cannot return is released.
    private void EmitKeptOwnerSlotExitReleases(TcoContext? tco)
    {
        if (tco is null || tco.KeptOwnerSlots.Length == 0)
        {
            return;
        }

        DecideKeptOwnerPlans(tco);
        for (int i = 0; i < tco.KeptOwnerSlots.Length; i++)
        {
            if (tco.KeptOwnerPlans[i] is not { } plan || tco.KeptOwnerExitMayReturn[i])
            {
                continue;
            }

            if (!tco.KeptOwnerExitReturnsParameter[i])
            {
                EmitKeptOwnerSlotRelease(tco.KeptOwnerSlots[i], plan);
            }
            else if (tco.KeptOwnerExitResult >= 0 && !tco.IsRuntimeManagedSlot(tco.ParamSlots[i]))
            {
                int parameter = NewTemp();
                Emit(new IrInst.LoadLocal(parameter, tco.ParamSlots[i]));
                int other = NewTemp();
                Emit(new IrInst.CmpIntNe(other, parameter, tco.KeptOwnerExitResult));
                string skip = NewLabel("rc_kept_owner_slot_returned");
                Emit(new IrInst.JumpIfFalse(other, skip));
                EmitKeptOwnerSlotRelease(tco.KeptOwnerSlots[i], plan);
                Emit(new IrInst.Label(skip));
            }
        }
    }

    // At a back edge, its placements final: release, keep or forget each slot, then store the owner
    // this edge keeps for the closure it hands to the slot's parameter.
    private void EmitKeptOwnerSlotBackEdge(PendingTcoReset info)
    {
        TcoContext tco = info.Tco;
        if (TryEmitKeptOwnerSlotMoves(info))
        {
            return;
        }

        for (int i = 0; i < tco.KeptOwnerPlans.Length; i++)
        {
            if (tco.KeptOwnerPlans[i] is not { } plan)
            {
                continue;
            }

            int slot = tco.KeptOwnerSlots[i];
            bool[] mentions = i < info.KeptOwnerEdge.Mentions.Length ? info.KeptOwnerEdge.Mentions[i] : [];
            bool known = mentions.Length == info.ArgTemps.Length;
            bool othersMention = !known || mentions.Where((_, index) => index != i).Any(mentioned => mentioned);
            OwnershipInfo? owner = ResolvedKeptOwner(info, i, plan, out bool handsOnHere);
            if (!othersMention && !mentions[i])
            {
                EmitKeptOwnerSlotRelease(slot, plan);
                EmitKeptOwnerSlotStore(slot, owner);
            }
            else if (othersMention || handsOnHere)
            {
                EmitKeptOwnerSlotStore(slot, owner);
            }
        }
    }

    // The owner this back edge keeps, now final, for the closure it hands to `position` alone.
    private OwnershipInfo? ResolvedKeptOwner(PendingTcoReset info, int position, OwnershipInfo plan, out bool handsOnHere)
    {
        int[] handed = [.. Enumerable.Range(0, info.HandsOnArenaClosure.Length)
            .Where(index => info.HandsOnArenaClosure[index]
                && (index >= info.ParamSlots.Length || !info.Tco.IsRuntimeManagedSlot(info.ParamSlots[index])))];
        OwnershipInfo[] kept = [.. info.IterationOwnedDrops.Where(owned => KeptForHandedOnArenaClosure(info, owned))];
        handsOnHere = handed.Contains(position) && kept.Length > 0;
        if (handed is not [int only] || only != position)
        {
            return null;
        }

        HashSet<int>? reached = null;
        return kept is [OwnershipInfo owner]
            && IsKeptOwnerSlotDroppable(owner)
            && SameKeptOwnerDrop(plan, owner)
            && !ArenaSuccessorMayHoldPartOf(info, owner, successorsNormalized: false, ref reached)
                ? owner
                : null;
    }
}
