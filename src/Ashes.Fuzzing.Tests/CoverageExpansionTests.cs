using Ashes.Frontend;
using Ashes.Fuzzing.Combinations;
using Ashes.Fuzzing.Configuration;
using Ashes.Fuzzing.Coverage;
using Ashes.Fuzzing.Execution;
using Ashes.Fuzzing.Generation;
using Ashes.Fuzzing.Oracles;
using Ashes.Semantics;
using Shouldly;

namespace Ashes.Fuzzing.Tests;

public sealed class CoverageExpansionTests
{
    [Test]
    public void GeneratedProgramsInferTheirRequestedTypesAcrossTheFullCatalog()
    {
        var fixture = TestFixture.Create();
        FuzzProfile profile = fixture.Profiles.Get("semantics");
        for (int index = 0; index < 250; index++)
        {
            GeneratedFuzzCase generated = fixture.Generator.Generate(20260808, index, profile, 80);
            Diagnostics diagnostics = new();
            Ashes.Frontend.Program program = new Parser(generated.Source, diagnostics).ParseProgram();
            Lowering lowering = new(diagnostics);
            _ = lowering.Lower(program);

            diagnostics.Errors.ShouldBeEmpty($"case {index}:\n{generated.Source}");
            lowering.LastLoweredType.ShouldNotBeNull();
            lowering.FormatType(lowering.LastLoweredType).ShouldBe(ExpectedType(generated.Type));
        }
    }

    [Test]
    public void ResultErrorMappingRuleProducesTypedSemanticProgramsAcrossTypes()
    {
        var fixture = TestFixture.Create();
        AshesType.Result[] resultTypes =
        [
            new(AshesType.Str, AshesType.Int),
            new(AshesType.Bool, AshesType.Str),
            new(AshesType.Int, new AshesType.Tuple([AshesType.Bool, AshesType.Str])),
        ];

        for (int caseIndex = 0; caseIndex < resultTypes.Length; caseIndex++)
        {
            AshesType.Result resultType = resultTypes[caseIndex];
            FuzzProfile profile = new(
                "test-result-map-error",
                new HashSet<string>(StringComparer.Ordinal) { "result-map-error" },
                new HashSet<string>(StringComparer.Ordinal),
                ["parse", "format", "semantic"],
                [resultType],
                0);
            GeneratedFuzzCase? generated = null;
            for (int attempt = 0; attempt < 50 && generated is null; attempt++)
            {
                GeneratedFuzzCase candidate = fixture.Generator.Generate(6060 + (ulong)caseIndex, attempt, profile, 80);
                if (candidate.Trace.Entries.Contains("rule:result-map-error", StringComparer.Ordinal))
                {
                    generated = candidate;
                }
            }

            generated.ShouldNotBeNull($"Result error mapping was not selected for '{resultType}'.");
            generated.Type.ShouldBe(resultType);
            generated.Features.Contains(GeneratedFeature.ResultErrorMapping).ShouldBeTrue();
            Diagnostics diagnostics = new();
            Ashes.Frontend.Program parsed = new Parser(generated.Source, diagnostics).ParseProgram();
            _ = new Lowering(diagnostics).Lower(parsed);
            diagnostics.Errors.ShouldBeEmpty(generated.Source);
        }
    }

    [Test]
    public void ResultBindingRuleProducesTypedSemanticPrograms()
    {
        var fixture = TestFixture.Create();
        FuzzProfile profile = new(
            "test-result-bind",
            new HashSet<string>(StringComparer.Ordinal) { "result-bind" },
            new HashSet<string>(StringComparer.Ordinal),
            ["parse", "format", "semantic"],
            [new AshesType.Result(AshesType.Str, AshesType.Int)],
            0);

        GeneratedFuzzCase generated = fixture.Generator.Generate(7070, 0, profile, 80);

        generated.Trace.Entries.ShouldContain("rule:result-bind");
        generated.Features.Contains(GeneratedFeature.ResultBinding).ShouldBeTrue();
        Diagnostics diagnostics = new();
        Ashes.Frontend.Program parsed = new Parser(generated.Source, diagnostics).ParseProgram();
        _ = new Lowering(diagnostics).Lower(parsed);
        diagnostics.Errors.ShouldBeEmpty(generated.Source);
    }

