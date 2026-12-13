using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Actors;

/// <summary>
/// Stack-allocated parameter bundle passed to <see cref="ISearchEngine.Search(in SearchRequest)"/>.
/// </summary>
public readonly ref struct SearchRequest
{
    public SearchRequest(
        ReadOnlySpan<byte> cells,
        int currentPlayer,
        int moveCount,
        RuleKind rule,
        Coord? lastMove,
        IReadOnlyList<Coord> rejectedMoves,
        int? timeBudgetMs = null,
        Action<SearchProgress>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        Cells = cells;
        CurrentPlayer = currentPlayer;
        MoveCount = moveCount;
        Rule = rule;
        LastMove = lastMove;
        RejectedMoves = rejectedMoves;
        TimeBudgetMs = timeBudgetMs;
        OnProgress = onProgress;
        CancellationToken = cancellationToken;
    }

    /// <summary>
    /// Gets the read-only 225-byte row-major 15x15 board representation (0 = empty, 1 = black, 2 = white).
    /// </summary>
    public ReadOnlySpan<byte> Cells { get; }

    /// <summary>
    /// Gets the active player to move (1 = black, 2 = white).
    /// </summary>
    public int CurrentPlayer { get; }

    /// <summary>
    /// Gets the number of stones currently on the board (0..225).
    /// </summary>
    public int MoveCount { get; }

    /// <summary>
    /// Gets the active Gomoku rule variant.
    /// </summary>
    public RuleKind Rule { get; }

    /// <summary>
    /// Gets the coordinate of the most recent move, or <see langword="null"/> on an empty board.
    /// </summary>
    public Coord? LastMove { get; }

    /// <summary>
    /// Gets coordinates already rejected during the current turn that must be excluded.
    /// </summary>
    public IReadOnlyList<Coord> RejectedMoves { get; }

    /// <summary>
    /// Gets the optional remaining time budget in milliseconds for soft time management, or <see langword="null"/> for untimed search.
    /// </summary>
    public int? TimeBudgetMs { get; }

    /// <summary>
    /// Gets the optional callback invoked with incremental search progress updates.
    /// </summary>
    public Action<SearchProgress>? OnProgress { get; }

    /// <summary>
    /// Gets the cancellation token signaling the search to terminate promptly.
    /// </summary>
    public CancellationToken CancellationToken { get; }
}
