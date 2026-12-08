using Ashes.Frontend;
using Ashes.Semantics;
using Shouldly;

namespace Ashes.Tests;

public sealed class ReuseDecisionTests
{
    private const string EntryCopySource = """
        type Tree =
            | Leaf
            | Node(Tree, Int, Tree)

        let recursive grow count tree =
            if count <= 0
            then tree
            else
                match tree with
                    | Leaf -> grow(count - 1)(Node(Leaf)(1)(Leaf))
                    | Node(left, value, right) ->
                        grow(count - 1)(Node(left)(value + 1)(right))

        let recursive outer batch batches tree =
            if batch >= batches
            then tree
            else outer(batch + 1)(batches)(grow(2)(tree))

        let nested = outer(0)(3)(Node(Leaf)(0)(Leaf))

        let update amount =
            (let recursive go tree =
                match tree with
                    | Leaf -> Leaf
                    | Node(left, value, right) ->
                        Node(go(left))(value + amount)(go(right))
            in go)

        let recursive specializedOuter batch batches tree =
            if batch >= batches
            then tree
            else
                specializedOuter(batch + 1)(batches)(update(1)(tree))

        let specialized =
            specializedOuter(0)(3)(Node(Leaf)(0)(Leaf))

        let recursive bump count tree =
            if count <= 0
            then tree
            else
                match tree with
                    | Leaf -> bump(count - 1)(Node(Leaf)(1)(Leaf))
                    | Node(left, value, right) ->
                        bump(count - 1)(Node(left)(value + 100)(right))

        let base = bump(1)(Leaf)
        let keep = base
        let updated = bump(2)(base)
        in (nested, specialized, keep, updated)
        """;

    private const string CandidateRejectionSource = """
        type Item =
            | value: Int

        let recursive make count =
            if count <= 0
            then []
            else Item(value = count) :: make(count - 1)

        let recursive increment amount items =
            match items with
                | [] -> []
                | Item(value) :: rest ->
                    Item(value = value + amount) :: increment(amount)(rest)

        let recursive find target items =
            match items with
                | [] -> -1
                | Item(value) :: rest ->
                    if value == target then value else find(target)(rest)

        let shared = make(2)
        let keep = shared
        let rejectedUnique = increment(1)(shared)
        let rejectedShape = find(2)(make(3))
        in (keep, rejectedUnique, rejectedShape)
        """;

    // The specialized calls take their accumulator from a loop parameter: a reuse specialization
    // rebuilds an arena accumulator, and a call result handed over on the reference-counted heap
    // takes the ordinary path instead.
    [Test]
    public void GeneratedSpecialization_RetainsSourceCandidateAndResetSafetyDecision()
    {
        const string source = """
            type Item =
                | value: Int

            let recursive increment items =
                match items with
                    | [] -> []
                    | Item(value) :: rest ->
                        Item(value = value + 1) :: increment(rest)

            let recursive settle turns items =
                if turns <= 0
                then increment(items)
                else settle(turns - 1)(items)

            let recursive finish turns items =
                if turns <= 0
                then increment(items)
                else finish(turns - 1)(items)

            let first = settle(2)([Item(value = 1), Item(value = 2)])
            let second = finish(3)([Item(value = 3)])
            in (first, second)
            """;

        Lowering lowering = LowerRegionSpecializationProgram(source, "reuse-decisions.ash");
        IReadOnlyList<ReuseDecision> decisions = lowering.ReuseDecisions
            .Where(decision =>
                decision.Decision is ReuseDecisionKind.SpecializationGeneration
                    or ReuseDecisionKind.ResetSafetyQualification)
            .ToList();

        decisions.Count.ShouldBe(2, "the cached specialization should be described once");
        ReuseDecision generated = decisions[0];
        generated.Decision.ShouldBe(ReuseDecisionKind.SpecializationGeneration);
        generated.Mechanism.ShouldBe(ReuseDecisionMechanism.Specialization);
        generated.Outcome.ShouldBe(ReuseDecisionOutcome.Generated);
        generated.Reason.ShouldBe(ReuseDecisionReason.SpecializableCall);
        generated.Candidate.ShouldNotBeNull();
        generated.Candidate.Kind.ShouldBe(ReuseCandidateKind.Parameter);
        generated.Candidate.SourceName.ShouldBe("items");
        generated.RelatedGeneratedLabel.ShouldBeNull();
        generated.Function.Kind.ShouldBe(IrFunctionOriginKind.ReuseSpecialization);
        generated.Function.Source.ShouldNotBeNull();
        generated.Function.Source.SourceName.ShouldBe("increment");
        generated.Location.ShouldNotBeNull();
        generated.Location.Value.FilePath.ShouldBe("reuse-decisions.ash");

        ReuseDecision qualified = decisions[1];
        qualified.Decision.ShouldBe(ReuseDecisionKind.ResetSafetyQualification);
        qualified.Outcome.ShouldBe(ReuseDecisionOutcome.Accepted);
        qualified.Reason.ShouldBe(ReuseDecisionReason.NoResetInvalidatingAllocation);
        qualified.Candidate.ShouldNotBeNull();
        qualified.Candidate.SourceName.ShouldBe("items");
        qualified.RelatedGeneratedLabel.ShouldNotBeNull();
        qualified.Function.ShouldBe(generated.Function);
        qualified.Location.ShouldBe(generated.Location);
    }

