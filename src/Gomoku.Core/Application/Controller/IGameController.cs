using Gomoku.Core.Application.Actors;
using Gomoku.Core.Application.Events;
using Gomoku.Core.Domain.Board;

namespace Gomoku.Core.Application.Controller;

/// <summary>
/// Central match orchestrator and sole authority permitted to mutate board state.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Lifecycle SSOT:</strong> <see cref="State"/> is the single source of truth for whether
/// a match is active or terminated (including resignation, timeout, illegal move forfeit, or error).
/// Callers must never infer match completion solely from board status.
/// </para>
/// <para>
/// <strong>Concurrency &amp; Generation Commit Points:</strong> External control commands
/// (<see cref="StartNewGameAsync"/>, <see cref="ResetAsync"/>, <see cref="UndoAsync"/>,
/// <see cref="ResignAsync"/>, <see cref="RunMatchToCompletionAsync"/>, and
/// <see cref="IAsyncDisposable.DisposeAsync"/>) are serialized, while the turn loop runs on the
/// ThreadPool. Every state-mutating commit from the turn loop validates its loop generation under
/// lock; stale loops exit silently without mutating state or emitting events. Read-only queries are
/// thread-safe and never acquire the command lock.
/// </para>
/// <para>
/// <strong>Ownership:</strong> Following the "whoever creates, disposes" rule, the controller borrows
/// <see cref="IActor"/> instances and never disposes them in <see cref="IAsyncDisposable.DisposeAsync"/>.
/// </para>
/// </remarks>
public interface IGameController : IEventSystem, IAsyncDisposable
{
    /// <summary>
    /// Gets the current controller lifecycle state (SSOT).
    /// </summary>
    ControllerState State { get; }

    /// <summary>
    /// Gets the monotonically increasing identifier of the current match session,
    /// or <c>0</c> before any match has started.
    /// </summary>
    long SessionId { get; }

    /// <summary>
    /// Gets the number of moves currently placed on the board.
    /// </summary>
    int MoveCount { get; }

    /// <summary>
    /// Gets the player whose turn it is to move (<c>1</c> for black, <c>2</c> for white).
    /// </summary>
    int CurrentPlayer { get; }

    /// <summary>
    /// Captures a thread-safe, storage-agnostic 15x15 snapshot of the current board state.
    /// </summary>
    /// <returns>An immutable <see cref="BoardSnapshot"/>.</returns>
    BoardSnapshot GetBoardSnapshot();

    /// <summary>
    /// Captures a consistent read-only snapshot of the controller state, sampling the event sequence
    /// number first so subscribers can deduplicate buffered events with <c>seq &lt;= snapshot.Seq</c>.
    /// </summary>
    /// <returns>An immutable <see cref="ControllerStateSnapshot"/>.</returns>
    ControllerStateSnapshot GetStateSnapshot();

    /// <summary>
    /// Starts a new match with the specified actors and optional configuration, aborting any active match.
    /// </summary>
    /// <param name="black">Borrowed actor controlling black stones.</param>
    /// <param name="white">Borrowed actor controlling white stones.</param>
    /// <param name="config">Optional match configuration; defaults to <see cref="MatchConfig"/> defaults when <see langword="null"/>.</param>
    /// <returns>The newly assigned session identifier.</returns>
    Task<long> StartNewGameAsync(IActor black, IActor white, MatchConfig? config = null);

    /// <summary>
    /// Restarts the match using the previously bound actors and configuration.
    /// </summary>
    /// <returns><see langword="true"/> if a match was restarted; <see langword="false"/> if the controller is idle.</returns>
    Task<bool> ResetAsync();

    /// <summary>
    /// Reverts the last move or turn pair according to the active undo policy while preserving the session identifier.
    /// </summary>
    /// <returns><see langword="true"/> if undo succeeded; otherwise <see langword="false"/>.</returns>
    Task<bool> UndoAsync();

    /// <summary>
    /// Forfeits the active match on behalf of the specified player.
    /// </summary>
    /// <param name="player">Resigning player (<c>1</c> for black, <c>2</c> for white).</param>
    /// <returns><see langword="true"/> if resignation transitioned the match to <see cref="ControllerState.Finished"/>; otherwise <see langword="false"/>.</returns>
    Task<bool> ResignAsync(int player);

    /// <summary>
    /// Starts a match and asynchronously awaits its completion, returning structured outcome and timing statistics.
    /// </summary>
    /// <param name="black">Borrowed actor controlling black stones.</param>
    /// <param name="white">Borrowed actor controlling white stones.</param>
    /// <param name="config">Optional match configuration; defaults to <see cref="MatchConfig"/> defaults when <see langword="null"/>.</param>
    /// <param name="ct">Cancellation token used to abort the match externally.</param>
    /// <returns>A <see cref="MatchSummary"/> describing the completed match.</returns>
    Task<MatchSummary> RunMatchToCompletionAsync(
        IActor black,
        IActor white,
        MatchConfig? config = null,
        CancellationToken ct = default);
}
