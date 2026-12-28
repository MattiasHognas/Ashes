using Ashes.Frontend;
using Shouldly;

namespace Ashes.Tests;

/// <summary>
/// The formatter keeps every parenthesis whose removal would change the parse. Each case nests one
/// operator inside another, both ways round, and requires that the formatted text re-parses to the
/// same syntax tree as the original.
/// </summary>
public sealed class FormatterOperatorParenthesesTests
{
    private static readonly string[] BinaryOperators =
    [
        "|>", "|?>", "|!>", "||", "&&", "==", "!=", "<", "<=", ">", ">=",
        "|", "^", "&", "::", "<<", ">>", "+", "-", "*", "/", "%",
    ];

    private static readonly string[] PrefixOperators = ["-", "!", "~"];

    private static Expr ParseBody(string source)
    {
        Diagnostics diagnostics = new Diagnostics();
        Program program = new Parser(source, diagnostics).ParseProgram();
        diagnostics.Errors.ShouldBeEmpty(source);
        return program.Body;
    }

    private static string? RoundTripFailure(string source)
    {
        Expr original = ParseBody(source);
        Diagnostics diagnostics = new Diagnostics();
        string formatted = Ashes.Formatter.Formatter.Format(new Parser(source, diagnostics).ParseProgram());
        Expr reparsed = ParseBody(formatted);
        return original.Equals(reparsed) ? null : $"{source.TrimEnd()}  =>  {formatted.TrimEnd()}";
    }

    private static IEnumerable<string> BinaryPairSources()
    {
        foreach (string outer in BinaryOperators)
        {
            foreach (string inner in BinaryOperators)
            {
                yield return $"a {outer} (b {inner} c)\n";
                yield return $"(a {outer} b) {inner} c\n";
            }
        }
    }

    private static IEnumerable<string> PrefixSources()
    {
        foreach (string prefix in PrefixOperators)
        {
            foreach (string binary in BinaryOperators)
            {
                yield return $"{prefix}(a {binary} b)\n";
                yield return $"({prefix}a) {binary} b\n";
                yield return $"a {binary} ({prefix}b)\n";
            }

            foreach (string other in PrefixOperators)
            {
                yield return $"{prefix}({other}a)\n";
            }
        }
    }

    [Test]
    public void Every_binary_operator_pair_keeps_the_parentheses_its_parse_needs()
    {
        List<string> failures = BinaryPairSources().Select(RoundTripFailure).OfType<string>().ToList();

        failures.ShouldBeEmpty(string.Join("\n", failures));
    }

    [Test]
    public void Prefix_operators_keep_the_parentheses_their_parse_needs()
    {
        List<string> failures = PrefixSources().Select(RoundTripFailure).OfType<string>().ToList();

        failures.ShouldBeEmpty(string.Join("\n", failures));
    }

    [Test]
    public void Multiplication_keeps_a_parenthesized_modulo_right_operand()
    {
        string formatted = Ashes.Formatter.Formatter.Format(new Parser("5 * (i % 2)\n", new Diagnostics()).ParseProgram());

        formatted.ShouldBe("5 * (i % 2)\n");
    }
}
