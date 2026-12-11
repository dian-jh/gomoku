using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Actors;

/// <summary>
/// Pluggable search backend contract decoupling AI actor scheduling from concrete managed or native search engines.
/// </summary>
public interface ISearchEngine : IDisposable
{
    /// <summary>
    /// Computes the next move for the specified board state.
    /// </summary>
    /// <param name="cells">Read-only 225-byte row-major 15x15 board representation (0 = empty, 1 = black, 2 = white).</param>
    /// <param name="currentPlayer">Active player to move (1 = black, 2 = white).</param>
    /// <param name="rule">Active Gomoku rule variant.</param>
    /// <param name="lastMove">Optional coordinate of the most recent move, or <see langword="null"/> on an empty board.</param>
    /// <param name="rejectedMoves">Coordinates already rejected during the current turn that must be excluded.</param>
    /// <param name="timeBudgetMs">Optional remaining time budget in milliseconds for soft time management, or <see langword="null"/> for untimed search.</param>
    /// <param name="onProgress">Optional callback invoked with incremental search progress updates.</param>
    /// <param name="ct">Cancellation token signaling the search to terminate promptly.</param>
    /// <returns>The chosen 0-based logical coordinate in the 15x15 playable grid.</returns>
    Coord Search(
        ReadOnlySpan<byte> cells,
        int currentPlayer,
        RuleKind rule,
        Coord? lastMove,
        IReadOnlyList<Coord> rejectedMoves,
        int? timeBudgetMs = null,
        Action<SearchProgress>? onProgress = null,
        CancellationToken ct = default);
}
