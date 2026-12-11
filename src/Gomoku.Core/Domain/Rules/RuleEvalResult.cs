using System.Collections.Immutable;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Domain.Rules;

/// <summary>
/// Result of evaluating a move against a Gomoku rule set.
/// When a win occurs, <see cref="WinningLine"/> is ordered continuously from one endpoint to the other.
/// </summary>
public readonly record struct RuleEvalResult
{
    private readonly ImmutableArray<Coord> _winningLine;

    public RuleEvalResult(MoveResult result, ImmutableArray<Coord> winningLine)
    {
        Result = result;
        _winningLine = CoordArrayHelper.Normalize(winningLine);
    }

    public MoveResult Result { get; }

    public ImmutableArray<Coord> WinningLine => CoordArrayHelper.Normalize(_winningLine);

    public bool Equals(RuleEvalResult other) =>
        Result == other.Result && CoordArrayHelper.SequenceEqual(WinningLine, other.WinningLine);

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(Result);
        CoordArrayHelper.AddToHashCode(ref hash, WinningLine);
        return hash.ToHashCode();
    }
}
