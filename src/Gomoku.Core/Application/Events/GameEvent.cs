using System.Collections.Immutable;
using Gomoku.Core.Application.Actors;
using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Events;

/// <summary>
/// Base record for all immutable read-only game stream events emitted by the controller.
/// </summary>
public abstract record GameEvent(long Seq, long SessionId, long TimestampMs);

/// <summary>
/// Emitted when a new or reset match session starts.
/// </summary>
public sealed record GameStartedEvent : GameEvent
{
    private readonly ImmutableArray<Coord> _openingMoves;

    public GameStartedEvent(
        long seq,
        long sessionId,
        long timestampMs,
        long previousSessionId,
        string blackName,
        string whiteName,
        ActorType blackType,
        ActorType whiteType,
        RuleKind rule,
        ImmutableArray<Coord> openingMoves,
        int? moveTimeoutMs,
        bool isReset)
        : base(seq, sessionId, timestampMs)
    {
        PreviousSessionId = previousSessionId;
        BlackName = blackName;
        WhiteName = whiteName;
        BlackType = blackType;
        WhiteType = whiteType;
        Rule = rule;
        _openingMoves = CoordArrayHelper.Normalize(openingMoves);
        MoveTimeoutMs = moveTimeoutMs;
        IsReset = isReset;
    }

    public long PreviousSessionId { get; init; }

    public string BlackName { get; init; }

    public string WhiteName { get; init; }

    public ActorType BlackType { get; init; }

    public ActorType WhiteType { get; init; }

    public RuleKind Rule { get; init; }

    public ImmutableArray<Coord> OpeningMoves
    {
        get => _openingMoves;
        init => _openingMoves = CoordArrayHelper.Normalize(value);
    }

    public int? MoveTimeoutMs { get; init; }

    public bool IsReset { get; init; }

    public bool Equals(GameStartedEvent? other) =>
        base.Equals(other)
        && PreviousSessionId == other.PreviousSessionId
        && string.Equals(BlackName, other.BlackName, StringComparison.Ordinal)
        && string.Equals(WhiteName, other.WhiteName, StringComparison.Ordinal)
        && BlackType == other.BlackType
        && WhiteType == other.WhiteType
        && Rule == other.Rule
        && CoordArrayHelper.SequenceEqual(_openingMoves, other._openingMoves)
        && MoveTimeoutMs == other.MoveTimeoutMs
        && IsReset == other.IsReset;

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(base.GetHashCode());
        hash.Add(PreviousSessionId);
        hash.Add(BlackName, StringComparer.Ordinal);
        hash.Add(WhiteName, StringComparer.Ordinal);
        hash.Add(BlackType);
        hash.Add(WhiteType);
        hash.Add(Rule);
        CoordArrayHelper.AddToHashCode(ref hash, _openingMoves);
        hash.Add(MoveTimeoutMs);
        hash.Add(IsReset);
        return hash.ToHashCode();
    }
}

/// <summary>
/// Emitted at the start of a new turn before requesting a move from the active actor.
/// </summary>
public sealed record TurnStartedEvent(
    long Seq,
    long SessionId,
    long TimestampMs,
    int Player,
    ActorType ActorType,
    int MoveCount) : GameEvent(Seq, SessionId, TimestampMs);

/// <summary>
/// Emitted after a valid move is committed to the board.
/// </summary>
public sealed record MoveAppliedEvent(
    long Seq,
    long SessionId,
    long TimestampMs,
    int Player,
    Coord Move,
    int MoveCount,
    double ElapsedMs) : GameEvent(Seq, SessionId, TimestampMs);

/// <summary>
/// Emitted when a candidate move is rejected by board validation or a before-move hook.
/// </summary>
public sealed record InvalidMoveEvent(
    long Seq,
    long SessionId,
    long TimestampMs,
    int Player,
    Coord Move,
    string Reason) : GameEvent(Seq, SessionId, TimestampMs);

/// <summary>
/// Emitted after an undo operation rolls back one or more moves.
/// </summary>
public sealed record UndoPerformedEvent(
    long Seq,
    long SessionId,
    long TimestampMs,
    int Steps,
    BoardSnapshot Snapshot) : GameEvent(Seq, SessionId, TimestampMs);

/// <summary>
/// Emitted when a match reaches a terminal outcome.
/// </summary>
public sealed record GameEndedEvent : GameEvent
{
    private readonly ImmutableArray<Coord> _winningLine;

    public GameEndedEvent(
        long seq,
        long sessionId,
        long timestampMs,
        int winner,
        EndReason reason,
        ImmutableArray<Coord> winningLine,
        int totalMoves,
        string? detail = null)
        : base(seq, sessionId, timestampMs)
    {
        Winner = winner;
        Reason = reason;
        _winningLine = CoordArrayHelper.Normalize(winningLine);
        TotalMoves = totalMoves;
        Detail = detail;
    }

    public int Winner { get; init; }

    public EndReason Reason { get; init; }

    public ImmutableArray<Coord> WinningLine
    {
        get => _winningLine;
        init => _winningLine = CoordArrayHelper.Normalize(value);
    }

    public int TotalMoves { get; init; }

    public string? Detail { get; init; }

    public bool Equals(GameEndedEvent? other) =>
        base.Equals(other)
        && Winner == other.Winner
        && Reason == other.Reason
        && CoordArrayHelper.SequenceEqual(_winningLine, other._winningLine)
        && TotalMoves == other.TotalMoves
        && string.Equals(Detail, other.Detail, StringComparison.Ordinal);

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(base.GetHashCode());
        hash.Add(Winner);
        hash.Add(Reason);
        CoordArrayHelper.AddToHashCode(ref hash, _winningLine);
        hash.Add(TotalMoves);
        hash.Add(Detail, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}

/// <summary>
/// Emitted when an active match is terminated early without reaching a game-ending outcome.
/// </summary>
public sealed record GameAbortedEvent(
    long Seq,
    long SessionId,
    long TimestampMs,
    AbortReason AbortReason,
    int TotalMoves) : GameEvent(Seq, SessionId, TimestampMs);