    [Test]
    public void EveryCombinationTemplateIsGeneratedAndSemanticallyValid()
    {
        var fixture = TestFixture.Create();
        AshesType[] candidateTypes = StableTypes();
        int templateIndex = 0;
        foreach (ICombinationTemplate template in fixture.Combinations.Templates.OrderBy(template => template.Id, StringComparer.Ordinal))
        {
            GenerationContext templateContext = TestFixture.ContextFor(template);
            AshesType compatibleType = candidateTypes.First(type => template.CanApply(type, templateContext, GenerationBudget.Create(120)));
            FuzzProfile profile = new(
                "test-" + template.Id,
                fixture.Rules.Rules.Select(rule => rule.Id).ToHashSet(StringComparer.Ordinal),
                new HashSet<string>(StringComparer.Ordinal) { template.Id },
                ["parse", "semantic"],
                [compatibleType],
                // A declaring template applies only where a case forces it and adds its declarations.
                template is IDeclaringCombinationTemplate ? 1 : 0,
                ContextFlags: GenerationFlags.RecursionAllowed | GenerationFlags.SuspensionAllowed | GenerationFlags.ResourcesAllowed,
                ResourceTypes: GenerationContext.Empty.ResourceTypes,
                GenerateTraits: template.Id.StartsWith("trait.", StringComparison.Ordinal));
            GeneratedFuzzCase? exercised = null;
            for (int caseIndex = 0; caseIndex < 50 && exercised is null; caseIndex++)
            {
                GeneratedFuzzCase candidate = fixture.Generator.Generate((ulong)(9000 + templateIndex), caseIndex, profile, 120);
                if (candidate.Trace.Entries.Contains("combination:" + template.Id, StringComparer.Ordinal))
                {
                    exercised = candidate;
                }
            }

            exercised.ShouldNotBeNull($"Template '{template.Id}' was not selected.");
            string source = exercised.SourceWithImports;
            FuzzSemanticCompilation compilation = FuzzSemanticCompiler.Lower(source);
            compilation.Diagnostics.Errors.ShouldBeEmpty($"Template '{template.Id}':\n{source}");
            foreach (GeneratedFeature feature in template.AdvertisedFeatures)
            {
                exercised.Features.Contains(feature).ShouldBeTrue($"Template '{template.Id}' omitted '{feature}'.");
            }
            templateIndex++;
        }
    }

    [Test]
    public void PreferredCombinationRotationExercisesEveryStableTemplateInOneCycle()
    {
        var fixture = TestFixture.Create();
        FuzzProfile profile = fixture.Profiles.Get("combinations");
        string[] enabled = profile.EnabledCombinations.Order(StringComparer.Ordinal).ToArray();

        for (int caseIndex = 0; caseIndex < enabled.Length; caseIndex++)
        {
            GeneratedFuzzCase generated = fixture.Generator.Generate(424242, caseIndex, profile, 120);

            generated.Trace.Entries.ShouldContain(
                "combination:" + enabled[caseIndex],
                $"case {caseIndex} did not exercise preferred template '{enabled[caseIndex]}'.");
        }
    }

    [Test]
    public void NativeProfilesOnlyScheduleCombinationsWithObservableResultTypes()
    {
        var fixture = TestFixture.Create();
        foreach (string profileId in new[] { "compile", "differential", "memory-growth", "cross-target" })
        {
            FuzzProfile profile = fixture.Profiles.Get(profileId);
            string[] enabled = fixture.Generator.RotationOrder(profile);
            for (int caseIndex = 0; caseIndex < enabled.Length; caseIndex++)
            {
                ICombinationTemplate template = fixture.Combinations.Get(enabled[caseIndex]);
                profile.Types.Any(type => template.CanApply(
                    type,
                    TestFixture.ContextFor(template),
                    GenerationBudget.Create(120))).ShouldBeTrue();

                GeneratedFuzzCase generated = fixture.Generator.Generate(910000, caseIndex, profile, 120);
                generated.Trace.Entries.ShouldContain("combination:" + enabled[caseIndex]);
            }
        }
    }