    [Test]
    public void ResetSafetyRejection_RetainsTheConcreteAllocationReasonAndLocation()
    {
        const string source = """
            type Item =
                | value: Str

            let recursive append items =
                match items with
                    | [] -> []
                    | Item(value) :: rest ->
                        Item(value = value + "!") :: append(rest)

            let recursive settle turns items =
                if turns <= 0
                then append(items)
                else settle(turns - 1)(items)

            settle(2)([Item(value = "item"), Item(value = "item")])
            """;

        Lowering lowering = LowerRegionSpecializationProgram(source, "reuse-rejection.ash");
        ReuseDecision rejection = lowering.ReuseDecisions.Single(
            decision => decision.Decision == ReuseDecisionKind.ResetSafetyQualification);

        rejection.Outcome.ShouldBe(ReuseDecisionOutcome.Rejected);
        rejection.Reason.ShouldBe(ReuseDecisionReason.StringConcatenationAllocation);
        rejection.Candidate.ShouldNotBeNull();
        rejection.Candidate.SourceName.ShouldBe("items");
        rejection.Function.Source.ShouldNotBeNull();
        rejection.Function.Source.SourceName.ShouldBe("append");
        rejection.RelatedGeneratedLabel.ShouldNotBeNull();
        rejection.Location.ShouldNotBeNull();
        rejection.Location.Value.FilePath.ShouldBe("reuse-rejection.ash");
    }

    [Test]
    public void EntryCopies_RetainFinalDirectAndSpecializationOutcomes()
    {
        IReadOnlyList<ReuseDecision> decisions =
            LowerRegionSpecializationProgram(EntryCopySource, "entry-copy.ash").ReuseDecisions
                .Where(decision => decision.Decision == ReuseDecisionKind.EntryCopy)
                .ToList();

        ReuseDecision grow = EntryCopy(decisions, "grow");
        grow.Mechanism.ShouldBe(ReuseDecisionMechanism.DirectInPlace);
        grow.Outcome.ShouldBe(ReuseDecisionOutcome.Elided);
        grow.Reason.ShouldBe(ReuseDecisionReason.OwnershipMoveSafe);
        grow.MoveSafetyCauses.ShouldBe(ParameterMoveSafetyCause.None);

        ReuseDecision outer = EntryCopy(decisions, "specializedOuter");
        outer.Mechanism.ShouldBe(ReuseDecisionMechanism.Specialization);
        outer.Outcome.ShouldBe(ReuseDecisionOutcome.Elided);
        outer.Reason.ShouldBe(ReuseDecisionReason.OwnershipMoveSafe);

        ReuseDecision bump = EntryCopy(decisions, "bump");
        bump.Mechanism.ShouldBe(ReuseDecisionMechanism.DirectInPlace);
        bump.Outcome.ShouldBe(ReuseDecisionOutcome.Retained);
        bump.Reason.ShouldBe(ReuseDecisionReason.OwnershipMoveSafetyRejected);
        bump.MoveSafetyCauses.ShouldNotBe(ParameterMoveSafetyCause.None);

        foreach (ReuseDecision decision in new[] { grow, outer, bump })
        {
            decision.Candidate.ShouldNotBeNull();
            decision.Candidate.Kind.ShouldBe(ReuseCandidateKind.Parameter);
            decision.Candidate.SourceName.ShouldBe("tree");
            decision.Candidate.LocalSlot.ShouldNotBeNull();
            decision.Location.ShouldNotBeNull();
            decision.Location.Value.FilePath.ShouldBe("entry-copy.ash");
        }
    }

    [Test]
    public void DirectReader_OmitsEntryCopyWhenNoStructuralReuseSurvives()
    {
        const string source = """
            type Tree =
                | Leaf
                | Node(Tree, Int, Tree)

            let recursive find target tree =
                match tree with
                    | Leaf -> -1
                    | Node(left, value, _) ->
                        if value == target then value else find(target)(left)

            find(2)(Node(Node(Leaf)(1)(Leaf))(2)(Leaf))
            """;

        ReuseDecision decision = LowerProgram(source, "reader-copy.ash")
            .ReuseDecisions.Single(
                candidate => candidate.Decision == ReuseDecisionKind.EntryCopy);

        decision.Mechanism.ShouldBe(ReuseDecisionMechanism.DirectInPlace);
        decision.Outcome.ShouldBe(ReuseDecisionOutcome.Omitted);
        decision.Reason.ShouldBe(ReuseDecisionReason.NoStructuralReuse);
        decision.Candidate.ShouldNotBeNull();
        decision.Candidate.SourceName.ShouldBe("tree");
    }

