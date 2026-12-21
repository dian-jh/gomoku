using System.Collections.Concurrent;
using Gomoku.Ai.Managed;
using Gomoku.Core.Application.Actors;
using Gomoku.Core.Application.Controller;
using Gomoku.Core.Application.Events;
using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Tests.Integration;

public sealed class CorePipelineIntegrationTests
{
    private const int BoardSize = Coord.StandardBoardSize;
    private static readonly TimeSpan EventTimeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task AiVsAi_RunMatchToCompletion_ProducesSelfConsistentSummaryAndEventStream()
    {
        var errors = new ConcurrentQueue<(string Source, Exception Ex)>();
        var events = new ConcurrentQueue<GameEvent>();

        await using var controller = new GameController(new Board(), (source, ex) => errors.Enqueue((source, ex)));
        using IDisposable sub = controller.Subscribe(ev => events.Enqueue(ev));
        using var black = new AIActor(SearchStrategyFactory.Create(SearchStrategyKind.Random, seed: 101), "Black-Random");
        using var white = new AIActor(SearchStrategyFactory.Create(SearchStrategyKind.Random, seed: 202), "White-Random");

        MatchSummary summary = await controller.RunMatchToCompletionAsync(black, white);

        Assert.Empty(errors);
        Assert.Equal(ControllerState.Finished, controller.State);
        Assert.True(summary.Reason is EndReason.FiveInARow or EndReason.Draw);
        Assert.Equal(summary.TotalMoves, summary.Moves.Length);
        Assert.Equal(summary.TotalMoves, controller.MoveCount);
        Assert.True(summary.BlackAverageMoveMs >= 0);
        Assert.True(summary.BlackMaxMoveMs >= summary.BlackAverageMoveMs);
        Assert.True(summary.WhiteAverageMoveMs >= 0);
        Assert.True(summary.WhiteMaxMoveMs >= summary.WhiteAverageMoveMs);

        GameEvent[] eventList = [.. events];
        Assert.NotEmpty(eventList);
        Assert.IsType<GameStartedEvent>(eventList[0]);
        var endedEvent = Assert.IsType<GameEndedEvent>(eventList[^1]);

        long expectedSessionId = controller.SessionId;
        long previousSeq = 0;
        foreach (GameEvent ev in eventList)
        {
            Assert.Equal(expectedSessionId, ev.SessionId);
            Assert.True(ev.Seq > previousSeq);
            previousSeq = ev.Seq;
        }

        MoveAppliedEvent[] appliedMoves = [.. eventList.OfType<MoveAppliedEvent>()];
        Assert.Equal(summary.TotalMoves, appliedMoves.Length);

        byte[] reconstructed = new byte[BoardSize * BoardSize];
        for (int i = 0; i < appliedMoves.Length; i++)
        {
            MoveAppliedEvent moveEv = appliedMoves[i];
            int expectedPlayer = (i & 1) == 0 ? 1 : 2;
            Assert.Equal(expectedPlayer, moveEv.Player);
            Assert.Equal(i + 1, moveEv.MoveCount);
            Assert.Equal(summary.Moves[i], moveEv.Move);
            Assert.True(moveEv.Move.IsInBounds(BoardSize));

            int idx = (moveEv.Move.Row * BoardSize) + moveEv.Move.Col;
            Assert.Equal(0, reconstructed[idx]);
            reconstructed[idx] = (byte)moveEv.Player;
        }

        BoardSnapshot finalBoard = controller.GetBoardSnapshot();
        Assert.Equal(reconstructed, finalBoard.Cells.ToArray());

        Assert.Equal(summary.Winner, endedEvent.Winner);
        Assert.Equal(summary.Reason, endedEvent.Reason);
        Assert.Equal(summary.TotalMoves, endedEvent.TotalMoves);

        if (summary.Reason == EndReason.FiveInARow)
        {
            Assert.True(summary.Winner is 1 or 2);
            Assert.True(endedEvent.WinningLine.Length >= 5);
            foreach (Coord coord in endedEvent.WinningLine)
            {
                Assert.Equal(summary.Winner, finalBoard.Cells.Span[(coord.Row * BoardSize) + coord.Col]);
            }
        }
        else
        {
            Assert.Equal(0, summary.Winner);
            Assert.Equal(BoardSize * BoardSize, summary.TotalMoves);
            Assert.Empty(endedEvent.WinningLine);
        }
    }

