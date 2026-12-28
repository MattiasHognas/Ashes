global using Environment = Ashes.Semantics.ProcessEnvironment;

using System.Collections;

namespace Ashes.Semantics;

/// <summary>
/// The environment variables of this process, read once: the runtime answers each question by walking
/// the whole environment block. Known as <c>Environment</c> throughout this project, so a variable is
/// read the ordinary way; what the compiler sets in its own environment later is not seen here. The
/// off-switches of the rules stand in <see cref="RuleSwitches"/>.
/// </summary>
internal static class ProcessEnvironment
{
    private static readonly Dictionary<string, string> Variables = ReadVariables();

    /// <summary>The variable's value when it was first asked for, or null when it was not set.</summary>
    public static string? GetEnvironmentVariable(string variable) => Variables.GetValueOrDefault(variable);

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
