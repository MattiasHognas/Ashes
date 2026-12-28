using Ashes.Backend.Backends;
using System.Runtime.InteropServices;
using Ashes.Backend.Llvm.Interop;

namespace Ashes.Backend.Llvm;

internal static class LlvmTargetSetup
{
    private static bool _initialized;
    private static readonly Lock SyncRoot = new();

    public static LlvmTargetContext Create(string targetId, BackendOptimizationLevel optimizationLevel, string? targetCpu = null, long? parallelWorkerStackBytes = null, long? parallelWorkerCap = null)
    {
        EnsureInitialized();

        string targetTriple = ResolveTargetTriple(targetId);
        LlvmTargetHandle target = ResolveTarget(targetTriple);
        LlvmCodeGenOptLevel optLevel = ResolveOptLevel(optimizationLevel);
        LlvmCpuSelection cpuSelection = ResolveCpuSelection(
            RuntimeInformation.ProcessArchitecture,
            ResolveTargetArchitecture(targetId),
            targetCpu);
        (string cpu, string features) = cpuSelection.UseHostDetection
            ? (LlvmApi.GetHostCPUName(), LlvmApi.GetHostCPUFeatures())
            : (cpuSelection.Cpu, string.Empty);

        LlvmTargetMachineHandle machine = LlvmApi.CreateTargetMachine(target,
            targetTriple,
            cpu,
            features,
            optLevel,
            LlvmRelocMode.Static,
            LlvmCodeModel.Default);
        if (machine.Ptr == 0)
        {
            throw new InvalidOperationException(
                $"LLVM could not create a target machine for '{targetTriple}' with CPU '{cpu}'.");
        }

        LlvmContextHandle context = LlvmApi.ContextCreate();
        LlvmModuleHandle module = LlvmApi.ModuleCreateWithNameInContext($"ashes.{targetId}.module", context);
        LlvmApi.SetTarget(module, targetTriple);
        ApplyDataLayout(module, machine);

        LlvmBuilderHandle builder = LlvmApi.CreateBuilderInContext(context);
        return new LlvmTargetContext(context, module, builder, machine, targetTriple, parallelWorkerStackBytes, parallelWorkerCap);
    }

    private static string ResolveTargetTriple(string targetId)
    {
        return targetId switch
        {
            Backends.TargetIds.LinuxX64 => "x86_64-unknown-linux-gnu",
            Backends.TargetIds.LinuxArm64 => "aarch64-unknown-linux-gnu",
            Backends.TargetIds.WindowsX64 => "x86_64-pc-windows-msvc",
            Backends.TargetIds.WindowsArm64 => "aarch64-pc-windows-msvc",
            _ => throw new ArgumentOutOfRangeException(nameof(targetId), $"Unknown target '{targetId}'."),
        };
    }

    private static LlvmTargetHandle ResolveTarget(string targetTriple)
    {
        int targetErr = LlvmApi.GetTargetFromTriple(targetTriple, out LlvmTargetHandle target, out nint targetErrMsg);
        if (targetErr != 0)
        {
            string errorMessage = Marshal.PtrToStringAnsi(targetErrMsg) ?? "unknown error";
            LlvmApi.DisposeMessage(targetErrMsg);
            throw new InvalidOperationException($"LLVM target lookup failed for '{targetTriple}': {errorMessage}");
        }

        return target;
    }

    private static LlvmCodeGenOptLevel ResolveOptLevel(BackendOptimizationLevel optimizationLevel)
    {
        return optimizationLevel switch
        {
            BackendOptimizationLevel.O0 => LlvmCodeGenOptLevel.None,
            BackendOptimizationLevel.O1 => LlvmCodeGenOptLevel.Less,
            BackendOptimizationLevel.O2 => LlvmCodeGenOptLevel.Default,
            BackendOptimizationLevel.O3 => LlvmCodeGenOptLevel.Aggressive,
            _ => throw new ArgumentOutOfRangeException(nameof(optimizationLevel)),
        };
    }

    internal static LlvmTargetArchitecture ResolveTargetArchitecture(string targetId)
    {
        return targetId switch
        {
            Backends.TargetIds.LinuxX64 or Backends.TargetIds.WindowsX64 => LlvmTargetArchitecture.X86_64,
            Backends.TargetIds.LinuxArm64 or Backends.TargetIds.WindowsArm64 => LlvmTargetArchitecture.AArch64,
            _ => throw new ArgumentOutOfRangeException(nameof(targetId), $"Unknown target '{targetId}'."),
        };
    }

