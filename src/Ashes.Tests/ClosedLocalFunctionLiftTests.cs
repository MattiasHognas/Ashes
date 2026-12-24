using Ashes.Frontend;
using Ashes.Semantics;
using Shouldly;

namespace Ashes.Tests;

/// <summary>
/// Local functions that read nothing of the functions around them are lowered as top-level ones where
/// no hover types are collected, as in a compile.
/// </summary>
public sealed class ClosedLocalFunctionLiftTests
{
    private const string FilePath = "/tmp/closed-local-function.ash";

    [Test]
    public void Function_reading_nothing_around_it_is_made_once_by_the_entry_function()
    {
        IrProgram program = Lower(
            """
            let outer (n: Int) =
                let helper (x: Int) = x * 2 + 1
                in
                    let caller (f: Int -> Int) (y: Int) = f(helper(y)) + helper(n)
                    in caller(helper)(n)

            Ashes.IO.print(outer(3) + outer(4))
            """);

        MakersOf(program, "helper").ShouldAllBe(maker => ReferenceEquals(maker, program.EntryFunction));
    }

    [Test]
    public void Function_reading_a_parameter_or_a_local_value_stays_where_it_is()
    {
        IrProgram program = Lower(
            """
            let outer (n: Int) =
                let size = n + 1
                in
                    let byParameter (x: Int) = x + n
                    in
                        let byLocal (x: Int) = x + size
                        in
                            let apply (f: Int -> Int) (y: Int) = f(y)
                            in apply(byParameter)(n) + apply(byLocal)(n)

            Ashes.IO.print(outer(3) + outer(4))
            """);

        MakersOf(program, "byParameter").ShouldNotContain(program.EntryFunction);
        MakersOf(program, "byLocal").ShouldNotContain(program.EntryFunction);
    }

    [Test]
    public void Function_reading_the_functions_own_name_or_its_groups_stays_where_it_is()
    {
        IrProgram program = Lower(
            """
            let recursive down (n: Int) =
                let step (x: Int) = if x == 0 then 0 else down(x - 1)
                in
                    let apply (f: Int -> Int) (y: Int) = f(y)
                    in apply(step)(n)

            let recursive even (n: Int) =
                let other (x: Int) = odd(x - 1)
                in
                    let apply (f: Int -> Int) (y: Int) = f(y)
                    in if n == 0 then 1 else apply(other)(n)
            and odd (n: Int) = if n == 0 then 0 else even(n - 1)

            Ashes.IO.print(down(3) + even(4))
            """);

        MakersOf(program, "step").ShouldNotContain(program.EntryFunction);
        MakersOf(program, "other").ShouldNotContain(program.EntryFunction);
    }

    [Test]
    public void Functions_of_one_name_keep_that_name_and_their_own_places_in_reports()
    {
        IrProgram program = Lower(
            """
            let first (n: Int) =
                let recursive go (i: Int) (acc: Int) = if i == 0 then acc else go(i - 1)(acc + i)
                in go(n)(0)

            let second (n: Int) =
                let recursive go (i: Int) (acc: Int) = if i == 0 then acc else go(i - 1)(acc * i)
                in go(n)(1)

            Ashes.IO.print(first(3) + second(4))
            """);

        SourceFunctionOrigin[] origins = [.. program.Functions
            .Select(function => function.Origin?.Source)
            .OfType<SourceFunctionOrigin>()
            .Where(source => source.SourceName.StartsWith("go", StringComparison.Ordinal))
            .Distinct()];
        origins.Select(origin => origin.SourceName).ShouldAllBe(name => name == "go");
        origins.Select(origin => origin.DeclarationLocation?.Line).Order().ShouldBe([2, 6]);
    }

    [Test]
    public void Program_with_an_error_reports_what_the_program_as_written_does()
    {
        const string source =
            """
            let outer (n: Int) =
                let helper x = x + 1
                in helper("text")

            Ashes.IO.print(outer(3))
            """;

        DiagnosticEntry[] compiled = Diagnose(source, collectHoverTypes: false);

        compiled.ShouldNotBeEmpty();
        compiled.ShouldBe(Diagnose(source, collectHoverTypes: true));
        compiled.ShouldAllBe(entry => !entry.Message.Contains('$'));
    }

    // The functions that make a closure of the named one.
    private static List<IrFunction> MakersOf(IrProgram program, string sourceName)
    {
        HashSet<string> labels = [.. program.Functions
            .Where(function => function.Origin is { Kind: IrFunctionOriginKind.SourceFunction, Source.SourceName: var name }
                && string.Equals(name, sourceName, StringComparison.Ordinal))
            .Select(function => function.Label)];
        labels.ShouldNotBeEmpty();
        List<IrFunction> makers = [.. program.Functions
            .Append(program.EntryFunction)
            .Where(function => function.Instructions.Exists(instruction => instruction switch
            {
                IrInst.MakeClosure closure => labels.Contains(closure.FuncLabel),
                IrInst.MakeClosureStack closure => labels.Contains(closure.FuncLabel),
                _ => false,
            }))];
        makers.ShouldNotBeEmpty();
        return makers;
    }

    private static DiagnosticEntry[] Diagnose(string source, bool collectHoverTypes)
    {
        Diagnostics diagnostics = new();
        _ = LowerWith(source, diagnostics, collectHoverTypes);
        return [.. diagnostics.StructuredErrors];
    }

    private static IrProgram Lower(string source)
    {
        Diagnostics diagnostics = new();
        IrProgram program = LowerWith(source, diagnostics, collectHoverTypes: false);
        diagnostics.StructuredErrors.ShouldBeEmpty();
        return program;
    }

    private static IrProgram LowerWith(string source, Diagnostics diagnostics, bool collectHoverTypes)
    {
        Ashes.Frontend.Program syntax = new Parser(source, diagnostics).ParseProgram();
        Lowering lowering = new(diagnostics, configuration: new LoweringConfiguration(CollectHoverTypes: collectHoverTypes));
        lowering.SetSourceContext(FilePath, source);
        return lowering.Lower(syntax);
    }
}