    [Test]
    public void EveryProfileGeneratesAFullRotationAtItsOwnNodeBudget()
    {
        var fixture = TestFixture.Create();
        foreach (FuzzProfile profile in fixture.Profiles.Profiles)
        {
            int maximumNodes = profile.EffectiveDefaults.MaximumNodes;
            int rotation = Math.Max(profile.EnabledCombinations.Count, profile.EnabledRules.Count);
            for (int caseIndex = 0; caseIndex < rotation; caseIndex++)
            {
                GeneratedFuzzCase generated = fixture.Generator.Generate(5150, caseIndex, profile, maximumNodes);

                generated.Source.ShouldNotBeNullOrWhiteSpace(
                    $"profile '{profile.Id}' case {caseIndex} generated no source at {maximumNodes} nodes.");
                generated.Trace.Entries.ShouldNotBeEmpty(
                    $"profile '{profile.Id}' case {caseIndex} generated no trace at {maximumNodes} nodes.");
            }
        }
    }

    [Test]
    public void AllProfileCoversEveryStableProfileWithBoundedNativeWork()
    {
        var fixture = TestFixture.Create();
        FuzzProfile all = fixture.Profiles.Get("all");
        FuzzCampaign campaign = new(fixture.Generator, fixture.Profiles, FuzzOracleRegistry.CreateDefault());
        FuzzProfile[] cycle = Enumerable.Range(0, 50)
            .Select(caseIndex => campaign.ResolveProfile(all, caseIndex))
            .ToArray();
        string[] expected =
        [
            "async",
            "capabilities",
            "combinations",
            "compile",
            "cross-target",
            "differential",
            "invalid-semantics",
            "invalid-source",
            "memory-growth",
            "perceus",
            "resources",
            "semantics",
            "syntax",
            "traits",
            "traits-differential",
        ];

        cycle.Select(profile => profile.Id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .ShouldBe(expected);
        cycle.Count(profile => profile.Native).ShouldBe(5);
        all.EnabledCombinations.ShouldContain("resource.deterministic-file-handle");
        all.EnabledCombinations.ShouldContain("resource.directory-operations");
        all.EnabledCombinations.ShouldContain("process.stderr-exit");
        all.EffectiveResourceTypes.ShouldBe([AshesType.FileHandle]);
        campaign.ResolveProfile(all, 50).Id.ShouldBe(campaign.ResolveProfile(all, 0).Id);
    }

    [Test]
    public void MemoryGrowthProfileExcludesConcurrentSuspensionShapes()
    {
        var fixture = TestFixture.Create();
        FuzzProfile memoryGrowth = fixture.Profiles.Get("memory-growth");

        memoryGrowth.ContextFlags.ShouldBe(GenerationFlags.RecursionAllowed);
        memoryGrowth.EnabledCombinations.ShouldAllBe(id =>
            !id.StartsWith("async.", StringComparison.Ordinal));
    }

    [Test]
    public void ReuseDisabledLoweringRemovesAllocReusingButKeepsProgramValid()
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
        IrProgram normal = Lower(source, LoweringConfiguration.Default);
        IrProgram disabled = Lower(source, new LoweringConfiguration(EnableReuse: false));

        AllInstructions(normal).Any(instruction => instruction is IrInst.AllocReusing).ShouldBeTrue();
        AllInstructions(disabled).Any(instruction => instruction is IrInst.AllocReusing).ShouldBeFalse();
        new IrInvariantVerifier().Verify(disabled).ShouldBeEmpty();
    }