    [Fact]
    public async Task ConcurrentAiVsAiMatches_RunInParallel_CompleteWithoutSharedStateContention()
    {
        const int matchCount = 8;
        var errors = new ConcurrentQueue<(int MatchIndex, string Source, Exception Ex)>();

        Task<MatchSummary>[] matchTasks = new Task<MatchSummary>[matchCount];
        for (int i = 0; i < matchCount; i++)
        {
            int matchIndex = i;
            matchTasks[i] = Task.Run(async () =>
            {
                await using var controller = new GameController(
                    new Board(),
                    (source, ex) => errors.Enqueue((matchIndex, source, ex)));
                using var black = new AIActor(
                    SearchStrategyFactory.Create(SearchStrategyKind.Random),
                    $"Black-{matchIndex}");
                using var white = new AIActor(
                    SearchStrategyFactory.Create(SearchStrategyKind.Random),
                    $"White-{matchIndex}");

                MatchSummary summary = await controller.RunMatchToCompletionAsync(black, white);
                Assert.Equal(ControllerState.Finished, controller.State);
                Assert.Equal(summary.TotalMoves, controller.MoveCount);
                return summary;
            });
        }

        MatchSummary[] summaries = await Task.WhenAll(matchTasks);

        Assert.Empty(errors);
        Assert.Equal(matchCount, summaries.Length);
        foreach (MatchSummary summary in summaries)
        {
            Assert.True(summary.Reason is EndReason.FiveInARow or EndReason.Draw);
            Assert.Equal(summary.TotalMoves, summary.Moves.Length);
            Assert.True(summary.TotalMoves >= 9);
            Assert.Equal(summary.TotalMoves, summary.Moves.Distinct().Count());
        }
    }

