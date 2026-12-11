using System.Collections.Immutable;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Domain.Board;

/// <summary>
/// Contract for the mutable Gomoku board state.
/// Implementations may use an internal 17x17 sentinel grid, but internal storage layout
/// and indices must never leak across layers; external reads expose only 0..14 coordinates
/// and defensive 225-byte snapshots. Only GameController may mutate the board.
/// </summary>
public interface IBoard
{
    /// <summary>
    /// Gets the total number of moves currently placed on the board (<c>0..225</c>).
    /// </summary>
    int MoveCount { get; }

    /// <summary>
    /// Gets the rule-level natural board status (<see cref="BoardStatus.Playing"/>, win, or draw).
    /// </summary>
    BoardStatus Status { get; }

    /// <summary>
    /// Gets the active rule variant configured for the current board.
    /// </summary>
    RuleKind Rule { get; }

    /// <summary>
    /// Gets the player to move next (<c>1</c> black, <c>2</c> white).
    /// </summary>
    int CurrentPlayer { get; }

    /// <summary>
    /// Gets the 0-based logical coordinate of the most recent move, or <see langword="null"/> on an empty board.
    /// </summary>
    Coord? LastMove { get; }

    /// <summary>
    /// Performs a lightweight pre-check without mutating board state.
    /// Returns <see langword="true"/> only when <see cref="Status"/> is <see cref="BoardStatus.Playing"/>,
    /// <paramref name="coord"/> is in <c>0..14</c>, and the target cell is empty.
    /// </summary>
    bool CanPlaceMove(Coord coord);

    /// <summary>
    /// Places a stone for the current player at <paramref name="coord"/> and evaluates the active rule engine.
    /// Rejects moves once the board has reached a terminal state by returning <see cref="MoveResult.Invalid"/>.
    /// </summary>
    MoveResult PlaceMove(Coord coord);

    /// <summary>
    /// Reverts the most recent move. Returns <see langword="false"/> if the board is empty
    /// or has already reached a terminal state.
    /// </summary>
    bool Undo();

    /// <summary>
    /// Resets the board for a new match under <paramref name="rule"/>, clearing only the playable
    /// 15x15 interior while preserving perimeter sentinels.
    /// </summary>
    void Reset(RuleKind rule = RuleKind.Freestyle);

    /// <summary>
    /// Gets the cell occupancy (<c>0</c> empty, <c>1</c> black, <c>2</c> white) at logical coordinates <c>0..14</c>.
    /// Throws <see cref="ArgumentOutOfRangeException"/> when out of bounds.
    /// </summary>
    byte GetCell(int row, int col);

    /// <summary>
    /// Returns all placed moves in chronological order (including opening moves).
    /// </summary>
    ImmutableArray<Coord> GetMoveHistory();

    /// <summary>
    /// Returns the winning line ordered continuously from one endpoint to the other,
    /// or <see cref="ImmutableArray{T}.Empty"/> when no winning line exists.
    /// </summary>
    ImmutableArray<Coord> GetWinningLine();

    /// <summary>
    /// Exports a thread-safe, storage-agnostic 15x15 read-only snapshot containing a defensive copy of the board.
    /// </summary>
    BoardSnapshot CreateSnapshot();
}
