using System.Diagnostics;
using System.Text.RegularExpressions;
using Ashes.Backend.Backends;
using Ashes.Frontend;
using Ashes.Semantics;
using Shouldly;

namespace Ashes.Tests;

// A non-inlined generic function that stores a type-variable-typed parameter (a user
// `setTree key value tree`, or `HashMap.set`) into an outgoing constructor field used to keep a
// dangling arena pointer once enough unrelated allocation happened afterward: the callee is
// compiled once, generically, with no static layout to normalize an arena-placed argument on
// entry, so the caller must copy it into the persistent to-space/blob region itself before the
// call. Small programs look correct; a churn loop between the inserts and the reads is needed to
// actually observe the corruption, so these tests are slower than typical unit tests.
public sealed class GenericParameterHeapValueUafTests
{
    private const string TreeSetterChurnSource = """
            type Item =
                | text: Str
                | position: Int

            type Tree(v) =
                | Leaf
                | Node(Tree(v), Int, v, Tree(v))

            let recursive setTree key value tree =
                match tree with
                    | Leaf -> Node(Leaf)(key)(value)(Leaf)
                    | Node(left, nodeKey, nodeValue, right) ->
                        if key == nodeKey
                        then Node(left)(nodeKey)(value)(right)
                        else
                            if key <= nodeKey
                            then Node(setTree(key)(value)(left))(nodeKey)(nodeValue)(right)
                            else Node(left)(nodeKey)(nodeValue)(setTree(key)(value)(right))

            let recursive getTree key tree =
                match tree with
                    | Leaf -> None
                    | Node(left, nodeKey, nodeValue, right) ->
                        if key == nodeKey
                        then Some(nodeValue)
                        else
                            if key <= nodeKey
                            then getTree(key)(left)
                            else getTree(key)(right)

            let recursive build count acc =
                if count == 0
                then acc
                else build(count - 1)(Item(text = "item " + Ashes.Text.fromInt(count), position = count) :: acc)

            let recursive group items grouped =
                match items with
                    | [] -> grouped
                    | item :: rest ->
                        let key =
                            match item with
                                | Item { position = position } -> position
                        in
                            let text =
                                match item with
                                    | Item { text = text } -> text
                            in group(rest)(setTree(key)([text])(grouped))

            let recursive show keys grouped =
                match keys with
                    | [] -> Unit
                    | key :: rest ->
                        match getTree(key)(grouped) with
                            | Some(text :: _) ->
                                let _ = Ashes.IO.print(Ashes.Text.fromInt(key) + " -> " + text)
                                in show(rest)(grouped)
                            | _ ->
                                let _ = Ashes.IO.print(Ashes.Text.fromInt(key) + " missing")
                                in show(rest)(grouped)

            let recursive churn count acc =
                if count == 0
                then acc
                else churn(count - 1)(("churn " + Ashes.Text.fromInt(count)) :: acc)

            let recursive length items count =
                match items with
                    | [] -> count
                    | _ :: rest -> length(rest)(count + 1)

            let grouped = group(build(3)([]))(Leaf)

            let noise = churn(5000)([])

            let _ = Ashes.IO.print("noise " + Ashes.Text.fromInt(length(noise)(0)))

            show([1, 2, 3])(grouped)
            """;

    [Test]
    public async Task Generic_tree_setter_storing_a_list_value_survives_unrelated_allocation_churn()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        string stdout = await CompileRunCaptureProgramAsync(TreeSetterChurnSource).ConfigureAwait(false);

