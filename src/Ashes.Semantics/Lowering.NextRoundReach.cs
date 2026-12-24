using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// Whether a later round of a loop may reach a value an earlier round made or held, and the release
/// of what a loop parks once no round can.
/// <para>
/// A round receives what earlier rounds made through the loop's parameters only: a value that
/// exists in round k is reachable in round k + 1 from the successors of the back edge, and a
/// successor holds only what its expression names. Parameter p flows to parameter q when, at some
/// back edge of the loop, the successor for q names p or a name bound from a value naming p. A
/// value reachable in round k + n is then held by a parameter at the end of a path of n - 1 flows.
/// Parameters whose type can hold neither the value nor a closure are left out: nothing of such a
/// type points to it. Where the flows have no cycle the longest path bounds the rounds a value
/// lives: <see cref="RoundsThatMayReach"/> answers with that number, 0 when no parameter can hold
/// the value at all, and nothing when some round may always reach it.
/// </para>
/// <para>
/// The lists a loop pushes one owner a round onto and releases when the function returns (the
/// owner behind an arena value, a closure parameter's old value a successor may borrow) are cut
/// at the back edge with that answer (<c>GRC_NO_NEXTROUNDREACH</c>): beside each list the loop
/// remembers the list's head as it was at each of the last rounds the answer counts, and releases
/// the cells behind the oldest remembered head. One cell stays a round longer than its round
/// needs, so the list is as long as the rounds the answer counts and no longer. Not in a
/// coroutine body, and not in a body that installs a handler or performs an operation.
/// </para>
/// <para>
/// A parameter a back edge hands on by its own name (<c>loop(i + 1)(st)</c>) holds in the next
/// round what it held in this one. That is no flow of the parameter to itself: a value is as far
/// along its path after such an edge as before it, so the path still ends. It is no step along
/// the path either, so the answer counts the back edges handing no holding parameter on, and the
/// lists are cut at those edges only (<c>GRC_NO_HANDEDONPARAMETERSTAYS</c> counts every round and
/// takes the handing on for a flow). With each parameter ranked by the longest path of flows
/// leaving it, the highest rank among a value's holders never rises at a back edge, and falls at
/// each edge that hands no holder on.
/// </para>
/// <para>
/// A parameter placed reference-counted whose type is admitted whole owns every value it points
/// to: each back edge copies or retains its successor, so nothing the loop parked keeps its value
/// (<c>GRC_NO_COUNTEDPARAMETEROWNS</c> takes it for a holder). It ends every path that comes to
/// it, as one step, since the successor is copied after the edge's cut, and an edge handing it on
/// is counted. That holds only while no parameter without references of its own is given a part
/// of it: such a parameter would point to the value without a count once the counted one was
/// replaced, so a counted parameter that flows to one stays an ordinary holder. A closure
/// parameter kept in the arena takes references with such a flow, its successor being copied.
/// </para>
/// </summary>
public sealed partial class Lowering
{
    private const int LongestReachCounted = 6;

    private static bool NextRoundReachEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_NEXTROUNDREACH") is null;

    private readonly Dictionary<TcoContext, List<(int Slot, TypeRef Element)>> _roundParkLists =
        new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<(TcoContext Loop, int Slot), int[]> _roundParkHeads = [];

    private readonly Dictionary<TcoContext, int> _backEdgeJumps = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<(TcoContext Loop, string Type), ReachAnswer> _roundsThatMayReach = [];

    // `Rounds` as `RoundsThatMayReach` answers; `Holds` the parameters, by ordinal, that can hold
    // the value.
    private sealed record ReachAnswer(int? Rounds, bool[] Holds);

    private static bool HandedOnParameterStaysEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_HANDEDONPARAMETERSTAYS") is null;

    private void NoteBackEdgeJump(TcoContext tco)
        => _backEdgeJumps[tco] = _backEdgeJumps.GetValueOrDefault(tco) + 1;

    // A list a loop's body or back edge pushes owners onto, one list cell a push.
    private void NoteRoundParkList(int listSlot, TypeRef elementType)
    {
        if ((_tcoCtx ?? _resolvingBackEdgeLoop) is not { } tco)
        {
            return;
        }

        if (!_roundParkLists.TryGetValue(tco, out List<(int Slot, TypeRef Element)>? lists))
        {
            lists = [];
            _roundParkLists[tco] = lists;
        }

        lists.Add((listSlot, elementType));
    }