    [Test]
    public void IrVerifierRejectsMissingLabelsInvalidTempsAndUnknownReuseTokens()
    {
        IrFunction entry = new(
            "_start_main",
            [new IrInst.LoadConstInt(0, 1), new IrInst.JumpIfFalse(4, "missing"), new IrInst.AllocReusing(0, 0, 1, 3), new IrInst.Return(0)],
            LocalCount: 0,
            TempCount: 1,
            HasEnvAndArgParams: false);
        IrProgram program = new(entry, [], [], false, false, false, false, false, false);

        IReadOnlyList<string> errors = new IrInvariantVerifier().Verify(program);

        errors.Count.ShouldBeGreaterThanOrEqualTo(3);
        errors.ShouldContain(error => error.Contains("invalid CondTemp", StringComparison.Ordinal));
        errors.ShouldContain(error => error.Contains("missing label", StringComparison.Ordinal));
        errors.ShouldContain(error => error.Contains("unknown reuse token", StringComparison.Ordinal));
    }

    [Test]
    public void IrVerifierRejectsInRangeTempsThatAreNotDefinedOnTheUsePath()
    {
        IrFunction entry = new(
            "_start_main",
            [new IrInst.LoadConstInt(0, 1), new IrInst.AddInt(1, 0, 2), new IrInst.Return(1)],
            LocalCount: 0,
            TempCount: 3,
            HasEnvAndArgParams: false);
        IrProgram program = new(entry, [], [], false, false, false, false, false, false);

        IReadOnlyList<string> errors = new IrInvariantVerifier().Verify(program);

        errors.ShouldContain(error => error.Contains("uses undefined temp %2", StringComparison.Ordinal));
    }

    [Test]
    public void IrVerifierRejectsUseAfterOwnershipConsumption()
    {
        IrFunction entry = new(
            "_start_main",
            [
                new IrInst.LoadConstStr(0, "owned"),
                new IrInst.RcDrop(0, "Str", RuntimeManaged: true),
                new IrInst.LoadConstStr(1, "suffix"),
                new IrInst.ConcatStr(2, 0, 1),
                new IrInst.Return(2),
            ],
            LocalCount: 0,
            TempCount: 3,
            HasEnvAndArgParams: false);
        IrProgram program = new(entry, [], [], false, false, false, false, false, false);

        IReadOnlyList<string> errors = new IrInvariantVerifier().Verify(program);

        errors.ShouldContain(error => error.Contains("uses consumed temp %0", StringComparison.Ordinal));
    }

    [Test]
    public void IrVerifierAcceptsReuseTokenConsumedOnceInEachBranch()
    {
        IrFunction entry = new(
            "_start_main",
            [
                new IrInst.LoadConstInt(0, 0),
                new IrInst.DropReuse(1, 0, 0),
                new IrInst.LoadConstBool(2, true),
                new IrInst.JumpIfFalse(2, "other"),
                new IrInst.AllocReusing(3, 0, 0, 1),
                new IrInst.Return(3),
                new IrInst.Label("other"),
                new IrInst.AllocReusing(4, 1, 0, 1),
                new IrInst.Return(4),
            ],
            LocalCount: 0,
            TempCount: 5,
            HasEnvAndArgParams: false);
        IrProgram program = new(entry, [], [], false, false, false, false, false, false);

        new IrInvariantVerifier().Verify(program).ShouldBeEmpty();
    }

    [Test]
    public void IrVerifierRejectsReuseTokenConsumedTwiceOnOnePath()
    {
        IrFunction entry = new(
            "_start_main",
            [
                new IrInst.LoadConstInt(0, 0),
                new IrInst.DropReuse(1, 0, 0),
                new IrInst.AllocReusing(2, 0, 0, 1),
                new IrInst.AllocReusing(3, 1, 0, 1),
                new IrInst.Return(3),
            ],
            LocalCount: 0,
            TempCount: 4,
            HasEnvAndArgParams: false);
        IrProgram program = new(entry, [], [], false, false, false, false, false, false);

        IReadOnlyList<string> errors = new IrInvariantVerifier().Verify(program);

        errors.ShouldContain(error => error.Contains("consumes reuse token %1 a second time on one path", StringComparison.Ordinal));
    }

