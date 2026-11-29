using System.Text;
using Ashes.Semantics;

namespace Ashes.Backend.Llvm;

internal static partial class LlvmCodegen
{
    /// <summary>
    /// With <c>ASHES_LINK_MAP=&lt;path&gt;</c>, writes the executable's link map to the path (see
    /// <see cref="LlvmImageLinker.LinuxLinkMapText"/>) and, beside it in <c>&lt;path&gt;.names</c>, one
    /// line per IR function naming where it came from, so a code address in the map can be traced
    /// back to source: <c>&lt;label&gt;\t&lt;origin kind&gt;\t&lt;source function&gt;\t&lt;parent label&gt;</c>,
    /// with <c>-</c> for a missing field, where a compiler-owned function without a source function
    /// (a normalizer, a dropper) names its owner instead, the type it copies or drops. The entry
    /// function comes first, then the program's functions in order.
    /// </summary>
    private static void WriteLinkMapFiles(IrProgram program, byte[] objectBytes)
    {
        string? path = Environment.GetEnvironmentVariable("ASHES_LINK_MAP");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        File.WriteAllText(path, LlvmImageLinker.LinuxLinkMapText(objectBytes));
        var names = new StringBuilder();
        AppendLinkName(names, program.EntryFunction);
        foreach (IrFunction function in program.Functions)
        {
            AppendLinkName(names, function);
        }

        File.WriteAllText(path + ".names", names.ToString());
    }

    private static void AppendLinkName(StringBuilder names, IrFunction function)
    {
        IrFunctionOrigin? origin = function.Origin;
        string kind = origin is null ? "-" : origin.Kind.ToString();
        string? source = origin?.Source is { } sourceOrigin
            ? !string.IsNullOrEmpty(sourceOrigin.QualifiedName) ? sourceOrigin.QualifiedName : sourceOrigin.SourceName
            : origin?.CompilerOwner?.Name;
        string parent = origin?.ParentGeneratedLabel is { Length: > 0 } label ? label : "-";
        names.Append(function.Label).Append('\t')
            .Append(kind).Append('\t')
            .Append(string.IsNullOrEmpty(source) ? "-" : source).Append('\t')
            .Append(parent).Append('\n');
    }
}