    // This decision is deliberately independent of LLVM host detection so every
    // host/target combination can be tested on either supported architecture.
    internal static LlvmCpuSelection ResolveCpuSelection(
        Architecture hostArchitecture,
        LlvmTargetArchitecture targetArchitecture,
        string? targetCpu)
    {
        if (targetCpu is not null && targetCpu.Equals("native", StringComparison.OrdinalIgnoreCase))
        {
            LlvmTargetArchitecture? host = hostArchitecture switch
            {
                Architecture.X64 => LlvmTargetArchitecture.X86_64,
                Architecture.Arm64 => LlvmTargetArchitecture.AArch64,
                _ => null,
            };
            if (host != targetArchitecture)
            {
                string hostName = host?.ToDisplayName() ?? hostArchitecture.ToString();
                throw new InvalidOperationException(
                    $"--target-cpu native cannot be used when cross-compiling from {hostName} " +
                    $"to {targetArchitecture.ToDisplayName()}. Specify an explicit target CPU or omit --target-cpu.");
            }

            return new LlvmCpuSelection(string.Empty, UseHostDetection: true);
        }

        string cpu = targetCpu ?? (targetArchitecture == LlvmTargetArchitecture.AArch64 ? "generic" : "x86-64");
        return new LlvmCpuSelection(cpu, UseHostDetection: false);
    }

    private static void ApplyDataLayout(LlvmModuleHandle module, LlvmTargetMachineHandle machine)
    {
        LlvmTargetDataHandle dataLayout = LlvmApi.CreateTargetDataLayout(machine);
        try
        {
            nint layoutText = LlvmApi.CopyStringRepOfTargetData(dataLayout);
            try
            {
                LlvmApi.SetDataLayout(module, Marshal.PtrToStringAnsi(layoutText)
                    ?? throw new InvalidOperationException("LLVM returned an empty target data layout."));
            }
            finally
            {
                LlvmApi.DisposeMessage(layoutText);
            }
        }
        finally
        {
            LlvmApi.DisposeTargetData(dataLayout);
        }
    }

    private static void EnsureInitialized()
    {
        lock (SyncRoot)
        {
            if (_initialized)
            {
                return;
            }

            LlvmApi.InitializeX86TargetInfo();
            LlvmApi.InitializeX86Target();
            LlvmApi.InitializeX86TargetMC();
            LlvmApi.InitializeX86AsmParser();
            LlvmApi.InitializeX86AsmPrinter();
            LlvmApi.InitializeAArch64TargetInfo();
            LlvmApi.InitializeAArch64Target();
            LlvmApi.InitializeAArch64TargetMC();
            LlvmApi.InitializeAArch64AsmParser();
            LlvmApi.InitializeAArch64AsmPrinter();
            _initialized = true;
        }
    }
}

internal enum LlvmTargetArchitecture
{
    X86_64,
    AArch64,
}

internal static class LlvmTargetArchitectureExtensions
{
    public static string ToDisplayName(this LlvmTargetArchitecture architecture) => architecture switch
    {
        LlvmTargetArchitecture.X86_64 => "x86-64",
        LlvmTargetArchitecture.AArch64 => "aarch64",
        _ => throw new ArgumentOutOfRangeException(nameof(architecture)),
    };
}

internal readonly record struct LlvmCpuSelection(string Cpu, bool UseHostDetection);

/// <summary>
/// One partition of a program split for parallel code generation: the module with
/// <paramref name="Index"/> defines the bodies of the lifted functions <paramref name="Assignment"/>
/// maps to that index, and only partition 0 defines the entry function and the shared globals.
/// </summary>
internal sealed record ProgramPartition(int Index, IReadOnlyDictionary<string, int> Assignment)
{
    public bool EmitsEntry => Index == 0;

    public bool EmitsBody(string label) => Assignment.TryGetValue(label, out int owner) && owner == Index;
}

