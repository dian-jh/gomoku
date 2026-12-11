using System.Collections.Immutable;
using Gomoku.Core.Application.Events;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Controller;

/// <summary>
/// Structured outcome and timing statistics produced when running a match to completion.
/// </summary>
public sealed record MatchSummary
{
    private readonly ImmutableArray<Coord> _moves;

    public MatchSummary(
        int winner,
        EndReason reason,
        string? detail,
        int totalMoves,
        ImmutableArray<Coord> moves,
        double blackAverageMoveMs,
        double blackMaxMoveMs,
        double whiteAverageMoveMs,
        double whiteMaxMoveMs)
    {
        Winner = winner;
        Reason = reason;
        Detail = detail;
        TotalMoves = totalMoves;
        _moves = CoordArrayHelper.Normalize(moves);
        BlackAverageMoveMs = blackAverageMoveMs;
        BlackMaxMoveMs = blackMaxMoveMs;
        WhiteAverageMoveMs = whiteAverageMoveMs;
        WhiteMaxMoveMs = whiteMaxMoveMs;
    }

    public int Winner { get; init; }

    public EndReason Reason { get; init; }

    public string? Detail { get; init; }

    public int TotalMoves { get; init; }

    public ImmutableArray<Coord> Moves
    {
        get => _moves;
        init => _moves = CoordArrayHelper.Normalize(value);
    }

    public double BlackAverageMoveMs { get; init; }

    public double BlackMaxMoveMs { get; init; }

    public double WhiteAverageMoveMs { get; init; }

    public double WhiteMaxMoveMs { get; init; }

    public bool Equals(MatchSummary? other)
    {
        if (other is null)
        {
            return false;
        }

        return Winner == other.Winner
            && Reason == other.Reason
            && string.Equals(Detail, other.Detail, StringComparison.Ordinal)
            && TotalMoves == other.TotalMoves
            && CoordArrayHelper.SequenceEqual(_moves, other._moves)
            && BlackAverageMoveMs.Equals(other.BlackAverageMoveMs)
            && BlackMaxMoveMs.Equals(other.BlackMaxMoveMs)
            && WhiteAverageMoveMs.Equals(other.WhiteAverageMoveMs)
            && WhiteMaxMoveMs.Equals(other.WhiteMaxMoveMs);
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(Winner);
        hash.Add(Reason);
        hash.Add(Detail, StringComparer.Ordinal);
        hash.Add(TotalMoves);
        CoordArrayHelper.AddToHashCode(ref hash, _moves);
        hash.Add(BlackAverageMoveMs);
        hash.Add(BlackMaxMoveMs);
        hash.Add(WhiteAverageMoveMs);
        hash.Add(WhiteMaxMoveMs);
        return hash.ToHashCode();
    }
}