    [Test]
    public void IrVerifierAcceptsLoopThreadingAPersistentMap()
    {
        const string trieLoop = """
            type Trie =
                | Empty
                | Leaf(Int, Str, Int, Trie)
                | Node(Int, Trie, Trie)
            let upsert key name =
                (let recursive go trie =
                    match trie with
                        | Empty -> Leaf(key)(name)(1)(Empty)
                        | Leaf(found, label, count, next) -> if found == key then Leaf(found)(label)(count + 1)(next) else Leaf(found)(label)(count)(go(next))
                        | Node(split, left, right) -> if key < split then Node(split)(go(left))(right) else Node(split)(left)(go(right))
                in go)
            let recursive total trie =
                match trie with
                    | Empty -> 0
                    | Leaf(_key, _label, count, next) -> count + total(next)
                    | Node(_split, left, right) -> total(left) + total(right)
            let recursive fill n trie = if n == 0 then trie else fill(n - 1)(upsert(n % 4)(Ashes.Text.fromInt(n))(trie))
            Ashes.IO.print(Ashes.Text.fromInt(total(fill(8)(Node(2)(Empty)(Empty)))))
            """;
        const string libraryMapLoop = """
            import Ashes.Collection.Map
            let recursive fill (n: Int) (m: MapTree(Str, Bool)) = if n == 0 then m else fill(n - 1)(Ashes.Collection.Map.setStr(Ashes.Text.fromInt(n))(true)(m))
            Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.Map.size(fill(3)(Ashes.Collection.Map.empty))))
            """;
        FuzzSemanticCompilation trieCompilation = FuzzSemanticCompiler.Lower(trieLoop);
        trieCompilation.Diagnostics.ThrowIfAny();
        FuzzSemanticCompilation libraryMapCompilation = FuzzSemanticCompiler.Lower(libraryMapLoop);
        libraryMapCompilation.Diagnostics.ThrowIfAny();

        // Temps are numbered per function, so a token shared by several branches is looked for inside
        // one function. The trie's insert reuses each matched node in place, once in each branch; the
        // library map's insert uses a key twice in an arm and a value in some branches only, so it
        // builds fresh nodes.
        trieCompilation.Ir.Functions.Append(trieCompilation.Ir.EntryFunction)
            .Any(function => function.Instructions
                .OfType<IrInst.AllocReusing>()
                .GroupBy(reuse => reuse.TokenTemp)
                .Any(group => group.Count() > 1))
            .ShouldBeTrue();
        new IrInvariantVerifier().Verify(trieCompilation.Ir).ShouldBeEmpty();
        new IrInvariantVerifier().Verify(libraryMapCompilation.Ir).ShouldBeEmpty();
    }

    [Test]
    public void IrVerifierRejectsReuseTokenLoadedTwiceFromItsLocalAndConsumedTwice()
    {
        IReadOnlyList<string> errors = VerifyCountedTokenProgram(
        [
            new IrInst.LoadLocal(3, 0),
            new IrInst.AllocReusing(4, 0, 1, 3, RuntimeManaged: true),
            new IrInst.LoadLocal(5, 0),
            new IrInst.AllocReusing(6, 0, 1, 5, RuntimeManaged: true),
            new IrInst.Return(6),
        ]);

        errors.ShouldHaveSingleItem().ShouldContain("consumes reuse token %5 a second time on one path");
    }

    [Test]
    public void IrVerifierRejectsReadingAReusedNodeAfterItsTokenIsRewritten()
    {
        IReadOnlyList<string> errors = VerifyCountedTokenProgram(
        [
            new IrInst.LoadLocal(3, 0),
            new IrInst.GetAdtField(4, 0, 0),
            new IrInst.AllocReusing(5, 0, 1, 3, RuntimeManaged: true),
            new IrInst.GetAdtField(6, 0, 0),
            new IrInst.Return(6),
        ]);

        errors.ShouldHaveSingleItem().ShouldContain("'GetAdtField' uses consumed temp %0");
    }

