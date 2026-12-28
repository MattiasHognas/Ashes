using Ashes.Backend.Llvm.Interop;

namespace Ashes.Backend.Llvm;

internal static partial class LlvmCodegen
{
    /// <summary>
    /// The flags the generated code opens Linux paths with. The access modes, the creation flags,
    /// <c>O_CLOEXEC</c> and <c>O_PATH</c> have one value on every architecture; <c>O_DIRECTORY</c>
    /// and <c>O_NOFOLLOW</c> do not. On AArch64 the x86-64 values of those two name <c>O_DIRECT</c>
    /// and <c>O_LARGEFILE</c>, so they are only reached through <see cref="LinuxOpenDirectoryFlags"/>.
    /// </summary>
    private static class LinuxOpenFlags
    {
        internal const uint ReadOnly = 0x0;
        internal const uint WriteOnly = 0x1;
        internal const uint Create = 0x40;
        internal const uint Truncate = 0x200;
        internal const uint CloseOnExec = 0x80000;
        internal const uint PathOnly = 0x200000;
        internal const uint WriteNewContent = WriteOnly | Create | Truncate;
        internal const uint X64Directory = 0x10000;
        internal const uint X64NoFollow = 0x20000;
        internal const uint Arm64Directory = 0x4000;
        internal const uint Arm64NoFollow = 0x8000;
    }

    /// <summary>
    /// Flags that open a directory itself and refuse anything else, a symbolic link to a directory
    /// included.
    /// </summary>
    private static uint LinuxOpenDirectoryFlags(LlvmCodegenFlavor flavor)
        => flavor == LlvmCodegenFlavor.LinuxArm64
            ? LinuxOpenFlags.Arm64Directory | LinuxOpenFlags.Arm64NoFollow
            : LinuxOpenFlags.X64Directory | LinuxOpenFlags.X64NoFollow;

    private static LlvmValueHandle LinuxOpenFlagsArgument(LlvmCodegenState state, uint flags)
        => LlvmApi.ConstInt(state.I64, flags, 0);

    // The libc `open` takes its flags as an int, the raw system call as a full register.
    private static LlvmValueHandle LinuxLibcOpenFlagsArgument(LlvmCodegenState state, uint flags)
        => LlvmApi.ConstInt(state.I32, flags, 0);
}
