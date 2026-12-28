using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Ashes.Semantics;
using Shouldly;

namespace Ashes.Tests;

// The off-switches of the rules stand in one file, and each is named in the port notes.
public sealed partial class RuleSwitchesTests
{
    [Test]
    public void Every_field_reads_the_variable_of_its_name_and_stands_once()
    {
        List<(string Field, string Variable)> declared =
        [
            .. DeclaredSwitch().Matches(File.ReadAllText(SourcePath("src", "Ashes.Semantics", "RuleSwitches.cs")))
                .Select(match => (match.Groups["field"].Value, match.Groups["variable"].Value)),
        ];

        declared.Count.ShouldBe(typeof(RuleSwitches).GetFields(BindingFlags.Static | BindingFlags.NonPublic).Length);
        declared.Where(entry => !string.Equals(entry.Field, entry.Variable, StringComparison.Ordinal)).ShouldBeEmpty();
        declared.Select(entry => entry.Field).ShouldBe(declared.Select(entry => entry.Field).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    [Test]
    public void Every_switch_is_named_in_the_port_notes()
    {
        HashSet<string> documented = VariableName().Matches(File.ReadAllText(SourcePath("docs", "md", "future", "SELF_HOSTING.md")))
            .Select(match => match.Groups["variable"].Value)
            .ToHashSet(StringComparer.Ordinal);

        typeof(RuleSwitches).GetFields(BindingFlags.Static | BindingFlags.NonPublic)
            .Select(field => field.Name)
            .Where(name => !documented.Contains(name))
            .ShouldBeEmpty();
    }

    [Test]
    public void No_other_file_of_the_compiler_reads_a_switch_by_its_variable()
    {
        string[] projects = [SourcePath("src", "Ashes.Semantics"), SourcePath("src", "Ashes.Backend")];

        projects.SelectMany(project => Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories))
            .Where(file => !string.Equals(Path.GetFileName(file), "RuleSwitches.cs", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(file).Contains("\"GRC_NO_", StringComparison.Ordinal))
            .ShouldBeEmpty();
    }

    [GeneratedRegex(@"static readonly bool (?<field>\w+) = \w+\(""GRC_NO_(?<variable>\w+)""\);", RegexOptions.ExplicitCapture, 10_000)]
    private static partial Regex DeclaredSwitch();

    [GeneratedRegex(@"GRC_NO_(?<variable>[A-Z0-9_]+)", RegexOptions.ExplicitCapture, 10_000)]
    private static partial Regex VariableName();

    private static string SourcePath(params string[] parts) => Path.Combine([RepositoryRoot(), .. parts]);

    private static string RepositoryRoot([CallerFilePath] string callerFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(callerFile)!, "..", ".."));
}
