namespace Ashes.Frontend;

/// <summary>
/// The source spans kept on an expression or pattern node, read and written through
/// <see cref="AstSpans"/>: the node's own and that of the name it binds. A program has millions of
/// these nodes, and a weak side table over them is walked by every garbage collection. Any two are
/// equal, so the nodes compare by what they say and not by where they stand.
/// </summary>
internal struct NodeSpans : IEquatable<NodeSpans>
{
    public TextSpan Node;

    public TextSpan Name;

    public readonly bool Equals(NodeSpans other) => true;

    public override readonly bool Equals(object? obj) => obj is NodeSpans;

    public override readonly int GetHashCode() => 0;
}
