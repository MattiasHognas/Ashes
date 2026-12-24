using System.Globalization;
using System.Text;
using Ashes.Frontend;
using Ashes.Semantics;
using Shouldly;

namespace Ashes.Tests;

// What the ownership rules write into a program must not grow faster than the program: the release
// of a type of many lists is written once, two calls' closure results are compared only where one
// was made from the other, and a function that is only called is lowered once.
public sealed class OwnershipCodeSizeTests
{
    [Test]
    public void Release_of_a_tuple_of_many_lists_is_written_once()
    {
        IrProgram program = Lower("""
            let recursive go (i: Int) (s: (List(Str), List(Str), List(Str), List(Str), List(Str))) =
                if i <= 0
                then s
                else
                    match s with
                        | (a, b, c, d, e) ->
                            if i % 3 == 0
                            then go(i - 1)(("a" :: b, a, d, c, e))
                            else
                                if i % 3 == 1
                                then go(i - 1)((b, a, "c" :: c, d, e))
                                else go(i - 1)((e, a, b, c, "d" :: d))

            let recursive size (xs: List(Str)) =
                match xs with
                    | [] -> 0
                    | _ :: rest -> 1 + size(rest)

            Ashes.IO.print(match go(9)(([], [], [], [], [])) with
                | (a, _, _, _, _) -> Ashes.Text.fromInt(size(a)))
            """);

        program.Functions.Count(function => function.Label.StartsWith("__rcdrop_wide", StringComparison.Ordinal)).ShouldBe(1);
        IEnumerable<IrFunction> written = [program.EntryFunction, .. program.Functions];
        written.Where(function => !function.Label.StartsWith("__rcdrop_wide", StringComparison.Ordinal))
            .Max(function => CountLabels(function, "rcdrop_list_end")).ShouldBeLessThan(5);
    }

    [Test]
    public void Comparisons_of_closure_results_grow_with_the_calls_and_not_with_their_square()
    {
        int four = ComparisonsOf(4);
        int eight = ComparisonsOf(8);

        four.ShouldBeGreaterThan(0);
        eight.ShouldBeLessThanOrEqualTo(four * 5 / 2);
    }

    [Test]
    public void Function_that_is_only_called_has_no_second_lowering()
    {
        IrProgram program = Lower(ClosureLoops(2));

        List<IrFunction> twins = [.. program.Functions.Where(function => function.Label.EndsWith("$arena_twin", StringComparison.Ordinal))];
        twins.ShouldNotBeEmpty();
        twins.Count(function => string.Equals(function.Origin?.Source?.SourceName, "wrapOf", StringComparison.Ordinal)).ShouldBe(0);
    }

    private static int ComparisonsOf(int loops)
        => Lower(ClosureLoops(loops)).Functions.Sum(function => CountLabels(function, "closure_result_slots_distinct"));

    private static int CountLabels(IrFunction function, string prefix)
        => function.Instructions.Count(instruction => instruction is IrInst.Label label && label.Name.StartsWith(prefix, StringComparison.Ordinal));

    // One function with that many loops answering closures, and a loop storing one result of each in
    // a list. The capability keeps the loops local, and the stored thunk their closures in the arena.
    private static string ClosureLoops(int loops)
    {
        StringBuilder source = new();
        source.Append("""
            capability Ask =
                | ask : Int -> Int

            let size xs =
                (let recursive go rest (n: Int) = match rest with | [] -> n | _ :: more -> go(more)(n + 1)
                in go(xs)(0))

            let wrapOf (n: Int) =
                let thunk f x = given (_u) -> f(x)
                in
                let storedThunks = [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]
                in
                let recursive build (i: Int) (acc: List(Int)) = if i <= 0 then acc else build(i - 1)(i :: acc)
                in
                let mk (n: Int) = let xs = build(n)([]) in given (x: Int) -> x + size(xs)
                in
                let both p x = match p with | (f, g) -> f(x) + g(x)
                in
                let pair f g = (f, g)
                in

            """);
        StringBuilder cells = new();
        for (int loop = 0; loop < loops; loop++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    let recursive loop{loop}(i: Int) (f: Int -> Int) = if i <= 0 then f else if i == 100 then mk(i % 7) else let p = pair(f)(mk(1)) in loop{loop}(i - 1)(given (x: Int) -> both(p)(x) - x)\n    in\n");
            cells.Append(CultureInfo.InvariantCulture, $"loop{loop}(100 + i)(mk(i)) :: ");
        }

        source.Append(CultureInfo.InvariantCulture, $"    let recursive kept (i: Int) acc = if i <= 0 then acc else kept(i - 1)({cells}acc)\n    in\n");
        source.Append("""
                let recursive total fs (acc: Int) = match fs with | [] -> acc | f :: rest -> total(rest)(acc + f(1))
                in total(kept(3)([]))(0) + (match storedThunks with | t :: _ -> Ashes.Text.byteLength(t(0)) | [] -> 0)

            Ashes.IO.print(Ashes.Text.fromInt(wrapOf(1)))
            """);
        return source.ToString();
    }

    private static IrProgram Lower(string source)
    {
        var diagnostics = new Diagnostics();
        Program program = new Parser(source, diagnostics).ParseProgram();
        IrProgram lowered = new Lowering(diagnostics).Lower(program);
        diagnostics.ThrowIfAny();
        return lowered;
    }
}
