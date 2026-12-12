using Gomoku.Core.Application.Actors;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Ai.Managed;

/// <summary>
/// Baseline managed search engine that selects uniformly at random from all legal empty cells.
/// </summary>
public sealed class RandomSearchEngine : ISearchEngine
{
    private const int BoardSize = Coord.StandardBoardSize;
    private const int CellCount = BoardSize * BoardSize;

    private readonly Random? _seededRandom;

    /// <summary>
    /// Initializes a new <see cref="RandomSearchEngine"/>.
    /// </summary>
    /// <param name="seed">
    /// Optional random seed for deterministic move selection; when <see langword="null"/>,
    /// <see cref="Random.Shared"/> is used for thread-safe non-deterministic selection.
    /// </param>
    public RandomSearchEngine(int? seed = null)
    {
        _seededRandom = seed.HasValue ? new Random(seed.Value) : null;
    }

    /// <inheritdoc />
    public Coord Search(
        ReadOnlySpan<byte> cells,
        int currentPlayer,
        RuleKind rule,
        Coord? lastMove,
        IReadOnlyList<Coord> rejectedMoves,
        int? timeBudgetMs = null,
        Action<SearchProgress>? onProgress = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(rejectedMoves);

        if (cells.Length != CellCount)
        {
            throw new ArgumentException($"Board cell span must contain exactly {CellCount} elements.", nameof(cells));
        }

        Span<bool> rejectedMask = stackalloc bool[CellCount];
        for (int i = 0; i < rejectedMoves.Count; i++)
        {
            Coord rejected = rejectedMoves[i];
            if (rejected.IsInBounds(BoardSize))
            {
                rejectedMask[(rejected.Row * BoardSize) + rejected.Col] = true;
            }
        }

        Span<int> candidates = stackalloc int[CellCount];
        int candidateCount = 0;
        for (int i = 0; i < CellCount; i++)
        {
            if (cells[i] == 0 && !rejectedMask[i])
            {
                candidates[candidateCount++] = i;
            }
        }

        if (candidateCount == 0)
        {
            throw new InvalidOperationException("No legal empty cells are available.");
        }

        int chosenIndex = candidates[(_seededRandom ?? Random.Shared).Next(candidateCount)];
        return new Coord(chosenIndex / BoardSize, chosenIndex % BoardSize);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // No unmanaged resources to release; intentionally idempotent.
    }
}
