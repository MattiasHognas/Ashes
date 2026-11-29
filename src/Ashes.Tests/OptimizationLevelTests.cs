using System.Diagnostics;
using System.Runtime.InteropServices;
using Ashes.Backend.Backends;
using Ashes.Frontend;
using Ashes.Semantics;
using Shouldly;

namespace Ashes.Tests;

/// <summary>
/// Validates that all four backend optimization levels (O0, O1, O2, O3)
/// produce correct executables for a representative set of programs.
/// </summary>
public sealed class OptimizationLevelTests
{
    [Test]
    [Arguments(BackendOptimizationLevel.O0)]
    [Arguments(BackendOptimizationLevel.O2)]
    public async Task Trait_dictionary_program_produces_correct_output(BackendOptimizationLevel level)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;

        const string source = """
            trait Eq(a) =
                | equal : a -> a -> Bool
            implement Eq(Int) =
                | equal = given (left) -> given (right) -> left == right
            let same : a -> a -> Bool requires {Eq(a)} =
                given (left) -> given (right) -> Eq.equal(left)(right)
            Ashes.IO.print(same(42)(42))
            """;
        ExecutionResult result = await CompileAndRunAsync(source, level).ConfigureAwait(false);
        result.Stdout.ShouldBe("true");
    }

    [Test]
    public async Task Recursive_trait_dictionary_program_runs_without_optimizer_support()
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;

        const string source = """
            trait Eq(a) = | equal : a -> a -> Bool
            implement Eq(Int) =
                | equal = given (left) -> given (right) -> left == right
            let recursive contains : a -> List(a) -> Bool requires {Eq(a)} =
                given (needle) -> given (items) ->
                    match items with
                        | [] -> false
                        | item :: rest ->
                            if Eq.equal(needle)(item) then true else contains(needle)(rest)
            Ashes.IO.print(contains(42)([1, 2, 42]))
            """;
        ExecutionResult result = await CompileAndRunAsync(source, BackendOptimizationLevel.O0).ConfigureAwait(false);
        result.Stdout.ShouldBe("true");
    }

    // Arithmetic

    [Test]
    [Arguments(BackendOptimizationLevel.O0)]
    [Arguments(BackendOptimizationLevel.O1)]
    [Arguments(BackendOptimizationLevel.O2)]
    [Arguments(BackendOptimizationLevel.O3)]
    public async Task Arithmetic_program_produces_correct_output(BackendOptimizationLevel level)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;

        var result = await CompileAndRunAsync("Ashes.IO.print(40 + 2)", level).ConfigureAwait(false);
        result.Stdout.ShouldBe("42");
    }

    // String concatenation

    [Test]
    [Arguments(BackendOptimizationLevel.O0)]
    [Arguments(BackendOptimizationLevel.O1)]
    [Arguments(BackendOptimizationLevel.O2)]
    [Arguments(BackendOptimizationLevel.O3)]
    public async Task String_concat_program_produces_correct_output(BackendOptimizationLevel level)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;

        var result = await CompileAndRunAsync("""Ashes.IO.print("hello " + "world")""", level).ConfigureAwait(false);
        result.Stdout.ShouldBe("hello world");
    }

    // Pattern matching / ADT

    [Test]
    [Arguments(BackendOptimizationLevel.O0)]
    [Arguments(BackendOptimizationLevel.O1)]
    [Arguments(BackendOptimizationLevel.O2)]
    [Arguments(BackendOptimizationLevel.O3)]
    public async Task Pattern_match_program_produces_correct_output(BackendOptimizationLevel level)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;

        const string source = """
            match ([1, 2], (3, 4)) with
            | (x :: _, (a, b)) -> Ashes.IO.print(x + a + b)
            | _ -> Ashes.IO.print(0)
            """;
        var result = await CompileAndRunAsync(source, level).ConfigureAwait(false);
        result.Stdout.ShouldBe("8");
    }

    // Recursion (fibonacci)

    [Test]
    [Arguments(BackendOptimizationLevel.O0)]
    [Arguments(BackendOptimizationLevel.O1)]
    [Arguments(BackendOptimizationLevel.O2)]
    [Arguments(BackendOptimizationLevel.O3)]
    public async Task Recursive_fibonacci_program_produces_correct_output(BackendOptimizationLevel level)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;

        const string source = "let recursive fib = given (n) -> match n with | 0 -> 0 | 1 -> 1 | _ -> fib(n - 1) + fib(n - 2) in Ashes.IO.print(fib(10))";
        var result = await CompileAndRunAsync(source, level).ConfigureAwait(false);
        result.Stdout.ShouldBe("55");
    }

    // Closure / lambda

    [Test]
    [Arguments(BackendOptimizationLevel.O0)]
    [Arguments(BackendOptimizationLevel.O1)]
    [Arguments(BackendOptimizationLevel.O2)]
    [Arguments(BackendOptimizationLevel.O3)]
    public async Task Closure_program_produces_correct_output(BackendOptimizationLevel level)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;

        const string source = "let mk = given (x) -> given (y) -> x + y in let add20 = mk(20) in Ashes.IO.print(add20(22))";
        var result = await CompileAndRunAsync(source, level).ConfigureAwait(false);
        result.Stdout.ShouldBe("42");
    }

    [Test]
    [Arguments(BackendOptimizationLevel.O0)]
    [Arguments(BackendOptimizationLevel.O1)]
    [Arguments(BackendOptimizationLevel.O2)]
    [Arguments(BackendOptimizationLevel.O3)]
    public async Task Curried_closure_chain_produces_correct_output(BackendOptimizationLevel level)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;

        const string source = "let add = given (a) -> given (b) -> given (c) -> a + b + c in Ashes.IO.print(add(10)(12)(20))";
        ExecutionResult result = await CompileAndRunAsync(source, level).ConfigureAwait(false);
        result.Stdout.ShouldBe("42");
    }

    [Test]
    [Arguments(BackendOptimizationLevel.O0)]
    [Arguments(BackendOptimizationLevel.O1)]
    [Arguments(BackendOptimizationLevel.O2)]
    [Arguments(BackendOptimizationLevel.O3)]
    public async Task Parallel_tls_arena_produces_correct_output(BackendOptimizationLevel level)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;

        const string source = "match Ashes.Task.Parallel.both(given (u) -> 20 + 1)(given (u) -> 20 + 1) with | (a, b) -> Ashes.IO.print(a + b)";
        ExecutionResult result = await CompileAndRunAsync(source, level).ConfigureAwait(false);
        result.Stdout.ShouldBe("42");
    }

    // Tail-recursive loop

    [Test]
    [Arguments(BackendOptimizationLevel.O0)]
    [Arguments(BackendOptimizationLevel.O1)]
    [Arguments(BackendOptimizationLevel.O2)]
    [Arguments(BackendOptimizationLevel.O3)]
    public async Task Tail_recursive_loop_produces_correct_output(BackendOptimizationLevel level)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;

        const string source = "let recursive loop = given (acc) -> given (n) -> match n with | 0 -> acc | _ -> loop(acc + n)(n - 1) in Ashes.IO.print(loop(0)(100))";
        var result = await CompileAndRunAsync(source, level).ConfigureAwait(false);
        result.Stdout.ShouldBe("5050");
    }

    // Float arithmetic

    [Test]
    [Arguments(BackendOptimizationLevel.O0)]
    [Arguments(BackendOptimizationLevel.O1)]
    [Arguments(BackendOptimizationLevel.O2)]
    [Arguments(BackendOptimizationLevel.O3)]
    public async Task Float_arithmetic_produces_correct_output(BackendOptimizationLevel level)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;

        const string source = "if (1.5 + 2.5) == 4.0 then Ashes.IO.print(42) else Ashes.IO.print(0)";
        var result = await CompileAndRunAsync(source, level).ConfigureAwait(false);
        result.Stdout.ShouldBe("42");
    }

    // String equality

    [Test]
    [Arguments(BackendOptimizationLevel.O0)]
    [Arguments(BackendOptimizationLevel.O1)]
    [Arguments(BackendOptimizationLevel.O2)]
    [Arguments(BackendOptimizationLevel.O3)]
    public async Task String_equality_produces_correct_output(BackendOptimizationLevel level)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;

        const string source = """if ("he" + "llo") == "hello" then Ashes.IO.print(42) else Ashes.IO.print(0)""";
        var result = await CompileAndRunAsync(source, level).ConfigureAwait(false);
        result.Stdout.ShouldBe("42");
    }

    // Windows target: compile-only (no execution on Linux)

    [Test]
    [Arguments(BackendOptimizationLevel.O0)]
    [Arguments(BackendOptimizationLevel.O1)]
    [Arguments(BackendOptimizationLevel.O2)]
    [Arguments(BackendOptimizationLevel.O3)]
    public void Windows_target_compiles_at_all_levels(BackendOptimizationLevel level)
    {
        var ir = LowerExpression("Ashes.IO.print(40 + 2)");
        var options = new BackendCompileOptions(level);
        var bytes = new WindowsX64LlvmBackend().Compile(ir, options);

        bytes.Length.ShouldBeGreaterThan(256);
        bytes[0].ShouldBe((byte)'M');
        bytes[1].ShouldBe((byte)'Z');
    }

    // Debug info at every optimization level

    [Test]
    [Arguments(BackendOptimizationLevel.O0)]
    [Arguments(BackendOptimizationLevel.O1)]
    [Arguments(BackendOptimizationLevel.O2)]
    [Arguments(BackendOptimizationLevel.O3)]
    public async Task Debug_info_combines_with_every_optimization_level(BackendOptimizationLevel level)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;

        // --debug combines with any -O level so a profiled debug build matches the optimized
        // binary's inlining. This program's helper/recursive calls drive the O2/O3 inliner, which
        // stitches every inlined instruction's !dbg location into an inlined-at chain; the backend
        // re-verifies the module after optimization when debug info is emitted, so a call left without
        // a location (or any inliner-mangled debug metadata) throws at compile time. Compiling and
        // running correctly at each level proves the optimized debug build is verifier-clean.
        const string source = """
            let recursive fib = given (n) -> if n < 2 then n else fib(n - 1) + fib(n - 2)
            in Ashes.IO.print(Ashes.Text.fromInt(fib(20)))
            """;
        var result = await CompileAndRunAsync(source, level, emitDebugInfo: true).ConfigureAwait(false);
        result.Stdout.ShouldBe("6765");
    }

    // A reuse specialization whose body splices a fresh-result helper (stableKey) builds its nested
    // closure's environment from the helper's own captures; the call site must pass the same
    // environment. Unoptimized code performs the environment load, so O0 runs that read.
    [Test]
    [Arguments(BackendOptimizationLevel.O0)]
    [Arguments(BackendOptimizationLevel.O2)]
    public async Task Reuse_specialization_with_spliced_helper_receives_its_environment(BackendOptimizationLevel level)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;

        const string source = """
            type Ty =
                | TInt
                | TVar(Int)

            type Constraint =
                | traitName: Str
                | typeArguments: List(Ty)

            let recursive size items =
                match items with
                    | [] -> 0
                    | _ :: rest -> 1 + size(rest)

            let stableKey constraint =
                match constraint with
                    | Constraint { traitName = traitName, typeArguments = typeArguments } ->
                        traitName + Ashes.Text.fromInt(size(typeArguments))

            let recursive removeDuplicates constraints =
                match constraints with
                    | [] -> []
                    | head :: tail ->
                        let key = stableKey(head)
                        in
                            let recursive skipDuplicates remaining =
                                match remaining with
                                    | [] -> []
                                    | candidate :: rest ->
                                        if stableKey(candidate) == key
                                        then skipDuplicates(rest)
                                        else candidate :: rest
                            in
                                head :: removeDuplicates(skipDuplicates(tail))

            let make (k: Int) = [Constraint(traitName = "Eq", typeArguments = [TVar(k)]), Constraint(traitName = "Eq", typeArguments = [TVar(k)]), Constraint(traitName = "Show", typeArguments = [TInt, TVar(k)])]

            let count (k: Int) =
                k
                |> make
                |> removeDuplicates
                |> size

            1
            |> count
            |> Ashes.IO.print
            """;
        ExecutionResult result = await CompileAndRunAsync(source, level, emitDebugInfo: true).ConfigureAwait(false);
        result.Stdout.ShouldBe("2");
    }

    // Helpers

    private static IrProgram LowerExpression(string source)
    {
        var diagnostics = new Diagnostics();
        Ashes.Frontend.Program ast = new Parser(source, diagnostics).ParseProgram();
        diagnostics.ThrowIfAny();

        var ir = new Lowering(diagnostics).Lower(ast);
        diagnostics.ThrowIfAny();
        return ir;
    }

    private static async Task<ExecutionResult> CompileAndRunAsync(string source, BackendOptimizationLevel level, bool emitDebugInfo = false)
    {
        var ir = LowerExpression(source);
        var options = new BackendCompileOptions(level, EmitDebugInfo: emitDebugInfo);
        var elfBytes = new LinuxX64LlvmBackend().Compile(ir, options);

        var tmpDir = Path.Combine(Path.GetTempPath(), "ashes-opt-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        var exePath = Path.Combine(tmpDir, $"opt_{level}_{Guid.NewGuid():N}");

        try
        {
            TestProcessHelper.WriteExecutable(exePath, elfBytes);

            var psi = new ProcessStartInfo(exePath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };

            using var proc = await TestProcessHelper.StartProcessAsync(psi).ConfigureAwait(false);
            var stdout = await proc.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            var stderr = await proc.StandardError.ReadToEndAsync().ConfigureAwait(false);
            await proc.WaitForExitAsync().ConfigureAwait(false);

            proc.ExitCode.ShouldBe(0, $"[{level}] stderr: {stderr}");
            return new ExecutionResult(stdout.TrimEnd(), stderr, proc.ExitCode);
        }
        finally
        {
            try { if (File.Exists(exePath)) File.Delete(exePath); } catch { }
            try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
        }
    }

    private readonly record struct ExecutionResult(string Stdout, string Stderr, int ExitCode);
}