    /// <summary>
    /// For a value of <paramref name="valueType"/> that exists in some round of the loop, or an
    /// arena value pointing to one: the number of later back edges not handing a holder on
    /// (<see cref="BackEdgeHandsOnAHolder"/>) after which no round can reach it. 0 when the next
    /// round cannot; null when no bound is proven. Asked while the back edges are emitted, when
    /// every back edge of the loop and every type is known.
    /// </summary>
    private int? RoundsThatMayReach(TcoContext tco, TypeRef valueType)
        => ReachOf(tco, valueType).Rounds;

    // Whether the back edge hands a parameter that can hold a value of the type on by its own
    // name. The parameter then holds in the next round what it held in this one, so the edge
    // brings no value closer to its last round and is not counted. The edge is the loop's own, in
    // the record it has when its block is emitted.
    private bool BackEdgeHandsOnAHolder(PendingTcoReset edge, TypeRef valueType)
    {
        bool[] holds = ReachOf(edge.Tco, valueType).Holds;
        return HandedOnParameterStaysEnabled
            && Enumerable.Range(0, Math.Min(holds.Length, edge.ArgExpressions.Length))
                .Any(ordinal => holds[ordinal] && HandsOn(edge, ordinal));
    }

    private ReachAnswer ReachOf(TcoContext tco, TypeRef valueType)
    {
        (TcoContext, string) key = (tco, Pretty(ResolveTypeDeep(valueType)));
        if (!_roundsThatMayReach.TryGetValue(key, out ReachAnswer? answer))
        {
            answer = ComputeRoundsThatMayReach(tco, valueType);
            _roundsThatMayReach[key] = answer;
        }

        return answer;
    }

    private ReachAnswer ComputeRoundsThatMayReach(TcoContext tco, TypeRef valueType)
    {
        List<PendingTcoReset> edges = [.. _pendingTcoResets.Values.Where(edge => ReferenceEquals(edge.Tco, tco))];
        int parameters = tco.ParamNames.Count;
        if (!NextRoundReachEnabled
            || _inCoroutineBody
            || tco.Body is not { } body
            || edges.Count == 0
            || edges.Count != _backEdgeJumps.GetValueOrDefault(tco)
            || edges.Exists(edge => edge.ArgExpressions.Length != parameters || edge.ArgTypes.Length != parameters)
            || InstallsHandlerOrPerforms(body))
        {
            return new ReachAnswer(null, []);
        }

        bool[] holds = [.. Enumerable.Range(0, parameters)
            .Select(ordinal => !HoldsNoRoundsValue(edges, ordinal)
                && edges.Exists(edge => ParameterTypeMayReach(edge.ArgTypes[ordinal], valueType)))];
        List<int>[] flows = [.. Enumerable.Range(0, parameters).Select(_ => new List<int>())];
        List<Expr> nodes = AllNodesOf(body);
        for (int from = 0; from < parameters; from++)
        {
            if (!holds[from])
            {
                continue;
            }

            HashSet<string> carried = NamesCarrying(tco.ParamNames[from], nodes);
            flows[from].AddRange(Enumerable.Range(0, parameters)
                .Where(to => holds[to] && edges.Exists(edge => FlowsAt(edge, from, to, carried, nodes))));
        }

        bool[] owns = ParametersOwningWhatTheyHold(tco, edges, holds, flows);
        int longest = 0;
        int[] depth = new int[parameters];
        for (int ordinal = 0; ordinal < parameters; ordinal++)
        {
            if (holds[ordinal])
            {
                longest = Math.Max(longest, LongestFlowFrom(ordinal, flows, depth, []));
            }
        }

        bool[] holdsUncounted = [.. holds.Select((held, ordinal) => held && !owns[ordinal])];
        return new ReachAnswer(longest > LongestReachCounted ? null : longest, holdsUncounted);
    }

    private static bool CountedParameterOwnsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_COUNTEDPARAMETEROWNS") is null;

    // Whether a closure parameter kept in the arena takes references to what its successor names of
    // the counted parameter `from`: every back edge copies such a successor onto the counted heap
    // before it releases the old value of `from` (CopySuccessorClosuresOverReplacedParameters), the
    // copy owns its captures, which every closure of an admitted type does, and the parameter's
    // owned slot or its list keeps the copy as long as the closure is reached.
    private bool CountedParameterFlowsAsCopiedClosure(TcoContext tco, PendingTcoReset edge, int from, int to)
        => CountedParameterOwnsEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORCLOSUREBESIDEREPLACEDPARAMETER") is null
            && !LeavesClosureParameterBackEdgeOut
            && _ownedClosureLoopParameters.TryGetValue(tco, out List<OwnedClosureParameter>? placed)
            && placed.Exists(parameter => parameter.Ordinal == to)
            && edge.ParamPlacements[to]?.Representation != TcoPlacementRepresentation.RuntimeRc
            && edge.ParamPlacements[from]?.Representation == TcoPlacementRepresentation.RuntimeRc
            && Prune(edge.ArgTypes[from]) is not TypeRef.TFun
            && !BackEdgeLeavesSlot(edge, from)
            && Prune(edge.ArgTypes[to]) is TypeRef.TFun function
            && IsOwnedClosureParameterType(function)
            && IsClosureDataAdmissible(function);