    [Test]
    public void SpecializationCandidate_OmitsEntryCopyWhenNoCallIsSpecialized()
    {
        // A single-child chain rather than a tree: a reader over a multi-way tree is declined
        // earlier, as a path rebuild, before any call is qualified.
        const string source = """
            type Chain =
                | End
                | Link(Int, Chain)

            let find target =
                (let recursive go chain =
                    match chain with
                        | End -> false
                        | Link(value, next) ->
                            if value == target
                            then true
                            else go(next)
                in go)

            let recursive visit pending seen chain =
                match pending with
                    | [] -> (seen, chain)
                    | key :: rest ->
                        if find(key)(chain)
                        then visit(rest)(key :: seen)(chain)
                        else visit(rest)(seen)(chain)

            let shared = Link(1)(Link(2)(End))
            let grown = visit([1, 2, 3])([])(shared)
            in (shared, grown)
            """;

        IReadOnlyList<ReuseDecision> decisions =
            LowerProgram(source, "specialization-copy.ash").ReuseDecisions
                .Where(decision => decision.Decision == ReuseDecisionKind.EntryCopy)
                .ToList();

        ReuseDecision visit = EntryCopy(decisions, "visit");
        visit.Mechanism.ShouldBe(ReuseDecisionMechanism.Specialization);
        visit.Outcome.ShouldBe(ReuseDecisionOutcome.Omitted);
        visit.Reason.ShouldBe(ReuseDecisionReason.NoSpecializedCall);
        visit.Candidate.ShouldNotBeNull();
        visit.Candidate.SourceName.ShouldBe("chain");
    }

    // `insert` rebuilds one root-to-leaf path of a two-way tree, so an in-place clone saves a
    // logarithmic rebuild per call while the defensive copy of an unproven accumulator costs the
    // whole tree on every entry of the loop; the copy is declined and the plain call shares the
    // untouched subtrees. `update` rebuilds the whole tree, where the copy is paid back by the
    // first in-place pass, so that loop keeps it.
    private const string PathRebuildSource = """
        type Tree =
            | Leaf
            | Node(Tree, Int, Tree)

        let insert key =
            (let recursive go tree =
                match tree with
                    | Leaf -> Node(Leaf)(key)(Leaf)
                    | Node(left, value, right) ->
                        if key < value
                        then Node(go(left))(value)(right)
                        else Node(left)(value)(go(right))
            in go)

        let update amount =
            (let recursive go tree =
                match tree with
                    | Leaf -> Leaf
                    | Node(left, value, right) ->
                        Node(go(left))(value + amount)(go(right))
            in go)

        let recursive fill pending tree =
            match pending with
                | [] -> tree
                | key :: rest -> fill(rest)(insert(key)(tree))

        let recursive bump count tree =
            if count <= 0
            then tree
            else bump(count - 1)(update(1)(tree))

        let shared = Node(Leaf)(1)(Leaf)
        let filled = fill([2, 3])(shared)
        let bumped = bump(2)(shared)
        in (shared, filled, bumped)
        """;

    [Test]
    public void SpecializationCandidate_OmitsEntryCopyWhenTheCloneRebuildsOnlyAPath()
    {
        IReadOnlyList<ReuseDecision> decisions =
            LowerRegionSpecializationProgram(PathRebuildSource, "path-rebuild.ash").ReuseDecisions
                .Where(decision => decision.Decision == ReuseDecisionKind.EntryCopy)
                .ToList();

        ReuseDecision fill = EntryCopy(decisions, "fill");
        fill.Mechanism.ShouldBe(ReuseDecisionMechanism.Specialization);
        fill.Outcome.ShouldBe(ReuseDecisionOutcome.Omitted);
        fill.Reason.ShouldBe(ReuseDecisionReason.PathRebuildNotAmortized);
        fill.Candidate.ShouldNotBeNull();
        fill.Candidate.SourceName.ShouldBe("tree");

        ReuseDecision bump = EntryCopy(decisions, "bump");
        bump.Mechanism.ShouldBe(ReuseDecisionMechanism.Specialization);
        bump.Outcome.ShouldBe(ReuseDecisionOutcome.Retained);
        bump.Reason.ShouldBe(ReuseDecisionReason.OwnershipMoveSafetyRejected);
    }

    [Test]
    public void ReuseTokens_DistinguishRuntimeChecksFromStaticUniqueness()
    {
        const string runtimeSource = """
            type Choice =
                | Left(Int)
                | Right(Int)

            let choice = Left(42)
            match choice with
                | Left(value) -> Right(value + 1)
                | Right(value) -> Left(value - 1)
            """;
        IReadOnlyList<ReuseDecision> runtimeDecisions =
            LowerRegionSpecializationProgram(runtimeSource, "runtime-token.ash").ReuseDecisions
                .Where(decision =>
                    decision.Decision == ReuseDecisionKind.RuntimeUniquenessCheck)
                .ToList();

        runtimeDecisions.Count.ShouldBe(2);
        foreach (ReuseDecision decision in runtimeDecisions)
        {
            decision.Mechanism.ShouldBe(ReuseDecisionMechanism.ReuseToken);
            decision.Outcome.ShouldBe(ReuseDecisionOutcome.Required);
            decision.Reason.ShouldBe(
                ReuseDecisionReason.RuntimeManagedReuseCandidate);
            decision.Candidate.ShouldNotBeNull();
            decision.Candidate.Kind.ShouldBe(ReuseCandidateKind.Value);
            decision.Candidate.SourceName.ShouldBe("choice");
            decision.Candidate.Temp.ShouldNotBeNull();
            decision.Location.ShouldNotBeNull();
            decision.Location.Value.FilePath.ShouldBe("runtime-token.ash");
        }

        const string staticSource = """
            let recursive bumpAll values =
                match values with
                    | [] -> []
                    | value :: rest -> value + 1 :: bumpAll(rest)

            let recursive repeat turns values =
                if turns <= 0
                then values
                else repeat(turns - 1)(bumpAll(values))

            repeat(3)([1, 2, 3])
            """;
        ReuseDecision staticDecision = LowerRegionSpecializationProgram(
            staticSource,
            "static-token.ash").ReuseDecisions.Single(
                decision =>
                    decision.Decision == ReuseDecisionKind.RuntimeUniquenessCheck);

        staticDecision.Mechanism.ShouldBe(ReuseDecisionMechanism.ReuseToken);
        staticDecision.Outcome.ShouldBe(ReuseDecisionOutcome.Omitted);
        staticDecision.Reason.ShouldBe(
            ReuseDecisionReason.StaticallyUniqueReuseCandidate);
        staticDecision.Candidate.ShouldNotBeNull();
        staticDecision.Candidate.SourceName.ShouldBe("values");
        staticDecision.Location.ShouldNotBeNull();
        staticDecision.Location.Value.FilePath.ShouldBe("static-token.ash");
    }

