global using Environment = Ashes.Semantics.ProcessEnvironment;

using System.Collections;

namespace Ashes.Semantics;

/// <summary>
/// The environment variables of this process, read once. The lowering asks for its off-switches at
/// every cell, call and exit, and the runtime answers each question by walking the whole environment
/// block. Known as <c>Environment</c> throughout this project, so a rule reads its switch the
/// ordinary way; what the compiler sets in its own environment later is not seen here.
/// </summary>
internal static class ProcessEnvironment
{
    private const string RuleSwitchPrefix = "GRC_";

    private static readonly Dictionary<string, string> Variables = ReadVariables();

    private static readonly bool AnyRuleSwitch = Variables.Keys.Any(static name => name.StartsWith(RuleSwitchPrefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>The variable's value when it was first asked for, or null when it was not set.</summary>
    public static string? GetEnvironmentVariable(string variable)
        => !AnyRuleSwitch && variable.StartsWith(RuleSwitchPrefix, StringComparison.Ordinal)
            ? null
            : Variables.GetValueOrDefault(variable);

    private static Dictionary<string, string> ReadVariables()
    {
        // Names compare as the platform compares them.
        Dictionary<string, string> variables = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (DictionaryEntry entry in System.Environment.GetEnvironmentVariables())
        {
            variables[(string)entry.Key] = (string?)entry.Value ?? "";
        }

        return variables;
    }
}