    [Fact]
    public async Task HumanVsAi_FullFlow_SupportsUndoResetAndResign()
    {
        var errors = new ConcurrentQueue<(string Source, Exception Ex)>();
        var events = new ConcurrentQueue<GameEvent>();
        var sync = new Lock();
        var waiters = new List<(Func<GameEvent, bool> Predicate, TaskCompletionSource<GameEvent> Tcs)>();

        await using var controller = new GameController(new Board(), (source, ex) => errors.Enqueue((source, ex)));
        using IDisposable sub = controller.Subscribe(ev =>
        {
            events.Enqueue(ev);
            lock (sync)
            {
                for (int i = waiters.Count - 1; i >= 0; i--)
                {
                    if (waiters[i].Predicate(ev))
                    {
                        waiters[i].Tcs.TrySetResult(ev);
                        waiters.RemoveAt(i);
                    }
                }
            }
        });

        Task<GameEvent> WaitForEventAsync(Func<GameEvent, bool> predicate)
        {
            var tcs = new TaskCompletionSource<GameEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (sync)
            {
                waiters.Add((predicate, tcs));
            }

            return tcs.Task.WaitAsync(EventTimeout);
        }

        var human = new HumanActor("Player");
        using var ai = new AIActor(SearchStrategyFactory.Create(SearchStrategyKind.Random, seed: 303), "RandomAI");

        Task<GameEvent> turn1 = WaitForEventAsync(ev => ev is TurnStartedEvent { Player: 1, MoveCount: 0 });
        long session1 = await controller.StartNewGameAsync(human, ai);
        await turn1;

        Task<GameEvent> turnAfterMove2 = WaitForEventAsync(ev => ev is TurnStartedEvent { Player: 1, MoveCount: 2 });
        await SubmitHumanMoveAsync(human, FindFirstEmptyCell(controller.GetBoardSnapshot()));
        await turnAfterMove2;

        byte[] boardAfterMove2 = controller.GetBoardSnapshot().Cells.ToArray();

        Task<GameEvent> turnAfterMove4 = WaitForEventAsync(ev => ev is TurnStartedEvent { Player: 1, MoveCount: 4 });
        await SubmitHumanMoveAsync(human, FindFirstEmptyCell(controller.GetBoardSnapshot()));
        await turnAfterMove4;

        Task<GameEvent> undoEventTask = WaitForEventAsync(ev => ev is UndoPerformedEvent);
        Task<GameEvent> turnAfterUndo = WaitForEventAsync(ev => ev is TurnStartedEvent { Player: 1, MoveCount: 2 });
        bool undone = await controller.UndoAsync();
        Assert.True(undone);

        var undoEvent = Assert.IsType<UndoPerformedEvent>(await undoEventTask);
        await turnAfterUndo;
        Assert.Equal(2, undoEvent.Steps);
        Assert.Equal(2, controller.MoveCount);
        Assert.Equal(1, controller.CurrentPlayer);
        Assert.Equal(boardAfterMove2, controller.GetBoardSnapshot().Cells.ToArray());

        Task<GameEvent> abortTask = WaitForEventAsync(ev => ev is GameAbortedEvent aborted && aborted.SessionId == session1);
        Task<GameEvent> resetStartTask = WaitForEventAsync(ev => ev is GameStartedEvent { IsReset: true });
        Task<GameEvent> session2Turn1 = WaitForEventAsync(ev => ev is TurnStartedEvent t && t.SessionId == session1 + 1 && t.Player == 1);
        bool reset = await controller.ResetAsync();
        Assert.True(reset);

        var abortedEvent = Assert.IsType<GameAbortedEvent>(await abortTask);
        var startedEvent = Assert.IsType<GameStartedEvent>(await resetStartTask);
        await session2Turn1;
        Assert.Equal(AbortReason.Restarted, abortedEvent.AbortReason);
        Assert.Equal(session1 + 1, startedEvent.SessionId);
        Assert.Equal(0, controller.MoveCount);
        Assert.Equal(ControllerState.Playing, controller.State);

        Task<GameEvent> session2TurnAfterMove2 = WaitForEventAsync(
            ev => ev is TurnStartedEvent t && t.SessionId == startedEvent.SessionId && t.Player == 1 && t.MoveCount == 2);
        await SubmitHumanMoveAsync(human, FindFirstEmptyCell(controller.GetBoardSnapshot()));
        await session2TurnAfterMove2;

        Task<GameEvent> resignEndedTask = WaitForEventAsync(
            ev => ev is GameEndedEvent ended && ended.SessionId == startedEvent.SessionId);
        bool resigned = await controller.ResignAsync(player: 1);
        Assert.True(resigned);

        var endedEvent = Assert.IsType<GameEndedEvent>(await resignEndedTask);
        Assert.Equal(ControllerState.Finished, controller.State);
        Assert.Equal(2, endedEvent.Winner);
        Assert.Equal(EndReason.Resign, endedEvent.Reason);
        Assert.Empty(errors);
    }

