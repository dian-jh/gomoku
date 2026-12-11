using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Actors;

/// <summary>
/// Unified asynchronous pull contract for any move decision source (human input, local AI, or remote opponent).
/// </summary>
/// <remarks>
/// Every implementation MUST obey all five invariants:
/// <list type="number">
/// <item><description>Stateless per call: decide strictly from the provided <see cref="BoardSnapshot"/> without assuming monotonic board progression across undo or reset.</description></item>
/// <item><description>Read-only snapshot: never mutate <see cref="BoardSnapshot.Cells"/>; the same snapshot is reused across retries within a turn.</description></item>
/// <item><description>Honor <c>rejectedMoves</c>: non-human actors must exclude every coordinate in <c>rejectedMoves</c> from selection.</description></item>
/// <item><description>Cancellation semantics: when <c>ct</c> is canceled, exit promptly and throw an <see cref="OperationCanceledException"/> linked to <c>ct</c>.</description></item>
/// <item><description>Non-cancellation error propagation: never swallow or disguise non-<c>ct</c> failures as cancellation; rethrow so the controller terminates safely with an error.</description></item>
/// </list>
/// </remarks>
public interface IActor
{
    /// <summary>
    /// Display name of the actor for UI, logs, and benchmark reports.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Actor category used by the controller to determine undo and invalid-move retry policies.
    /// </summary>
    ActorType Type { get; }

    /// <summary>
    /// Requests the next move coordinate asynchronously from a read-only board snapshot.
    /// </summary>
    /// <param name="snapshot">Read-only board snapshot for the current turn.</param>
    /// <param name="rejectedMoves">Coordinates already rejected during the current turn that must not be selected again.</param>
    /// <param name="timeBudgetMs">Optional remaining time budget in milliseconds for the current turn, or <see langword="null"/> for untimed play.</param>
    /// <param name="ct">Turn cancellation token combining external cancellation and per-move timeout.</param>
    /// <returns>A 0-based logical coordinate in the 15x15 playable grid.</returns>
    Task<Coord> RequestMoveAsync(
        BoardSnapshot snapshot,
        IReadOnlyList<Coord> rejectedMoves,
        int? timeBudgetMs = null,
        CancellationToken ct = default);
}