    // The counted reuse specialization's token: a counted node's DropReuse result or an arena node
    // itself, joined in local 0. The node is temp 0.
    private static IReadOnlyList<string> VerifyCountedTokenProgram(IReadOnlyList<IrInst> body)
    {
        IrFunction entry = new(
            "_start_main",
            [
                new IrInst.LoadConstInt(0, 0),
                new IrInst.LoadConstBool(1, true),
                new IrInst.JumpIfFalse(1, "arena"),
                new IrInst.DropReuse(2, 0, 1, RuntimeManaged: true),
                new IrInst.StoreLocal(0, 2),
                new IrInst.Jump("done"),
                new IrInst.Label("arena"),
                new IrInst.StoreLocal(0, 0),
                new IrInst.Label("done"),
                .. body,
            ],
            LocalCount: 1,
            TempCount: 7,
            HasEnvAndArgParams: false);
        return new IrInvariantVerifier().Verify(new IrProgram(entry, [], [], false, false, false, false, false, false));
    }

    [Test]
    public void IrVerifierRejectsInvalidInstructionContracts()
    {
        IrFunction entry = new(
            "_start_main",
            [
                new IrInst.LoadConstStr(0, "missing-string"),
                new IrInst.LoadLocal(1, 2),
                new IrInst.CallExternal(
                    2,
                    "missing_external",
                    null,
                    [0],
                    [new FfiType.Str(), new FfiType.Int()],
                    new FfiType.Int()),
                new IrInst.AllocAdt(3, 0, -1),
                new IrInst.SetAdtField(3, -1, 0),
                new IrInst.Return(2),
            ],
            LocalCount: 1,
            TempCount: 4,
            HasEnvAndArgParams: false);
        IrProgram program = new(
            entry,
            [],
            [new IrStringLiteral("duplicate", "one"), new IrStringLiteral("duplicate", "two")],
            false,
            false,
            false,
            false,
            false,
            false);

        IReadOnlyList<string> errors = new IrInvariantVerifier().Verify(program);

        errors.ShouldContain(error => error.Contains("string literal label", StringComparison.Ordinal));
        errors.ShouldContain(error => error.Contains("missing string literal", StringComparison.Ordinal));
        errors.ShouldContain(error => error.Contains("invalid Slot local slot", StringComparison.Ordinal));
        errors.ShouldContain(error => error.Contains("arguments but 2 parameter types", StringComparison.Ordinal));
        errors.ShouldContain(error => error.Contains("undeclared external symbol", StringComparison.Ordinal));
        errors.ShouldContain(error => error.Contains("negative field count", StringComparison.Ordinal));
        errors.ShouldContain(error => error.Contains("negative ADT field index", StringComparison.Ordinal));
    }

    [Test]
    public void CoverageReportsRulesCombinationsAndFeatureInteractions()
    {
        var fixture = TestFixture.Create();
        FuzzCoverage coverage = new(
            [.. fixture.Rules.Rules.Select(rule => rule.Id), "missing-rule"],
            [.. fixture.Combinations.Templates.Select(template => template.Id), "missing-template"]);
        for (int index = 0; index < 80; index++)
        {
            GeneratedFuzzCase generated = fixture.Generator.Generate(314159, index, fixture.Profiles.Get("combinations"), 80);
            coverage.Record(generated);
            coverage.RecordOracleExecution("parse");
            coverage.RecordOracleExecution("semantic");
            coverage.RecordOracleExecution("ir");
        }

        string summary = coverage.Summary();
        summary.ShouldContain("rules=");
        summary.ShouldContain("combinations=");
        summary.ShouldContain("pairs=");
        summary.ShouldContain("triples=");
        summary.ShouldContain("max-depth=");
        coverage.MaximumCombinationCount.ShouldBeGreaterThan(0);
        coverage.MaximumDepth.ShouldBeGreaterThan(0);
        coverage.CoveredRuleCount.ShouldBeLessThanOrEqualTo(fixture.Rules.Rules.Count);
        coverage.CoveredCombinationCount.ShouldBeLessThanOrEqualTo(fixture.Combinations.Templates.Count);
        coverage.MissingRules.ShouldContain("missing-rule");
        coverage.MissingCombinations.ShouldContain("missing-template");
    }