    [Test]
    public void ReuseTokenLifecycle_CorrelatesProductionWithOneTerminalDisposition()
    {
        const string source = """
            let recursive bumpAll values =
                match values with
                    | [] -> []
                    | value :: rest -> value + 1 :: bumpAll(rest)

            let recursive repeat turns values =
                if turns <= 0
                then values
                else repeat(turns - 1)(bumpAll(values))

            repeat(3)([1, 2, 3])
            """;

        IReadOnlyList<ReuseDecision> decisions =
            LowerRegionSpecializationProgram(source, "token-lifecycle.ash").ReuseDecisions;
        IReadOnlyList<ReuseDecision> productions = decisions
            .Where(decision =>
                decision.Decision == ReuseDecisionKind.TokenProduction)
            .ToList();
        productions.ShouldNotBeEmpty();

        foreach (ReuseDecision production in productions)
        {
            production.Outcome.ShouldBe(ReuseDecisionOutcome.Produced);
            production.Reason.ShouldBe(ReuseDecisionReason.MatchedCellBecameDead);
            production.TokenLifecycle.ShouldNotBeNull();
            ReuseTokenLifecycle productionLifecycle = production.TokenLifecycle;
            productionLifecycle.TokenTemp.ShouldNotBeNull();
            productionLifecycle.SourceValueTemp.ShouldNotBeNull();
            productionLifecycle.FieldCount.ShouldBe(2);
            productionLifecycle.ListCell.ShouldBe(true);
            productionLifecycle.RuntimeManaged.ShouldBe(false);
            production.Location.ShouldNotBeNull();
            production.Location.Value.FilePath.ShouldBe("token-lifecycle.ash");

            IReadOnlyList<ReuseDecision> dispositions = decisions
                .Where(decision =>
                    decision.Decision == ReuseDecisionKind.TokenDisposition
                    && decision.Function == production.Function
                    && decision.TokenLifecycle?.TokenTemp
                        == productionLifecycle.TokenTemp)
                .ToList();
            dispositions.Count.ShouldBe(1);
            dispositions[0].Outcome.ShouldBe(ReuseDecisionOutcome.Consumed);
            dispositions[0].Reason.ShouldBe(
                ReuseDecisionReason.CompatibleTokenConsumed);
            dispositions[0].TokenLifecycle.ShouldNotBeNull();
            ReuseTokenLifecycle dispositionLifecycle =
                dispositions[0].TokenLifecycle!;
            dispositionLifecycle.AllocationTemp.ShouldNotBeNull();
            dispositionLifecycle.TargetConstructor.ShouldBe("::");
        }
    }

    [Test]
    public void RuntimeReuseFallback_CorrelatesNullTokenPathWithConsumption()
    {
        const string source = """
            type Choice =
                | Left(Int)
                | Right(Int)

            let choice = Left(42)
            match choice with
                | Left(value) -> Right(value + 1)
                | Right(value) -> Left(value - 1)
            """;

        IReadOnlyList<ReuseDecision> decisions =
            LowerProgram(source, "runtime-fallback.ash").ReuseDecisions;
        IReadOnlyList<ReuseDecision> consumptions = decisions
            .Where(decision =>
                decision.Decision == ReuseDecisionKind.TokenDisposition
                && decision.Outcome == ReuseDecisionOutcome.Consumed)
            .ToList();
        consumptions.Count.ShouldBe(2);

        foreach (ReuseDecision consumption in consumptions)
        {
            consumption.TokenLifecycle.ShouldNotBeNull();
            ReuseTokenLifecycle consumptionLifecycle =
                consumption.TokenLifecycle;
            consumptionLifecycle.RuntimeManaged.ShouldBe(true);
            ReuseDecision fallback = decisions.Single(decision =>
                decision.Decision == ReuseDecisionKind.FallbackAllocation
                && decision.Outcome == ReuseDecisionOutcome.Available
                && decision.Function == consumption.Function
                && decision.TokenLifecycle?.TokenTemp
                    == consumptionLifecycle.TokenTemp
                && decision.TokenLifecycle?.AllocationTemp
                    == consumptionLifecycle.AllocationTemp);
            fallback.Reason.ShouldBe(
                ReuseDecisionReason.RuntimeUniquenessFallback);
            fallback.TokenLifecycle.ShouldNotBeNull();
            fallback.TokenLifecycle.FallbackKind.ShouldBe(
                ReuseFallbackAllocationKind.RuntimeRc);
        }
    }