    // Whether the back edge's successor for `to` names the parameter `from` or a name bound from it.
    private bool SuccessorNames(PendingTcoReset edge, int to, int from)
        => edge.Tco.Body is { } body
            && MentionsAnyName(edge.ArgExpressions[to], NamesCarrying(edge.Tco.ParamNames[from], AllNodesOf(body)));

    // The holding parameters that own whatever they point to, by ordinal; the flows leaving them
    // are taken out of `flows`. One that flows to a parameter outside the set is no member, unless
    // that one takes a reference with every flow: it may point into the value without a reference.
    private bool[] ParametersOwningWhatTheyHold(TcoContext tco, List<PendingTcoReset> edges, bool[] holds, List<int>[] flows)
    {
        bool[] owns = new bool[holds.Length];
        List<PendingTcoReset> placed = [.. edges.Select(TcoBackEdgeRefreshRuntimeManagedParams)];
        if (!CountedParameterOwnsEnabled || !GeneralRcEnabled || !placed.TrueForAll(BackEdgeNormalizesCountedSuccessors))
        {
            return owns;
        }

        for (int ordinal = 0; ordinal < holds.Length; ordinal++)
        {
            owns[ordinal] = holds[ordinal]
                && tco.ParamPlacements[tco.ParamSlots[ordinal]].Current?.Representation == TcoPlacementRepresentation.RuntimeRc
                && edges.TrueForAll(edge => IsClosureDataAdmissible(edge.ArgTypes[ordinal]) || IsGeneralRcAdmissible(edge.ArgTypes[ordinal]));
        }

        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int ordinal = 0; ordinal < holds.Length; ordinal++)
            {
                if (owns[ordinal]
                    && flows[ordinal].Exists(to => !owns[to] && !placed.TrueForAll(edge => CountedParameterFlowsAsCopiedClosure(tco, edge, ordinal, to))))
                {
                    owns[ordinal] = false;
                    changed = true;
                }
            }
        }

        foreach (int ordinal in Enumerable.Range(0, holds.Length).Where(ordinal => owns[ordinal]))
        {
            flows[ordinal].Clear();
        }

        return owns;
    }

    // Whether the back edge stores a copy or a reference of its own in every counted parameter it
    // replaces. The other ways over a back edge store some successors as they are.
    private bool BackEdgeNormalizesCountedSuccessors(PendingTcoReset edge)
        => TcoBackEdgeTakesRuntimeManagedReset(edge) || TcoBackEdgeTakesRuntimeManagedSuccessorsWithoutReset(edge);

    // Whether every back edge of the loop hands the parameter on as it is. Its value is then the
    // one the loop was entered with, in every round: it points to nothing a round made, and what
    // it points to it does not have from the loop
    // (<c>GRC_NO_UNCHANGEDPARAMETERHOLDSNOROUNDSVALUE</c> takes it for a holder).
    private static bool HoldsNoRoundsValue(List<PendingTcoReset> edges, int ordinal)
        => Environment.GetEnvironmentVariable("GRC_NO_UNCHANGEDPARAMETERHOLDSNOROUNDSVALUE") is null
            && edges.TrueForAll(edge => ordinal < edge.PassThrough.Length && edge.PassThrough[ordinal]);

    // Whether the back edge's successor for the parameter is the parameter itself, by its name.
    private static bool HandsOn(PendingTcoReset edge, int ordinal)
        => NamesParameter(edge.ArgExpressions[ordinal], edge.Tco, ordinal) && !IsRebound(edge, ordinal);

    private static bool NamesParameter(Expr successor, TcoContext tco, int ordinal)
        => ordinal < tco.ParamNames.Count
            && successor is Expr.Var handed
            && string.Equals(handed.Name, tco.ParamNames[ordinal], StringComparison.Ordinal);

    private static bool IsRebound(PendingTcoReset edge, int ordinal)
        => ordinal < edge.ReboundParameterName.Length && edge.ReboundParameterName[ordinal];

    // Whether the successor for the parameter is a new value a match or a let bound to the
    // parameter's name (`match mks(i) with | (k :: _) :: x :: _ -> loop(i + 1)(n)(k)(part(x))`).
    // Asked in the scope of the self-call. Such an edge replaces the parameter, so it is counted;
    // taken for one that hands it on, it cut nothing, and where every other edge does hand it on
    // the loop kept every list whole (<c>GRC_NO_REBOUNDPARAMETERNAMEISNEW</c>).
    private bool IsReboundParameterName(TcoContext tco, Expr successor, int ordinal)
        => Environment.GetEnvironmentVariable("GRC_NO_REBOUNDPARAMETERNAMEISNEW") is null
            && NamesParameter(successor, tco, ordinal)
            && !(ordinal < tco.ParamSlots.Count
                && Lookup(((Expr.Var)successor).Name) is Binding.Local local
                && local.Slot == tco.ParamSlots[ordinal]);

    // Whether the back edge gives the parameter `to` a value that may hold what `from` holds;
    // `carried` are the names carrying the value of `from`. The parameter's own name bound to a new
    // value holds the old one only where some binding of that name is made from a carrying one.
    private static bool FlowsAt(PendingTcoReset edge, int from, int to, HashSet<string> carried, List<Expr> nodes)
    {
        if (from == to && NamesParameter(edge.ArgExpressions[to], edge.Tco, to))
        {
            return IsRebound(edge, to)
                ? BindingsOfNameMayCarry(edge.Tco.ParamNames[to], carried, nodes)
                : !HandedOnParameterStaysEnabled;
        }

        return MentionsAnyName(edge.ArgExpressions[to], carried);
    }

    // Whether a let or a match in the loop's body binds the name to a value naming one of `carried`,
    // or none of them binds it at all, in which case what did is not known.
    private static bool BindingsOfNameMayCarry(string name, HashSet<string> carried, List<Expr> nodes)
    {
        List<Expr> binding = [.. nodes.Where(node => NamesBoundBy(node).Contains(name))];
        return binding.Count == 0 || binding.Exists(node => BindsCarriedValue(node, carried));
    }

    // Whether a value of the parameter's type can point to a value of `valueType`: it can when a
    // part of it is of a type not known or a function, which holds what it captured whatever its
    // type says, or when one of its parts is of the value's type.
    private bool ParameterTypeMayReach(TypeRef parameterType, TypeRef valueType)
    {
        TypeRef parameter = Prune(parameterType);
        if (CanArenaReset(parameter))
        {
            return false;
        }

        TypeRef value = Prune(valueType);
        if (!CollectHeapComponentTypes(parameter, [], []) || ContainsUnresolvedLayoutType(parameter, []))
        {
            return true;
        }

        return value is not TypeRef.TFun
            && (!CollectHeapComponentTypes(value, [], [])
                || CallResultMayContainArgumentType(parameter, value, new HashSet<string>(StringComparer.Ordinal)));
    }

    // The parameter's name and every name bound from a value naming it or such a name.
    private static HashSet<string> NamesCarrying(string parameter, List<Expr> nodes)
    {
        HashSet<string> carried = new(StringComparer.Ordinal) { parameter };
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (Expr node in nodes)
            {
                changed |= AddNamesBoundFromCarried(node, carried);
            }
        }

        return carried;
    }

    // The number of parameters on the longest path of flows starting at `from`; more than
    // `LongestReachCounted` when a path returns to a parameter it passed. `depth` holds the answer
    // for a parameter already walked, `walking` the parameters on the path being walked.
    private static int LongestFlowFrom(int from, List<int>[] flows, int[] depth, HashSet<int> walking)
    {
        if (depth[from] != 0)
        {
            return depth[from];
        }

        if (!walking.Add(from))
        {
            return LongestReachCounted + 1;
        }

        int longest = 0;
        foreach (int to in flows[from])
        {
            longest = Math.Max(longest, LongestFlowFrom(to, flows, depth, walking));
        }

        walking.Remove(from);
        depth[from] = Math.Min(longest + 1, LongestReachCounted + 1);
        return depth[from];
    }

    private readonly Dictionary<TcoContext, List<(int Slot, TypeRef Value)>> _roundsBoundedFlags =
        new(ReferenceEqualityComparer.Instance);

    // A slot of the loop being lowered that is non-zero from the first back edge on when the rounds
    // that may reach a value of the type are bounded, so an owner pushed onto one of the loop's
    // lists is released a bounded number of rounds later; -1 outside a loop. A counted closure an
    // arena value of the round takes is then kept by its reference on such a list instead of
    // copied to the arena, where the copy of every round stays until the loop returns
    // (<c>GRC_NO_BOUNDEDOWNEROVERARENACOPY</c>).
    private int RoundsBoundedFlagSlot(TypeRef valueType)
    {
        if (!NextRoundReachEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_BOUNDEDOWNEROVERARENACOPY") is not null
            || _tcoCtx is not { } tco)
        {
            return -1;
        }

        if (!_roundsBoundedFlags.TryGetValue(tco, out List<(int Slot, TypeRef Value)>? flags))
        {
            flags = [];
            _roundsBoundedFlags[tco] = flags;
        }

        int slot = NewLocal();
        flags.Add((slot, valueType));
        return slot;
    }

    private void EmitRoundsBoundedFlags(PendingTcoReset info)
    {
        foreach ((int slot, TypeRef value) in _roundsBoundedFlags.GetValueOrDefault(info.Tco, []))
        {
            if (RoundsThatMayReach(info.Tco, value) is not null)
            {
                int oneTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(oneTemp, 1));
                Emit(new IrInst.StoreLocal(slot, oneTemp));
            }
        }
    }

    // At a back edge, after the edge's own pushes: each list of the loop gives up what no later
    // round can reach.
    private void ReleaseParkedBeyondReach(PendingTcoReset info)
    {
        EmitRoundsBoundedFlags(info);
        List<(int Slot, TypeRef Element)> lists = [.. _roundParkLists.GetValueOrDefault(info.Tco, [])];
        if (_ownedClosureLoopParameters.TryGetValue(info.Tco, out List<OwnedClosureParameter>? placed))
        {
            lists.AddRange(placed
                .Where(parameter => parameter.Ordinal < info.ArgTypes.Length)
                .Select(parameter => (parameter.ParkSlot, info.ArgTypes[parameter.Ordinal])));
        }

        lists.AddRange(_countedClosureSlotParks
            .Where(park => ReferenceEquals(park.Key.Loop, info.Tco) && park.Key.Ordinal < info.ArgTypes.Length)
            .Select(park => (park.Value, info.ArgTypes[park.Key.Ordinal])));
        foreach ((int slot, TypeRef element) in lists)
        {
            if (RoundsThatMayReach(info.Tco, element) is not { } rounds)
            {
                continue;
            }

            TypeRef listType = new TypeRef.TList(element);
            if (rounds == 0)
            {
                CleanClosuresBeforeParkedRelease(info, element);
                EmitGeneralRcOwnedSlotDrops([new GeneralRcOwnedSlot(slot, listType, Loop: null, Branches: [])]);
                continue;
            }

            if (BackEdgeHandsOnAHolder(info, element))
            {
                continue;
            }

            EmitReleaseBehindOldestHead((info.Tco, slot), listType, rounds);
        }
    }

    // `heads[i]` is the list's head as it was after the back edge i + 1 rounds ago. What lies behind
    // the oldest was pushed more rounds ago than may reach it.
    private void EmitReleaseBehindOldestHead((TcoContext Loop, int Slot) list, TypeRef listType, int rounds)
    {
        if (!_roundParkHeads.TryGetValue(list, out int[]? heads) || heads.Length != rounds)
        {
            heads = [.. Enumerable.Range(0, rounds).Select(_ => NewLocal())];
            _roundParkHeads[list] = heads;
        }

        string keptLabel = NewLabel("parked_beyond_reach_none");
        int oldestTemp = NewTemp();
        Emit(new IrInst.LoadLocal(oldestTemp, heads[^1]));
        EmitSkipUnlessPresent(oldestTemp, keptLabel);
        int behindTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(behindTemp, oldestTemp, 8));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreMemOffset(oldestTemp, 8, zeroTemp));
        int behindSlot = NewLocal();
        Emit(new IrInst.StoreLocal(behindSlot, behindTemp));
        EmitGeneralRcOwnedSlotDrops([new GeneralRcOwnedSlot(behindSlot, listType, Loop: null, Branches: [])]);
        Emit(new IrInst.Label(keptLabel));
        for (int index = rounds - 1; index > 0; index--)
        {
            int olderTemp = NewTemp();
            Emit(new IrInst.LoadLocal(olderTemp, heads[index - 1]));
            Emit(new IrInst.StoreLocal(heads[index], olderTemp));
        }

        int headTemp = NewTemp();
        Emit(new IrInst.LoadLocal(headTemp, list.Slot));
        Emit(new IrInst.StoreLocal(heads[0], headTemp));
    }
}