    [Fact]
    public async Task MidMatchSubscriptionRecovery_ReplaysEventsAfterSnapshot_MatchesFinalBoard()
    {
        var errors = new ConcurrentQueue<(string Source, Exception Ex)>();
        var reachedSubscribePoint = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumeAfterSubscribe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reachedSnapshotPoint = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumeAfterSnapshot = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int pausedSubscribe = 0;
        int pausedSnapshot = 0;

        await using var controller = new GameController(new Board(), (source, ex) => errors.Enqueue((source, ex)));
        using IDisposable pauseHook = controller.RegisterHook(GameHooks.BeforeMove, async (payload, ctx) =>
        {
            if (payload.MoveCount == 6 && Interlocked.Exchange(ref pausedSubscribe, 1) == 0)
            {
                reachedSubscribePoint.TrySetResult();
                await resumeAfterSubscribe.Task.WaitAsync(ctx.CancellationToken);
            }
            else if (payload.MoveCount == 8 && Interlocked.Exchange(ref pausedSnapshot, 1) == 0)
            {
                reachedSnapshotPoint.TrySetResult();
                await resumeAfterSnapshot.Task.WaitAsync(ctx.CancellationToken);
            }

            return HookResult.Allow;
        });

        using var black = new AIActor(SearchStrategyFactory.Create(SearchStrategyKind.Random, seed: 404), "Black-404");
        using var white = new AIActor(SearchStrategyFactory.Create(SearchStrategyKind.Random, seed: 505), "White-505");

        Task<MatchSummary> matchTask = controller.RunMatchToCompletionAsync(black, white);
        await reachedSubscribePoint.Task.WaitAsync(EventTimeout);

        var bufferedEvents = new ConcurrentQueue<GameEvent>();
        using IDisposable lateSub = controller.Subscribe(ev => bufferedEvents.Enqueue(ev));

        resumeAfterSubscribe.TrySetResult();
        await reachedSnapshotPoint.Task.WaitAsync(EventTimeout);

        ControllerStateSnapshot snapshot = controller.GetStateSnapshot();
        resumeAfterSnapshot.TrySetResult();

        MatchSummary summary = await matchTask.WaitAsync(EventTimeout);

        Assert.Empty(errors);
        Assert.Equal(ControllerState.Playing, snapshot.State);
        Assert.Equal(8, snapshot.Board.MoveCount);

        byte[] reconstructed = snapshot.Board.Cells.ToArray();
        int reconstructedMoveCount = snapshot.Board.MoveCount;
        int discardedCount = 0;
        int replayedMoveCount = 0;
        bool sawGameEnded = false;

        foreach (GameEvent ev in bufferedEvents)
        {
            if (ev.SessionId != snapshot.SessionId)
            {
                continue;
            }

            if (ev.Seq <= snapshot.Seq)
            {
                discardedCount++;
                continue;
            }

            if (ev is MoveAppliedEvent moveEv)
            {
                reconstructed[(moveEv.Move.Row * BoardSize) + moveEv.Move.Col] = (byte)moveEv.Player;
                reconstructedMoveCount = moveEv.MoveCount;
                replayedMoveCount++;
            }
            else if (ev is UndoPerformedEvent undoEv)
            {
                undoEv.Snapshot.Cells.CopyTo(reconstructed);
                reconstructedMoveCount = undoEv.Snapshot.MoveCount;
            }
            else if (ev is GameEndedEvent)
            {
                sawGameEnded = true;
            }
        }

        Assert.True(discardedCount > 0);
        Assert.True(replayedMoveCount > 0);
        Assert.True(sawGameEnded);
        Assert.Equal(summary.TotalMoves, reconstructedMoveCount);
        Assert.Equal(controller.GetBoardSnapshot().Cells.ToArray(), reconstructed);
    }