    [Test]
    public void ReuseSpecialization_RetainsPersistentToSpaceFallback()
    {
        const string source = """
            type Item =
                | value: Int

            let recursive increment items =
                match items with
                    | [] -> []
                    | Item(value) :: rest ->
                        Item(value = value + 1) :: increment(rest)

            let recursive settle turns items =
                if turns <= 0
                then increment(items)
                else settle(turns - 1)(items)

            settle(2)([Item(value = 1), Item(value = 2)])
            """;

        ReuseDecision fallback = LowerRegionSpecializationProgram(
            source,
            "to-space-fallback.ash").ReuseDecisions.Single(decision =>
                decision.Decision == ReuseDecisionKind.FallbackAllocation
                && decision.TokenLifecycle?.FallbackKind
                    == ReuseFallbackAllocationKind.ToSpace);

        fallback.Outcome.ShouldBe(ReuseDecisionOutcome.Allocated);
        fallback.Reason.ShouldBe(ReuseDecisionReason.NoCompatibleReuseToken);
        fallback.Function.Kind.ShouldBe(IrFunctionOriginKind.ReuseSpecialization);
        fallback.Function.Source.ShouldNotBeNull();
        fallback.Function.Source.SourceName.ShouldBe("increment");
        fallback.TokenLifecycle.ShouldNotBeNull();
        fallback.TokenLifecycle.TargetConstructor.ShouldBe("Item");
        fallback.TokenLifecycle.AllocationTemp.ShouldNotBeNull();
        fallback.Location.ShouldNotBeNull();
        fallback.Location.Value.FilePath.ShouldBe("to-space-fallback.ash");
    }

    [Test]
    public void DirectReader_RetainsFinalReversionToFreshAllocation()
    {
        const string source = """
            type Tree =
                | Leaf
                | Node(Tree, Int, Tree)

            type MaybeInt =
                | None
                | Some(Int)

            let recursive find target tree =
                match tree with
                    | Leaf -> None
                    | Node(left, value, _) ->
                        if value == target
                        then Some(value)
                        else find(target)(left)

            find(2)(Node(Node(Leaf)(1)(Leaf))(2)(Leaf))
            """;

        IReadOnlyList<ReuseDecision> decisions =
            LowerProgram(source, "nullary-reversion.ash").ReuseDecisions;
        IReadOnlyList<ReuseDecision> reverted = decisions
            .Where(decision =>
                decision.Decision == ReuseDecisionKind.TokenDisposition
                && decision.Outcome == ReuseDecisionOutcome.Discarded
                && decision.Reason == ReuseDecisionReason.NoStructuralReuse)
            .ToList();
        reverted.ShouldNotBeEmpty(string.Join(
            "; ",
            decisions.Select(decision =>
                $"{decision.Decision}:{decision.Outcome}:{decision.Reason}:"
                + $"{decision.TokenLifecycle?.FieldCount}:"
                + $"{decision.TokenLifecycle?.TargetConstructor}")));
        foreach (ReuseDecision disposition in reverted)
        {
            disposition.TokenLifecycle.ShouldNotBeNull();
            ReuseDecision fallback = decisions.Single(decision =>
                decision.Decision == ReuseDecisionKind.FallbackAllocation
                && decision.Outcome == ReuseDecisionOutcome.Allocated
                && decision.Reason == ReuseDecisionReason.NoStructuralReuse
                && decision.Function == disposition.Function
                && decision.TokenLifecycle?.TokenTemp
                    == disposition.TokenLifecycle.TokenTemp
                && decision.TokenLifecycle?.AllocationTemp
                    == disposition.TokenLifecycle.AllocationTemp);
            fallback.TokenLifecycle.ShouldNotBeNull();
            fallback.TokenLifecycle.FallbackKind.ShouldBe(
                ReuseFallbackAllocationKind.Arena);
            decisions.Any(decision =>
                decision.Decision == ReuseDecisionKind.FallbackAllocation
                && decision.Outcome == ReuseDecisionOutcome.Available
                && decision.Function == disposition.Function
                && decision.TokenLifecycle?.AllocationTemp
                    == disposition.TokenLifecycle.AllocationTemp)
                .ShouldBeFalse();
        }
    }