        stdout.ShouldBe("""
            noise 5000
            1 -> item 1
            2 -> item 2
            3 -> item 3

            """.ReplaceLineEndings("\n"));
    }

    [Test]
    public async Task Generic_tree_setter_storing_a_bare_str_value_survives_unrelated_allocation_churn()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        string stdout = await CompileRunCaptureProgramAsync(TreeSetterStrChurnSource).ConfigureAwait(false);

        stdout.ShouldBe("""
            noise 5000
            1 -> item 1
            2 -> item 2
            3 -> item 3

            """.ReplaceLineEndings("\n"));
    }

    private const string TreeSetterStrChurnSource = """
            type Item =
                | text: Str
                | position: Int

            type Tree(v) =
                | Leaf
                | Node(Tree(v), Int, v, Tree(v))

            let recursive setTree key value tree =
                match tree with
                    | Leaf -> Node(Leaf)(key)(value)(Leaf)
                    | Node(left, nodeKey, nodeValue, right) ->
                        if key == nodeKey
                        then Node(left)(nodeKey)(value)(right)
                        else
                            if key <= nodeKey
                            then Node(setTree(key)(value)(left))(nodeKey)(nodeValue)(right)
                            else Node(left)(nodeKey)(nodeValue)(setTree(key)(value)(right))

            let recursive getTree key tree =
                match tree with
                    | Leaf -> None
                    | Node(left, nodeKey, nodeValue, right) ->
                        if key == nodeKey
                        then Some(nodeValue)
                        else
                            if key <= nodeKey
                            then getTree(key)(left)
                            else getTree(key)(right)

            let recursive build count acc =
                if count == 0
                then acc
                else build(count - 1)(Item(text = "item " + Ashes.Text.fromInt(count), position = count) :: acc)

            let recursive group items grouped =
                match items with
                    | [] -> grouped
                    | item :: rest ->
                        let key =
                            match item with
                                | Item { position = position } -> position
                        in
                            let text =
                                match item with
                                    | Item { text = text } -> text
                            in group(rest)(setTree(key)(text)(grouped))

            let recursive show keys grouped =
                match keys with
                    | [] -> Unit
                    | key :: rest ->
                        match getTree(key)(grouped) with
                            | Some(text) ->
                                let _ = Ashes.IO.print(Ashes.Text.fromInt(key) + " -> " + text)
                                in show(rest)(grouped)
                            | _ ->
                                let _ = Ashes.IO.print(Ashes.Text.fromInt(key) + " missing")
                                in show(rest)(grouped)

            let recursive length items count =
                match items with
                    | [] -> count
                    | _ :: rest -> length(rest)(count + 1)

            let recursive churn count acc =
                if count == 0
                then acc
                else churn(count - 1)(("churn " + Ashes.Text.fromInt(count)) :: acc)

            let grouped = group(build(3)([]))(Leaf)

            let noise = churn(5000)([])

            let _ = Ashes.IO.print("noise " + Ashes.Text.fromInt(length(noise)(0)))

            show([1, 2, 3])(grouped)
            """;

    // setTree's own body never retains `value`: its parameter type is generic, so the function is
    // compiled once with no static layout to normalize an arena-placed argument before storing it.
    // The fix instead protects the argument at each call site (see the CopyOutArenaToSpace
    // assertions below), so this stays a bare SetAdtField by design — documented here so the
    // absence of a retain inside setTree itself is never mistaken for a regression.
    [Test]
    public void Generic_tree_setter_stores_its_value_parameter_with_no_retain_in_its_own_body()
    {
        Diagnostics diagnostics = new();
        var program = new Parser(MinimalSetTreeSource, diagnostics).ParseProgram();
        diagnostics.ThrowIfAny();
        Lowering lowering = new(diagnostics);
        lowering.SetSourceContext("setTree.ash", MinimalSetTreeSource);
        IrProgram ir = lowering.Lower(program);
        diagnostics.ThrowIfAny();

        IReadOnlyList<string> setTreeIr = IrTextFormatter.Format(
            IrOptimizer.Optimize(ir), IrDumpStage.Final, "setTree");
        string dump = string.Join('\n', setTreeIr);

        dump.ShouldContain("SetAdtField", Case.Insensitive);
    }

    // The protection lives at each call site, not inside setTree: setTree's own body has no static
    // layout to normalize its generic `value` parameter, so a caller passing a Str hands it an owned
    // reference-counted reference (a retain, or a reference-counted copy of an arena string) instead
    // of the borrowed arena value that used to dangle, and releases that reference once the call's
    // result is settled if the callee did not adopt it. It no longer copies the string into the
    // persistent to-space/blob region, which nothing reclaims. The churn tests above run the shape.
    // A local setTree is never type-copied, so the caller reaches the generic body.
    [Test]
    public void Call_site_hands_a_str_argument_to_setTrees_generic_parameter_as_an_owned_reference()
    {
        IrProgram ir = LowerOptimized(LocalSetTreeStrSource, "localSetTreeStr.ash");
        string dump = string.Join('\n', IrTextFormatter.Format(ir, IrDumpStage.Final, filter: null));

        dump.ShouldNotContain("CopyOutArenaToSpace", Case.Insensitive);
        int callerStart = dump.IndexOf("[SourceFunction from run]", StringComparison.Ordinal);
        callerStart.ShouldBeGreaterThanOrEqualTo(0);
        int callerEnd = dump.IndexOf("\nfunction ", callerStart, StringComparison.Ordinal);
        string caller = callerEnd < 0 ? dump[callerStart..] : dump[callerStart..callerEnd];
        Match handedOver = Regex.Match(
            caller,
            @"RcDup +Target=\d+ SourceTemp=(?<literal>\d+) RuntimeManaged=true[\s\S]*?CopyOutArena +DestTemp=\d+ SrcTemp=\k<literal> RuntimeManaged=true Purpose=RcNormalization[\s\S]*?LoadLocal +Target=(?<owned>\d+) Slot=\d+[\s\S]*?CallKnown +Target=\d+ FuncLabel=\w+ EnvTemp=\d+ ArgTemp=\k<owned> ",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));
        handedOver.Success.ShouldBeTrue("the Str argument should be passed as an owned reference-counted reference");
        string owned = handedOver.Groups["owned"].Value;
        caller.ShouldContain("rc_handed_over_not_adopted");
        caller.ShouldContain($"RcDrop                SourceTemp={owned} TypeName=String RuntimeManaged=true");
    }

    // A top-level setTree saturated at Str is lowered as a type copy at Tree(Str): the copy knows the
    // value's layout, so the program entry calls it with no hand-over and no persistent copy.
    [Test]
    public void Call_site_routes_a_str_argument_to_setTrees_type_copy()
    {
        IrProgram ir = LowerOptimized(MinimalSetTreeStrSource, "setTreeStr.ash");

        AllInstructions(ir).Any(instruction => instruction is IrInst.CopyOutArenaToSpace).ShouldBeFalse();
        List<string> copies = ir.Functions
            .Where(function => function.Origin?.Kind == IrFunctionOriginKind.ElementSpecialization
                && string.Equals(function.Origin.Source?.SourceName, "setTree", StringComparison.Ordinal))
            .Select(function => function.Label)
            .ToList();
        copies.Count.ShouldBe(1);
        List<string> entryCallees = ir.EntryFunction.Instructions.OfType<IrInst.CallKnown>()
            .Select(call => call.FuncLabel)
            .ToList();
        entryCallees.ShouldContain(copies[0]);
        ir.Functions.Where(function => function.Origin?.Kind == IrFunctionOriginKind.SourceFunction
                && string.Equals(function.Origin.Source?.SourceName, "setTree", StringComparison.Ordinal))
            .ShouldAllBe(function => !entryCallees.Contains(function.Label));
    }

    private static IrProgram LowerOptimized(string source, string sourceName)
    {
        Diagnostics diagnostics = new();
        var program = new Parser(source, diagnostics).ParseProgram();
        diagnostics.ThrowIfAny();
        Lowering lowering = new(diagnostics);
        lowering.SetSourceContext(sourceName, source);
        IrProgram ir = IrOptimizer.Optimize(lowering.Lower(program));
        diagnostics.ThrowIfAny();
        return ir;
    }

    private static IEnumerable<IrInst> AllInstructions(IrProgram ir)
        => ir.Functions.Prepend(ir.EntryFunction).SelectMany(function => function.Instructions);

    private const string LocalSetTreeStrSource = """
        type Tree(v) =
            | Leaf
            | Node(Tree(v), Int, v, Tree(v))

        let run key =
            let recursive setTree key value tree =
                match tree with
                    | Leaf -> Node(Leaf)(key)(value)(Leaf)
                    | Node(left, nodeKey, nodeValue, right) ->
                        if key == nodeKey
                        then Node(left)(nodeKey)(value)(right)
                        else
                            if key <= nodeKey
                            then Node(setTree(key)(value)(left))(nodeKey)(nodeValue)(right)
                            else Node(left)(nodeKey)(nodeValue)(setTree(key)(value)(right))
            in setTree(key)("x")(Leaf)

        let ignored = run(1)

        Ashes.IO.print("ok")
        """;

    private const string MinimalSetTreeStrSource = """
        type Tree(v) =
            | Leaf
            | Node(Tree(v), Int, v, Tree(v))

        let recursive setTree key value tree =
            match tree with
                | Leaf -> Node(Leaf)(key)(value)(Leaf)
                | Node(left, nodeKey, nodeValue, right) ->
                    if key == nodeKey
                    then Node(left)(nodeKey)(value)(right)
                    else
                        if key <= nodeKey
                        then Node(setTree(key)(value)(left))(nodeKey)(nodeValue)(right)
                        else Node(left)(nodeKey)(nodeValue)(setTree(key)(value)(right))

        let ignored = setTree(1)("x")(Leaf)

        Ashes.IO.print("ok")
        """;

    private const string MinimalSetTreeSource = """
        type Tree(v) =
            | Leaf
            | Node(Tree(v), Int, v, Tree(v))

        let recursive setTree key value tree =
            match tree with
                | Leaf -> Node(Leaf)(key)(value)(Leaf)
                | Node(left, nodeKey, nodeValue, right) ->
                    if key == nodeKey
                    then Node(left)(nodeKey)(value)(right)
                    else
                        if key <= nodeKey
                        then Node(setTree(key)(value)(left))(nodeKey)(nodeValue)(right)
                        else Node(left)(nodeKey)(nodeValue)(setTree(key)(value)(right))

        let ignored = setTree(1)([1])(Leaf)

        Ashes.IO.print("ok")
        """;

    private static async Task<string> CompileRunCaptureProgramAsync(string source)
    {
        var diag = new Diagnostics();
        var program = new Parser(source, diag).ParseProgram();
        diag.ThrowIfAny();

        var ir = new Lowering(diag).Lower(program);
        diag.ThrowIfAny();

        var elfBytes = new LinuxX64LlvmBackend().Compile(ir);

        var tmpDir = Path.Combine(Path.GetTempPath(), "ashes-tests");
        Directory.CreateDirectory(tmpDir);
        var exePath = Path.Combine(tmpDir, $"uaf_{Guid.NewGuid():N}");
        TestProcessHelper.WriteExecutable(exePath, elfBytes);

        var psi = new ProcessStartInfo(exePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        using var proc = await TestProcessHelper.StartProcessAsync(psi).ConfigureAwait(false);
        var stdout = await proc.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var stderr = await proc.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await proc.WaitForExitAsync().ConfigureAwait(false);

        proc.ExitCode.ShouldBe(0, $"stderr: {stderr}");
        return stdout;
    }
}