    [Test]
    public void CoverageCountsEveryOracleExecutionIndependentlyOfCaseCompletion()
    {
        FuzzCoverage coverage = new();

        coverage.RecordOracleExecution("parse");
        coverage.RecordOracleExecution("parse");
        coverage.RecordOracleExecution("semantic");

        coverage.OracleExecutionCount("parse").ShouldBe(2);
        coverage.OracleExecutionCount("semantic").ShouldBe(1);
        coverage.Summary().ShouldContain("oracles=2, oracle-runs=3");
        Should.Throw<ArgumentException>(() => coverage.RecordOracleExecution(""));
    }

    [Test]
    public void AstCoverageMeasuresNodesAndNestingRatherThanTraceLength()
    {
        Expr expression = new Expr.Let(
            "value",
            new Expr.IntLit(1),
            new Expr.If(new Expr.BoolLit(true), new Expr.Var("value"), new Expr.IntLit(0)));
        Ashes.Frontend.Program program = new(Array.Empty<TopLevelItem>(), expression);

        AstCoverageMetrics metrics = AstCoverageMetrics.Measure(program);

        metrics.Nodes.ShouldBe(6);
        metrics.Depth.ShouldBe(3);
    }

    [Test]
    public void InvalidSourceMutationsCoverAllMutationFamiliesDeterministically()
    {
        InvalidSourceMutator mutator = new();
        const string source = "let value = [1, 2, 3] in value";
        var results = new HashSet<string>(StringComparer.Ordinal);
        foreach (InvalidSourceMutation mutation in Enum.GetValues<InvalidSourceMutation>())
        {
            string first = mutator.Mutate(source, 2718, mutation);
            first.ShouldBe(mutator.Mutate(source, 2718, mutation));
            results.Add(first);
        }
        results.Count.ShouldBe(InvalidSourceMutator.MutationCount);
    }

    [Test]
    public void EveryMutationOfSurrogateBearingSourceCanBePersisted()
    {
        InvalidSourceMutator mutator = new();
        // Truncation cuts at an arbitrary index, so over a range of seeds it lands between the halves of
        // this emoji's surrogate pair. The oracle writes the mutation to a file before running the parser
        // worker on it, and a writer that throws on an unpaired half fails the case before the parser is
        // ever reached.
        const string source = """
            // expect: emoji
            match '😀' with
                | '😀' -> Ashes.IO.print("emoji")
                | _ -> Ashes.IO.print("other")
            """;

        foreach (InvalidSourceMutation mutation in Enum.GetValues<InvalidSourceMutation>())
        {
            for (ulong seed = 0; seed < 64; seed++)
            {
                string mutated = mutator.Mutate(source, seed, mutation);
                Should.NotThrow(
                    () => InvalidSourceOracle.MutatedSourceEncoding.GetByteCount(mutated),
                    $"{mutation} at seed {seed} produced text the oracle cannot write");
            }
        }
    }