    [Test]
    public void IncompatibleToken_RetainsFreshFallbackAndDiscard()
    {
        const string source = """
            type Shape =
                | One(Int)
                | Pair(Int, Int)

            let recursive rotate turns shape =
                if turns <= 0
                then shape
                else
                    match shape with
                        | One(value) -> rotate(turns - 1)(Pair(value)(0))
                        | Pair(left, _) -> rotate(turns - 1)(One(left))

            rotate(4)(One(1))
            """;

        IReadOnlyList<ReuseDecision> decisions =
            LowerProgram(source, "fallback-allocation.ash").ReuseDecisions;
        IReadOnlyList<ReuseDecision> fallbacks = decisions
            .Where(decision =>
                decision.Decision == ReuseDecisionKind.FallbackAllocation
                && decision.Outcome == ReuseDecisionOutcome.Allocated
                && decision.Reason
                    == ReuseDecisionReason.NoCompatibleReuseToken)
            .ToList();
        fallbacks.Count.ShouldBe(2);
        foreach (ReuseDecision fallback in fallbacks)
        {
            fallback.TokenLifecycle.ShouldNotBeNull();
            fallback.TokenLifecycle.TokenTemp.ShouldBeNull();
            fallback.TokenLifecycle.AllocationTemp.ShouldNotBeNull();
            fallback.TokenLifecycle.FallbackKind.ShouldBe(
                ReuseFallbackAllocationKind.Arena);
            fallback.Location.ShouldNotBeNull();
            fallback.Location.Value.FilePath.ShouldBe("fallback-allocation.ash");
        }

        decisions.Count(decision =>
            decision.Decision == ReuseDecisionKind.TokenDisposition
            && decision.Outcome == ReuseDecisionOutcome.Discarded
            && decision.Reason
                == ReuseDecisionReason.UnconsumedArenaTokenDiscarded)
            .ShouldBe(2);
    }

    [Test]
    public void RejectedSpecializationCandidates_RetainConcreteCallSiteReasons()
    {
        IReadOnlyList<ReuseDecision> rejections =
            LowerRegionSpecializationProgram(
                CandidateRejectionSource,
                "specialization-candidates.ash").ReuseDecisions
                .Where(decision =>
                    decision.Decision
                        == ReuseDecisionKind.SpecializationCandidateQualification)
                .ToList();
        rejections.Count.ShouldBe(
            2,
            string.Join(
                "; ",
                rejections.Select(decision =>
                    $"{decision.TargetFunction}:{decision.Candidate?.SourceName}:{decision.Reason}")));

        ReuseDecision unique = rejections.Single(decision =>
            string.Equals(
                decision.TargetFunction,
                "increment",
                StringComparison.Ordinal));
        unique.Outcome.ShouldBe(ReuseDecisionOutcome.Rejected);
        unique.Reason.ShouldBe(ReuseDecisionReason.AccumulatorNotProvenUnique);
        unique.Candidate.ShouldNotBeNull();
        unique.Candidate.Kind.ShouldBe(ReuseCandidateKind.Value);
        unique.Candidate.SourceName.ShouldBe("shared");
        unique.Candidate.LocalSlot.ShouldNotBeNull();

        ReuseDecision shape = rejections.Single(decision =>
            string.Equals(
                decision.TargetFunction,
                "find",
                StringComparison.Ordinal));
        shape.Reason.ShouldBe(ReuseDecisionReason.ResultDoesNotRebuildAccumulator);
        shape.Candidate.ShouldNotBeNull();
        shape.Candidate.SourceName.ShouldBe("make");
        shape.Candidate.LocalSlot.ShouldBeNull();

        foreach (ReuseDecision decision in new[] { unique, shape })
        {
            decision.Mechanism.ShouldBe(ReuseDecisionMechanism.Specialization);
            decision.Function.Kind.ShouldBe(IrFunctionOriginKind.ProgramEntry);
            decision.Location.ShouldNotBeNull();
            decision.Location.Value.FilePath.ShouldBe(
                "specialization-candidates.ash");
        }
    }

    [Test]
    public void ConstructorLayouts_RetainCompatibleAndFieldCountDecisions()
    {
        const string source = """
            type Shape =
                | Zero
                | One(Int)
                | Other(Int)
                | Pair(Int, Int)

            let recursive rotate turns shape =
                if turns <= 0
                then shape
                else
                    match shape with
                        | Zero -> rotate(turns - 1)(Zero)
                        | One(value) -> rotate(turns - 1)(Other(value))
                        | Other(value) -> rotate(turns - 1)(Pair(value)(0))
                        | Pair(left, _) -> rotate(turns - 1)(One(left))

            rotate(4)(One(1))
            """;

        IReadOnlyList<ReuseDecision> decisions =
            LowerProgram(source, "constructor-layout.ash").ReuseDecisions
                .Where(decision =>
                    decision.Decision
                        == ReuseDecisionKind.ConstructorLayoutCompatibility)
                .ToList();

        decisions.Count.ShouldBe(4);
        decisions.Count(decision =>
            decision.Outcome == ReuseDecisionOutcome.Accepted).ShouldBe(2);
        decisions.Count(decision =>
            decision.Reason
                == ReuseDecisionReason.ConstructorFieldCountMismatch).ShouldBe(2);
        foreach (ReuseDecision decision in decisions)
        {
            decision.Candidate.ShouldNotBeNull();
            decision.Candidate.Kind.ShouldBe(ReuseCandidateKind.Token);
            decision.Candidate.SourceName.ShouldBe("shape");
            decision.Candidate.Temp.ShouldNotBeNull();
            decision.Layout.ShouldNotBeNull();
            decision.Layout.TargetConstructor.ShouldNotBeNullOrWhiteSpace();
            decision.Location.ShouldNotBeNull();
            decision.Location.Value.FilePath.ShouldBe("constructor-layout.ash");
        }

        ReuseDecision compatible = decisions.Single(decision =>
            string.Equals(
                decision.Layout?.TargetConstructor,
                "Other",
                StringComparison.Ordinal));
        compatible.Reason.ShouldBe(
            ReuseDecisionReason.CompatibleConstructorLayout);
        compatible.Layout.ShouldNotBeNull();
        compatible.Layout.ProducedFieldCount.ShouldBe(1);
        compatible.Layout.RequestedFieldCount.ShouldBe(1);
    }

