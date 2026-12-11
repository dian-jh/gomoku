using System.Collections.Immutable;
using Gomoku.Core.Application.Events;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Controller;

/// <summary>
/// Immutable summary of a match termination outcome.
/// </summary>
public sealed record GameEndInfo
{
    private readonly ImmutableArray<Coord> _winningLine;

    public GameEndInfo(
        int winner,
        EndReason reason,
        ImmutableArray<Coord> winningLine,
        int totalMoves,
        string? detail = null)
    {
        Winner = winner;
        Reason = reason;
        _winningLine = CoordArrayHelper.Normalize(winningLine);
        TotalMoves = totalMoves;
        Detail = detail;
    }

    /// <summary>
    /// Winning player (<c>1</c> for black, <c>2</c> for white, or <c>0</c> for draw/error).
    /// </summary>
    public int Winner { get; init; }

    /// <summary>
    /// Reason why the match ended.
    /// </summary>
    public EndReason Reason { get; init; }

    /// <summary>
    /// Ordered winning coordinates from one endpoint to the other, or empty if none.
    /// </summary>
    public ImmutableArray<Coord> WinningLine
    {
        get => _winningLine;
        init => _winningLine = CoordArrayHelper.Normalize(value);
    }

    /// <summary>
    /// Total number of moves played in the match.
    /// </summary>
    public int TotalMoves { get; init; }

    /// <summary>
    /// Optional human-readable diagnostic or termination detail.
    /// </summary>
    public string? Detail { get; init; }

    public bool Equals(GameEndInfo? other)
    {
        if (other is null)
        {
            return false;
        }

        return Winner == other.Winner
            && Reason == other.Reason
            && CoordArrayHelper.SequenceEqual(_winningLine, other._winningLine)
            && TotalMoves == other.TotalMoves
            && string.Equals(Detail, other.Detail, StringComparison.Ordinal);
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(Winner);
        hash.Add(Reason);
        CoordArrayHelper.AddToHashCode(ref hash, _winningLine);
        hash.Add(TotalMoves);
        hash.Add(Detail, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}