internal sealed record LlvmTargetContext(
    LlvmContextHandle Context,
    LlvmModuleHandle Module,
    LlvmBuilderHandle Builder,
    LlvmTargetMachineHandle TargetMachine,
    string TargetTriple,
    // Per-worker stack size (bytes) for structured parallelism. Null = the built-in default
    // (see LlvmCodegen.DefaultParallelWorkerStackBytes on linux; the OS default on win-x64).
    long? ParallelWorkerStackBytes = null,
    // Max concurrent parallel workers. Null = detect the machine's core count at program start
    // (sched_getaffinity popcount on linux; GetSystemInfo on win-x64).
    long? ParallelWorkerCap = null) : IDisposable
{
    /// <summary>
    /// The partition of the program this module holds when the program is split for parallel
    /// code generation; null when the module holds the whole program.
    /// </summary>
    public ProgramPartition? Partition { get; init; }

    /// <summary>
    /// Whether `Ashes.Task.Parallel` workers on linux are libc threads (`pthread_create`) rather
    /// than raw `clone` threads: true when the linked image loads libc, whose per-thread state a raw
    /// thread would share with the thread that started it.
    /// </summary>
    public bool ParallelWorkersUseLibcThreads { get; init; }

    /// <summary>
    /// The program's closure labels whose closures carry the environment-owned-when-copied bit
    /// (<see cref="Ashes.Semantics.IrProgram.EnvironmentOwnedWhenCopiedLabels"/>), set when the
    /// program's module is emitted.
    /// </summary>
    public IReadOnlySet<string> EnvironmentOwnedWhenCopiedLabels { get; set; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// The closure droppers that hand the closure they are called for to the closure release loop,
    /// set when the program's functions are emitted.
    /// </summary>
    public IReadOnlySet<string> DroppersReachingAClosure { get; set; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// The environment normalizers that can copy more than one closure and so copy each environment
    /// once, set before the program's functions are emitted.
    /// </summary>
    public IReadOnlySet<string> SharingClosureNormalizers { get; set; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// The program's <see cref="Ashes.Semantics.IrProgram.UncopiedClosurePointerCaptures"/>, set when
    /// the program's module is emitted.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<int>> UncopiedClosurePointerCaptures { get; set; } = new Dictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal);

    private readonly Dictionary<string, LlvmValueHandle> _stringLiteralGlobals = new(StringComparer.Ordinal);

    private readonly Dictionary<string, LlvmValueHandle> _namedGlobals = new(StringComparer.Ordinal);

    /// <summary>
    /// Returns a module-level global identified by <paramref name="key"/>, creating it via
    /// <paramref name="create"/> on first request and reusing it thereafter. Used for shared
    /// per-call scratch buffers (e.g. the <c>readLine</c> line buffer) that must NOT be
    /// stack-allocated: a fresh <c>alloca</c> per call leaks the stack when the call sits inside
    /// a TCO loop (one stack frame that jumps backward instead of returning), so the scratch is
    /// a single reused global instead. Safe because Ashes is single-threaded and these helpers
    /// are non-reentrant — the buffer is fully consumed (copied to the heap) before the call
    /// returns.
    /// </summary>
    public LlvmValueHandle GetOrAddNamedGlobal(string key, Func<LlvmValueHandle> create)
    {
        if (_namedGlobals.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var global = create();
        _namedGlobals[key] = global;
        return global;
    }

    /// <summary>
    /// Content-addressed interning of string-literal globals. Returns the module-level
    /// constant global for <paramref name="value"/>, creating it via <paramref name="create"/>
    /// on first request and reusing it for every subsequent identical value. Compile-time only:
    /// the literal set is finite and static, so this is leak-free by construction. Identical
    /// literals — whether from user source or internal codegen call sites — share one
    /// <c>.rodata</c> global instead of emitting a duplicate per use.
    /// </summary>
    public LlvmValueHandle GetOrAddStringLiteralGlobal(string value, Func<LlvmValueHandle> create)
    {
        if (_stringLiteralGlobals.TryGetValue(value, out var existing))
        {
            return existing;
        }

        var global = create();
        _stringLiteralGlobals[value] = global;
        return global;
    }

    public void Dispose()
    {
        LlvmApi.DisposeBuilder(Builder);
        LlvmApi.DisposeModule(Module);
        LlvmApi.ContextDispose(Context);
        LlvmApi.DisposeTargetMachine(TargetMachine);
    }
}