    [Test]
    public void ConstructorLayouts_RetainCellKindMismatch()
    {
        const string cellKindSource = """
            type Pair =
                | Pair(Int, Int)

            type Item =
                | value: Int

            let recursive pairAll values =
                match values with
                    | [] -> []
                    | Item(value) :: rest ->
                        Pair(value)(value) :: pairAll(rest)

            let recursive settle turns values =
                if turns <= 0
                then pairAll(values)
                else settle(turns - 1)(values)

            settle(2)([Item(value = 1), Item(value = 2)])
            """;
        IReadOnlyList<ReuseDecision> cellKindDecisions =
            LowerRegionSpecializationProgram(cellKindSource, "cell-kind-layout.ash").ReuseDecisions;
        ReuseDecision cellKind = LayoutDecision(
            cellKindDecisions,
            ReuseDecisionReason.ConstructorCellKindMismatch);
        cellKind.Layout.ShouldNotBeNull();
        cellKind.Layout.ProducedFieldCount.ShouldBe(2);
        cellKind.Layout.RequestedFieldCount.ShouldBe(2);
        cellKind.Layout.ProducedListCell.ShouldBeTrue();
        cellKind.Layout.RequestedListCell.ShouldBeFalse();
    }

    [Test]
    public void ConstructorLayouts_RetainRuntimeRegimeMismatch()
    {
        const string runtimeSource = """
            type Choice =
                | Left(Int, Int)
                | Right(Int, Int)

            type Callback =
                | Callback(Int -> Int, Int)
                | NoCallback

            let choice = Left(1)(2)
            match choice with
                | Left(left, right) ->
                    let callback =
                        Callback(given value -> value + left)(right)
                    in Right(left)(right)
                | Right(left, right) ->
                    let callback =
                        Callback(given value -> value + left)(right)
                    in Left(left)(right)
            """;
        IReadOnlyList<ReuseDecision> runtimeDecisions = LowerProgram(
            runtimeSource,
            "runtime-layout.ash").ReuseDecisions.Where(decision =>
                decision.Reason
                    == ReuseDecisionReason.RuntimeManagedTokenNotAllowed)
                .ToList();
        runtimeDecisions.Count.ShouldBe(2);
        foreach (ReuseDecision runtime in runtimeDecisions)
        {
            runtime.Outcome.ShouldBe(ReuseDecisionOutcome.Rejected);
            runtime.Layout.ShouldNotBeNull();
            runtime.Layout.RuntimeManagedToken.ShouldBeTrue();
            runtime.Layout.RuntimeManagedAllowed.ShouldBeFalse();
            runtime.Layout.TargetConstructor.ShouldBe("Callback");
        }
    }

    private static ReuseDecision EntryCopy(
        IReadOnlyList<ReuseDecision> decisions,
        string sourceFunction)
    {
        return decisions.Single(decision =>
            string.Equals(
                decision.Function.Source?.SourceName,
                sourceFunction,
                StringComparison.Ordinal));
    }

    private static ReuseDecision LayoutDecision(
        IReadOnlyList<ReuseDecision> decisions,
        ReuseDecisionReason reason)
    {
        IReadOnlyList<ReuseDecision> matches = decisions
            .Where(decision =>
                decision.Decision
                    == ReuseDecisionKind.ConstructorLayoutCompatibility
                && decision.Reason == reason)
            .ToList();
        matches.Count.ShouldBe(
            1,
            string.Join(
                "; ",
                decisions
                    .Select(decision =>
                        $"{decision.Decision}:{decision.Reason}:"
                        + $"{decision.Layout?.TargetConstructor}:"
                        + $"{decision.Layout?.ProducedFieldCount}->"
                        + $"{decision.Layout?.RequestedFieldCount}:"
                        + $"{decision.Layout?.ProducedListCell}->"
                        + $"{decision.Layout?.RequestedListCell}")));
        return matches[0];
    }