    [Fact]
    public async Task ExternalPluginComposition_MaxTwoUndosPerMatch_BlocksThirdUndoAndEmitsCustomEvent()
    {
        const int maxUndosPerMatch = 2;
        const string undoBlockedChannel = "plugin:undo_limit_reached";

        var errors = new ConcurrentQueue<(string Source, Exception Ex)>();
        var customPayloads = new ConcurrentQueue<object?>();
        var sync = new Lock();
        var waiters = new List<(Func<GameEvent, bool> Predicate, TaskCompletionSource<GameEvent> Tcs)>();

        await using var controller = new GameController(new Board(), (source, ex) => errors.Enqueue((source, ex)));

        // External plugin state composed purely via Subscribe + RegisterHook + Events.
        int undoCount = 0;
        using IDisposable pluginStreamSub = controller.Subscribe(ev =>
        {
            if (ev is GameStartedEvent)
            {
                Volatile.Write(ref undoCount, 0);
            }
            else if (ev is UndoPerformedEvent)
            {
                Interlocked.Increment(ref undoCount);
            }

            lock (sync)
            {
                for (int i = waiters.Count - 1; i >= 0; i--)
                {
                    if (waiters[i].Predicate(ev))
                    {
                        waiters[i].Tcs.TrySetResult(ev);
                        waiters.RemoveAt(i);
                    }
                }
            }
        });

        using IDisposable pluginHook = controller.RegisterHook(GameHooks.BeforeUndo, (_, ctx) =>
        {
            int currentCount = Volatile.Read(ref undoCount);
            if (currentCount >= maxUndosPerMatch)
            {
                ctx.Events.Emit(undoBlockedChannel, currentCount);
                return ValueTask.FromResult(HookResult.Block("undo_limit_reached"));
            }

            return ValueTask.FromResult(HookResult.Allow);
        });

        using IDisposable customSub = controller.Events.Subscribe(undoBlockedChannel, payload => customPayloads.Enqueue(payload));

        Task<GameEvent> WaitForEventAsync(Func<GameEvent, bool> predicate)
        {
            var tcs = new TaskCompletionSource<GameEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (sync)
            {
                waiters.Add((predicate, tcs));
            }

            return tcs.Task.WaitAsync(EventTimeout);
        }

        var human = new HumanActor("Player");
        using var ai = new AIActor(SearchStrategyFactory.Create(SearchStrategyKind.Random, seed: 606), "RandomAI");

        Task<GameEvent> initialTurn = WaitForEventAsync(ev => ev is TurnStartedEvent { Player: 1, MoveCount: 0 });
        await controller.StartNewGameAsync(human, ai);
        await initialTurn;

        // Play 1 human + 1 AI move, then undo: 1st undo succeeds.
        Task<GameEvent> turnAfterRound1 = WaitForEventAsync(ev => ev is TurnStartedEvent { Player: 1, MoveCount: 2 });
        await SubmitHumanMoveAsync(human, FindFirstEmptyCell(controller.GetBoardSnapshot()));
        await turnAfterRound1;

        Task<GameEvent> turnAfterUndo1 = WaitForEventAsync(ev => ev is TurnStartedEvent { Player: 1, MoveCount: 0 });
        Assert.True(await controller.UndoAsync());
        await turnAfterUndo1;
        Assert.Equal(0, controller.MoveCount);

        // Play 1 human + 1 AI move, then undo: 2nd undo succeeds.
        Task<GameEvent> turnAfterRound2 = WaitForEventAsync(ev => ev is TurnStartedEvent { Player: 1, MoveCount: 2 });
        await SubmitHumanMoveAsync(human, FindFirstEmptyCell(controller.GetBoardSnapshot()));
        await turnAfterRound2;

        Task<GameEvent> turnAfterUndo2 = WaitForEventAsync(ev => ev is TurnStartedEvent { Player: 1, MoveCount: 0 });
        Assert.True(await controller.UndoAsync());
        await turnAfterUndo2;
        Assert.Equal(0, controller.MoveCount);

        // Play 1 human + 1 AI move, then attempt 3rd undo: blocked by plugin.
        Task<GameEvent> turnAfterRound3 = WaitForEventAsync(ev => ev is TurnStartedEvent { Player: 1, MoveCount: 2 });
        await SubmitHumanMoveAsync(human, FindFirstEmptyCell(controller.GetBoardSnapshot()));
        await turnAfterRound3;

        Assert.False(await controller.UndoAsync());
        Assert.Equal(2, controller.MoveCount);
        object? blockedPayload = Assert.Single(customPayloads);
        Assert.Equal(maxUndosPerMatch, blockedPayload);

        // Reset starts a new match and resets the plugin's per-match undo counter.
        Task<GameEvent> newMatchTurn = WaitForEventAsync(ev => ev is TurnStartedEvent { Player: 1, MoveCount: 0 });
        Assert.True(await controller.ResetAsync());
        await newMatchTurn;

        Task<GameEvent> newMatchAfterRound1 = WaitForEventAsync(ev => ev is TurnStartedEvent { Player: 1, MoveCount: 2 });
        await SubmitHumanMoveAsync(human, FindFirstEmptyCell(controller.GetBoardSnapshot()));
        await newMatchAfterRound1;

        Assert.True(await controller.UndoAsync());
        Assert.Equal(0, controller.MoveCount);
        Assert.Empty(errors);
    }

    private static Coord FindFirstEmptyCell(BoardSnapshot snapshot)
    {
        ReadOnlySpan<byte> cells = snapshot.Cells.Span;
        for (int i = 0; i < cells.Length; i++)
        {
            if (cells[i] == 0)
            {
                return new Coord(i / BoardSize, i % BoardSize);
            }
        }

        throw new InvalidOperationException("Expected at least one empty cell on the board.");
    }

    private static async Task SubmitHumanMoveAsync(HumanActor human, Coord coord)
    {
        using var cts = new CancellationTokenSource(EventTimeout);
        while (!human.TrySubmitMove(coord))
        {
            cts.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }
}
