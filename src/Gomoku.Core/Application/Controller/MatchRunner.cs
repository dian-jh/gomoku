using System.Collections.Immutable;
using Gomoku.Core.Application.Events;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Controller;

/// <summary>
/// Executes a single match on a <see cref="GameController"/> to completion and aggregates per-side move timing statistics.
/// </summary>
internal static class MatchRunner
{
    public static async Task<MatchSummary> RunToCompletionAsync(
        IEventSystem eventSystem,
        Func<ImmutableArray<Coord>> getMoveHistory,
        Func<Action<long>, CancellationToken, Task<long>> startMatchAsync,
        Func<long, Task> abortSessionAsync,
        CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<MatchSummary>(TaskCreationOptions.RunContinuationsAsynchronously);
        double blackTotalMs = 0;
        double blackMaxMs = 0;
        int blackMoves = 0;
        double whiteTotalMs = 0;
        double whiteMaxMs = 0;
        int whiteMoves = 0;
        MatchSummary? pendingSummary = null;

        IDisposable? streamSub = null;
        IDisposable? shutdownSub = null;

        try
        {
            long mySessionId = await startMatchAsync(
                sid =>
                {
                    streamSub = eventSystem.Subscribe(ev =>
                    {
                        if (ev.SessionId != sid)
                        {
                            return;
                        }

                        if (ev is MoveAppliedEvent moveApplied)
                        {
                            if (moveApplied.Player == 1)
                            {
                                blackMoves++;
                                blackTotalMs += moveApplied.ElapsedMs;
                                if (moveApplied.ElapsedMs > blackMaxMs)
                                {
                                    blackMaxMs = moveApplied.ElapsedMs;
                                }
                            }
                            else
                            {
                                whiteMoves++;
                                whiteTotalMs += moveApplied.ElapsedMs;
                                if (moveApplied.ElapsedMs > whiteMaxMs)
                                {
                                    whiteMaxMs = moveApplied.ElapsedMs;
                                }
                            }
                        }
                        else if (ev is GameEndedEvent gameEnded)
                        {
                            pendingSummary = new MatchSummary(
                                gameEnded.Winner,
                                gameEnded.Reason,
                                gameEnded.Detail,
                                gameEnded.TotalMoves,
                                getMoveHistory(),
                                blackMoves > 0 ? blackTotalMs / blackMoves : 0,
                                blackMaxMs,
                                whiteMoves > 0 ? whiteTotalMs / whiteMoves : 0,
                                whiteMaxMs);
                        }
                    });

                    shutdownSub = eventSystem.RegisterHook(GameHooks.GameShutdown, (payload, _) =>
                    {
                        if (payload.SessionId == sid)
                        {
                            if (payload.ShutdownReason == ShutdownReason.Finished && pendingSummary is not null)
                            {
                                tcs.TrySetResult(pendingSummary);
                            }
                            else
                            {
                                tcs.TrySetCanceled();
                            }
                        }

                        return ValueTask.CompletedTask;
                    });
                },
                ct).ConfigureAwait(false);

            try
            {
                return await tcs.Task.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                await abortSessionAsync(mySessionId).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            streamSub?.Dispose();
            shutdownSub?.Dispose();
        }
    }
}