    // A hand-written recursive tree/map type never itself reaches the to-space specialization path
    // this fix guards (IsReusableSpecializationAccumulatorType declines it earlier, at
    // TrySynthesizeAdtCopier, regardless of its field types) — only a generic stdlib container whose
    // own module is registered for reuse specialization (Ashes.Collection.HashMap's MapTree(K, V))
    // does. That container's own module source, and the Eq/Hash trait dictionaries its generic key
    // comparisons need, only exist once the program is compiled through real project stitching — a
    // bare `new Lowering(diagnostics)` (see LowerProgram below) has neither, so this test compiles
    // through the same standalone-project layout `ashes run`/`ashes test` use instead.
    [Test]
    public void ToSpaceSpecialization_DeclinesAMapAccumulatorOfAGenericVariantLoop()
    {
        const string source = """
            import Ashes.Collection.HashMap
            import Ashes.Text

            type Item =
                | values: List(Int)

            let recursive fillRecords count grouped =
                if count <= 0
                then grouped
                else fillRecords(count - 1)(Ashes.Collection.HashMap.set(Ashes.Text.fromInt(count))(Item(values = [count]))(grouped))

            let recursive fillInts count grouped =
                if count <= 0
                then grouped
                else fillInts(count - 1)(Ashes.Collection.HashMap.set(Ashes.Text.fromInt(count))(count)(grouped))

            let records = fillRecords(3)(Ashes.Collection.HashMap.empty)
            let ints = fillInts(3)(Ashes.Collection.HashMap.empty)
            in (records, ints)
            """;

        Lowering lowering = LowerStitchedProgram(source, "reuse-persistence.ash", new LoweringConfiguration(EnableCountedReuseSpecialization: false));

        // The map is a changing generic variant loop parameter: its slot is runtime managed, and an
        // insert rebuilds only a path of the map, which an unproven accumulator's entry copy does not
        // pay for. Neither loop admits `grouped` as a specialization accumulator, so neither call is
        // specialized and the to-space layout gate is never reached: a record holding a List(Int)
        // is never copied into the to-space.
        foreach (string function in new[] { "fillRecords", "fillInts" })
        {
            ReuseDecision rejection = lowering.ReuseDecisions.Single(decision =>
                decision.Decision == ReuseDecisionKind.SpecializationCandidateQualification
                && decision.Function.Source != null
                && string.Equals(decision.Function.Source.SourceName, function, StringComparison.Ordinal));
            rejection.Outcome.ShouldBe(ReuseDecisionOutcome.Rejected);
            rejection.Reason.ShouldBe(ReuseDecisionReason.AccumulatorNotProvenUnique);
            rejection.Candidate.ShouldNotBeNull();
            rejection.Candidate.SourceName.ShouldBe("grouped");
        }

        lowering.ReuseDecisions.ShouldNotContain(decision =>
            decision.Decision == ReuseDecisionKind.SpecializationCandidateQualification
            && decision.Outcome == ReuseDecisionOutcome.Accepted);
    }

    [Test]
    public void ToSpaceSpecialization_AcceptsAMapAccumulatorWhoseRecordValueIsToSpaceCopySafe()
    {
        const string source = """
            import Ashes.Collection.HashMap
            import Ashes.Text

            type Item =
                | text: Str
                | position: Int

            let recursive fillRecords count grouped =
                if count <= 0
                then grouped
                else
                    fillRecords(count - 1)(
                        Ashes.Collection.HashMap.set(Ashes.Text.fromInt(count))(Item(text = "item", position = count))(grouped)
                    )

            let records = fillRecords(3)(Ashes.Collection.HashMap.empty)
            in records
            """;

        Lowering lowering = LowerStitchedProgram(source, "reuse-persistence-accepted.ash");

        lowering.ReuseDecisions.ShouldNotContain(decision =>
            decision.Decision == ReuseDecisionKind.SpecializationCandidateQualification
            && decision.Reason == ReuseDecisionReason.AccumulatorLayoutNotPersistent
            && decision.Function.Source != null
            && string.Equals(decision.Function.Source.SourceName, "fillRecords", StringComparison.Ordinal),
            "a record built only from Str/Int fields is to-space-copy-safe and must qualify for specialization");
    }

    private static Lowering LowerStitchedProgram(string source, string fileName, LoweringConfiguration? configuration = null)
    {
        string tempDir = Directory.CreateTempSubdirectory("ashes-reuse-decision-tests-").FullName;
        string filePath = Path.Combine(tempDir, fileName);
        File.WriteAllText(filePath, source);

        AshesProject project = new(
            ProjectFilePath: filePath,
            ProjectDirectory: tempDir,
            EntryPath: filePath,
            EntryModuleName: Path.GetFileNameWithoutExtension(fileName),
            Name: null,
            SourceRoots: [tempDir],
            Include: [],
            OutDir: Path.GetTempPath(),
            Target: "linux-x64");
        ProjectCompilationPlan plan = ProjectSupport.BuildCompilationPlan(project);
        CombinedCompilationLayout layout = ProjectSupport.BuildCompilationLayout(plan);

        Diagnostics diagnostics = new();
        Program program = new Parser(layout.Source, diagnostics).ParseProgram();
        diagnostics.ThrowIfAny();
        Lowering lowering = new(
            diagnostics,
            plan.ImportedStdModules,
            plan.MergedAliases.Count == 0 ? null : plan.MergedAliases,
            layout.ConstructorModules,
            configuration);
        lowering.SetSourceContext(layout);
        _ = lowering.Lower(program);
        diagnostics.ThrowIfAny();
        return lowering;
    }

    // The persistent-region specialization the counted one replaces, kept behind its switch.
    private static Lowering LowerRegionSpecializationProgram(string source, string filePath)
        => LowerProgram(source, filePath, new LoweringConfiguration(EnableCountedReuseSpecialization: false));

    private static Lowering LowerProgram(string source, string filePath, LoweringConfiguration? configuration = null)
    {
        Diagnostics diagnostics = new();
        Program program = new Parser(source, diagnostics).ParseProgram();
        diagnostics.ThrowIfAny();
        Lowering lowering = new(diagnostics, configuration: configuration);
        lowering.SetSourceContext(filePath, source);
        _ = lowering.Lower(program);
        diagnostics.ThrowIfAny();
        return lowering;
    }
}