    [Test]
    public async Task InvalidSourceSeedsRotateBetweenGeneratedAndCheckedInFamilies()
    {
        var fixture = TestFixture.Create();
        GeneratedFuzzCase generated = fixture.Generator.Generate(51, 0, fixture.Profiles.Get("invalid-source"), 80);
        string root = Directory.CreateTempSubdirectory("ashes-fuzz-seeds-").FullName;
        try
        {
            string corpus = Path.Combine(root, "tests", "fuzz", "corpus");
            Directory.CreateDirectory(corpus);
            string checkedIn = Path.Combine(corpus, "regression.ash");
            await File.WriteAllTextAsync(checkedIn, "42");
            string traitSeed = Path.Combine(root, "tests", "trait_generated.ash");
            await File.WriteAllTextAsync(traitSeed, "trait Render(a) = | render : a -> Str");

            GeneratedFuzzCase generatedSeed = InvalidSourceSeedSelector.Select(generated, root, 0);
            GeneratedFuzzCase corpusSeed = InvalidSourceSeedSelector.Select(generated, root, 1);
            GeneratedFuzzCase traitSeedCase = InvalidSourceSeedSelector.Select(generated, root, 2);

            generatedSeed.Source.ShouldBe(generated.Source);
            generatedSeed.Trace.Entries.ShouldContain("invalid-seed:generated");
            corpusSeed.Source.ShouldBe("42");
            corpusSeed.Trace.Entries.ShouldContain(entry => entry.StartsWith("invalid-seed:corpus:", StringComparison.Ordinal));
            traitSeedCase.Source.ShouldStartWith("trait Render");
            traitSeedCase.Trace.Entries.ShouldContain(entry =>
                entry.StartsWith("invalid-seed:trait-tests:", StringComparison.Ordinal));
            InvalidSourceSeedSelector.Select(generated, root, 1).Source.ShouldBe(corpusSeed.Source);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static IrProgram Lower(string source, LoweringConfiguration configuration)
    {
        Diagnostics diagnostics = new();
        Ashes.Frontend.Program program = new Parser(source, diagnostics).ParseProgram();
        IrProgram ir = new Lowering(diagnostics, configuration: configuration).Lower(program);
        diagnostics.Errors.ShouldBeEmpty();
        return ir;
    }

    private static IEnumerable<IrInst> AllInstructions(IrProgram program) =>
        program.Functions.Prepend(program.EntryFunction).SelectMany(function => function.Instructions);

    private static string ExpectedType(AshesType type) => type switch
    {
        AshesType.Primitive primitive => primitive.Name,
        AshesType.UInt unsigned => $"u{unsigned.Bits}",
        AshesType.List list => $"List<{ExpectedType(list.Element)}>",
        AshesType.Tuple tuple => $"({string.Join(", ", tuple.Elements.Select(ExpectedType))})",
        AshesType.Function function => $"{ExpectedType(function.Parameter)} -> {ExpectedType(function.Return)}",
        AshesType.Adt adt => $"{adt.Name}<{string.Join(", ", adt.Arguments.Select(ExpectedType))}>",
        AshesType.Record record => record.Name,
        AshesType.Result result => $"Result<{ExpectedType(result.Error)}, {ExpectedType(result.Value)}>",
        AshesType.Task task => $"Task<{ExpectedType(task.Error)}, {ExpectedType(task.Value)}>",
        _ => throw new InvalidOperationException($"No expected type renderer for '{type}'."),
    };

    private static AshesType[] StableTypes() =>
    [
        AshesType.Int,
        AshesType.Bool,
        AshesType.Str,
        AshesType.Rune,
        AshesType.Float,
        AshesType.BigInt,
        new AshesType.UInt(8),
        new AshesType.List(AshesType.Int),
        new AshesType.List(AshesType.Str),
        new AshesType.Tuple([AshesType.Int, AshesType.Int]),
        new AshesType.Tuple([AshesType.Str, AshesType.Str]),
        new AshesType.Tuple([AshesType.Int, new AshesType.List(AshesType.Int)]),
        new AshesType.Tuple(
        [
            new AshesType.Function(AshesType.Int, AshesType.Str),
            new AshesType.Function(AshesType.Int, AshesType.Str),
        ]),
        new AshesType.Function(AshesType.Int, AshesType.Str),
        new AshesType.Record("FuzzRecord"),
        new AshesType.Result(AshesType.Str, AshesType.Int),
        new AshesType.Adt("FuzzTree", [AshesType.Int]),
        new AshesType.Adt("FuzzMaybe", [AshesType.Str]),
        new AshesType.Task(AshesType.Str, AshesType.Int),
    ];
}
