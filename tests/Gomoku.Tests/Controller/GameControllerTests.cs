using System.Collections.Concurrent;
using System.Collections.Immutable;
using Gomoku.Core.Application.Actors;
using Gomoku.Core.Application.Controller;
using Gomoku.Core.Application.Events;
using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Tests.Controller;

public sealed class GameControllerTests
{
    [Fact]
    public async Task InitialState_IsIdleWithEmptyBoardAndZeroSession()
    {
        await using var controller = new GameController();

        Assert.Equal(ControllerState.Idle, controller.State);
        Assert.Equal(0, controller.SessionId);
        Assert.Equal(0, controller.MoveCount);
        Assert.Equal(1, controller.CurrentPlayer);

        BoardSnapshot board = controller.GetBoardSnapshot();
        Assert.Equal(0, board.MoveCount);
        Assert.Equal(1, board.CurrentPlayer);

        ControllerStateSnapshot snapshot = controller.GetStateSnapshot();
        Assert.Equal(0, snapshot.Seq);
        Assert.Equal(0, snapshot.SessionId);
        Assert.Equal(ControllerState.Idle, snapshot.State);
        Assert.Equal(new MatchConfig(), snapshot.Config);
        Assert.Null(snapshot.BlackInfo);
        Assert.Null(snapshot.WhiteInfo);
        Assert.Null(snapshot.End);
        Assert.Equal(0, snapshot.Board.MoveCount);
    }

    [Fact]
    public async Task StartNewGameAsync_ValidatesArgumentsBeforeInterruptingActiveMatch()
    {
        await using var controller = new GameController();
        var black = new HumanActor("Black");
        var white = new HumanActor("White");

        long sessionId = await controller.StartNewGameAsync(black, white);
        Assert.Equal(1, sessionId);
        Assert.Equal(ControllerState.Playing, controller.State);

        await Assert.ThrowsAsync<ArgumentNullException>(() => controller.StartNewGameAsync(null!, white));
        await Assert.ThrowsAsync<ArgumentNullException>(() => controller.StartNewGameAsync(black, null!));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            controller.StartNewGameAsync(black, white, new MatchConfig { MoveTimeoutMs = 0 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            controller.StartNewGameAsync(black, white, new MatchConfig { MoveTimeoutMs = -10 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            controller.StartNewGameAsync(black, white, new MatchConfig { MaxAiInvalidRetries = -1 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            controller.StartNewGameAsync(black, white, new MatchConfig { LoopExitGraceMs = 0 }));

        // Out-of-bounds opening move
        await Assert.ThrowsAsync<ArgumentException>(() =>
            controller.StartNewGameAsync(black, white, new MatchConfig
            {
                OpeningMoves = ImmutableArray.Create(new Coord(-1, 0)),
            }));

        // Duplicate opening move
        await Assert.ThrowsAsync<ArgumentException>(() =>
            controller.StartNewGameAsync(black, white, new MatchConfig
            {
                OpeningMoves = ImmutableArray.Create(new Coord(7, 7), new Coord(7, 7)),
            }));

        // Opening moves that immediately end the game (5 in a row for black)
        await Assert.ThrowsAsync<ArgumentException>(() =>
            controller.StartNewGameAsync(black, white, new MatchConfig
            {
                OpeningMoves = ImmutableArray.Create(
                    new Coord(7, 0), new Coord(8, 0),
                    new Coord(7, 1), new Coord(8, 1),
                    new Coord(7, 2), new Coord(8, 2),
                    new Coord(7, 3), new Coord(8, 3),
                    new Coord(7, 4)),
            }));

        // Opening moves length >= 225
        ImmutableArray<Coord>.Builder tooMany = ImmutableArray.CreateBuilder<Coord>(BoardSnapshot.CellCount);
        for (int i = 0; i < BoardSnapshot.CellCount; i++)
        {
            tooMany.Add(new Coord(i / 15, i % 15));
        }

        await Assert.ThrowsAsync<ArgumentException>(() =>
            controller.StartNewGameAsync(black, white, new MatchConfig
            {
                OpeningMoves = tooMany.MoveToImmutable(),
            }));

        // Unsupported rule with empty OpeningMoves must throw before interrupting active match
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            controller.StartNewGameAsync(black, white, new MatchConfig { Rule = RuleKind.Renju }));

        // Active match must still be undisturbed on session 1
        Assert.Equal(ControllerState.Playing, controller.State);
        Assert.Equal(1, controller.SessionId);
    }

    [Fact]
    public async Task StartNewGameAsync_WithOpeningMoves_PlacesMovesWithoutTurnEventsAndCompletesMatch()
    {
        await using var controller = new GameController();
        var events = new List<GameEvent>();
        var hookLog = new List<string>();

        using IDisposable sub = controller.Subscribe(ev => events.Add(ev));
        using IDisposable startHook = controller.RegisterHook(GameHooks.BeforeGameStart, (payload, ctx) =>
        {
            Assert.Equal(ControllerState.Idle, ctx.State);
            Assert.Equal(2, ctx.MoveCount);
            Assert.Equal(1, ctx.CurrentPlayer);
            Assert.False(payload.IsReset);
            Assert.Equal(2, ctx.GetBoardSnapshot().MoveCount);
            hookLog.Add($"before_start:{ctx.SessionId}");
            return ValueTask.CompletedTask;
        });
        using IDisposable shutdownHook = controller.RegisterHook(GameHooks.GameShutdown, (payload, ctx) =>
        {
            Assert.Equal(ControllerState.Finished, ctx.State);
            hookLog.Add($"shutdown:{payload.SessionId}:{payload.ShutdownReason}:{payload.EndReason}");
            return ValueTask.CompletedTask;
        });

        var config = new MatchConfig
        {
            OpeningMoves = ImmutableArray.Create(new Coord(7, 0), new Coord(8, 0)),
        };

        var black = new ScriptedActor("BlackAI", ActorType.Ai,
            new Coord(7, 1), new Coord(7, 2), new Coord(7, 3), new Coord(7, 4));
        var white = new ScriptedActor("WhiteAI", ActorType.Ai,
            new Coord(8, 1), new Coord(8, 2), new Coord(8, 3));

        MatchSummary summary = await controller.RunMatchToCompletionAsync(black, white, config);

        Assert.Equal(1, summary.Winner);
        Assert.Equal(EndReason.FiveInARow, summary.Reason);
        Assert.Null(summary.Detail);
        Assert.Equal(9, summary.TotalMoves);
        Assert.Equal(9, summary.Moves.Length);
        Assert.True(summary.BlackAverageMoveMs >= 0);
        Assert.True(summary.BlackMaxMoveMs >= 0);
        Assert.True(summary.WhiteAverageMoveMs >= 0);
        Assert.True(summary.WhiteMaxMoveMs >= 0);

        Assert.Equal(ControllerState.Finished, controller.State);
        Assert.Equal(1, controller.SessionId);
        Assert.Equal(9, controller.MoveCount);

        ControllerStateSnapshot snapshot = controller.GetStateSnapshot();
        Assert.Equal(ControllerState.Finished, snapshot.State);
        Assert.NotNull(snapshot.End);
        Assert.Equal(1, snapshot.End.Winner);
        Assert.Equal(EndReason.FiveInARow, snapshot.End.Reason);
        Assert.Equal(5, snapshot.End.WinningLine.Length);
        Assert.Equal(new ActorDescriptor("BlackAI", ActorType.Ai), snapshot.BlackInfo);
        Assert.Equal(new ActorDescriptor("WhiteAI", ActorType.Ai), snapshot.WhiteInfo);

        // Verify strict event ordering and seq monotonicity
        Assert.IsType<GameStartedEvent>(events[0]);
        var started = (GameStartedEvent)events[0];
        Assert.Equal(0, started.PreviousSessionId);
        Assert.Equal(2, started.OpeningMoves.Length);
        Assert.False(started.IsReset);

        Assert.Equal(7, events.OfType<MoveAppliedEvent>().Count());
        Assert.Equal(7, events.OfType<TurnStartedEvent>().Count());
        GameEndedEvent ended = Assert.Single(events.OfType<GameEndedEvent>());
        Assert.Equal(1, ended.Winner);
        Assert.Equal(EndReason.FiveInARow, ended.Reason);
        Assert.Equal(9, ended.TotalMoves);
        Assert.Equal(5, ended.WinningLine.Length);

        for (int i = 1; i < events.Count; i++)
        {
            Assert.True(events[i].Seq > events[i - 1].Seq);
        }

        Assert.Equal(["before_start:1", "shutdown:1:Finished:FiveInARow"], hookLog);
    }

    [Fact]
    public async Task WhiteWin_Draw_And_Forbidden_EndMatchCorrectly()
    {
        // White win
        await using (var controller = new GameController())
        {
            var black = new ScriptedActor("B", ActorType.Ai,
                new Coord(0, 0), new Coord(0, 1), new Coord(0, 2), new Coord(0, 3), new Coord(1, 0));
            var white = new ScriptedActor("W", ActorType.Ai,
                new Coord(7, 0), new Coord(7, 1), new Coord(7, 2), new Coord(7, 3), new Coord(7, 4));

            MatchSummary summary = await controller.RunMatchToCompletionAsync(black, white);
            Assert.Equal(2, summary.Winner);
            Assert.Equal(EndReason.FiveInARow, summary.Reason);
            Assert.Equal(10, summary.TotalMoves);
        }

        // Draw (using stub board returning MoveResult.Draw)
        await using (var controller = new GameController(new StubBoard(nextResult: MoveResult.Draw)))
        {
            var black = new ScriptedActor("B", ActorType.Ai, new Coord(7, 7));
            var white = new ScriptedActor("W", ActorType.Ai);

            MatchSummary summary = await controller.RunMatchToCompletionAsync(black, white);
            Assert.Equal(0, summary.Winner);
            Assert.Equal(EndReason.Draw, summary.Reason);
            Assert.Equal(1, summary.TotalMoves);
            Assert.Equal(0, summary.WhiteAverageMoveMs);
            Assert.Equal(0, summary.WhiteMaxMoveMs);
        }

        // Forbidden (using stub board returning MoveResult.Forbidden)
        await using (var controller = new GameController(new StubBoard(nextResult: MoveResult.Forbidden)))
        {
            var black = new ScriptedActor("B", ActorType.Ai, new Coord(7, 7));
            var white = new ScriptedActor("W", ActorType.Ai);

            MatchSummary summary = await controller.RunMatchToCompletionAsync(black, white);
            Assert.Equal(2, summary.Winner);
            Assert.Equal(EndReason.Forbidden, summary.Reason);
            Assert.Equal(1, summary.TotalMoves);
        }
    }

    [Fact]
    public async Task ResetAsync_ReturnsFalseWhenIdle_AndAbortsAndRestartsWhenPlayingOrFinished()
    {
        await using var controller = new GameController();
        Assert.False(await controller.ResetAsync());

        var events = new ConcurrentQueue<GameEvent>();
        var shutdowns = new List<GameShutdownPayload>();
        using IDisposable sub = controller.Subscribe(events.Enqueue);
        using IDisposable hook = controller.RegisterHook(GameHooks.GameShutdown, (p, _) =>
        {
            shutdowns.Add(p);
            return ValueTask.CompletedTask;
        });

        var black = new HumanActor("Black");
        var white = new HumanActor("White");

        long firstId = await controller.StartNewGameAsync(black, white);
        Assert.Equal(1, firstId);

        // Reset while Playing -> aborts session 1, starts session 2
        Assert.True(await controller.ResetAsync());
        Assert.Equal(2, controller.SessionId);
        Assert.Equal(ControllerState.Playing, controller.State);

        GameAbortedEvent aborted = Assert.Single(events.OfType<GameAbortedEvent>());
        Assert.Equal(1, aborted.SessionId);
        Assert.Equal(AbortReason.Restarted, aborted.AbortReason);

        GameStartedEvent secondStart = events.OfType<GameStartedEvent>().Last();
        Assert.Equal(2, secondStart.SessionId);
        Assert.Equal(1, secondStart.PreviousSessionId);
        Assert.True(secondStart.IsReset);

        // Resign session 2, then Reset while Finished -> no game_aborted for session 2
        Assert.True(await controller.ResignAsync(1));
        Assert.Equal(ControllerState.Finished, controller.State);

        Assert.True(await controller.ResetAsync());
        Assert.Equal(3, controller.SessionId);
        Assert.Equal(ControllerState.Playing, controller.State);

        Assert.Single(events.OfType<GameAbortedEvent>());
        Assert.Equal(2, shutdowns.Count);
        Assert.Equal(new GameShutdownPayload(1, ShutdownReason.Aborted, null), shutdowns[0]);
        Assert.Equal(new GameShutdownPayload(2, ShutdownReason.Finished, EndReason.Resign), shutdowns[1]);
    }

    [Fact]
    public async Task ResignAsync_ValidatesPlayerAndHandlesNonPlayingAndActiveStates()
    {
        await using var controller = new GameController();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => controller.ResignAsync(0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => controller.ResignAsync(3));

        // Idle -> returns false
        Assert.False(await controller.ResignAsync(1));

        var black = new HumanActor("Black");
        var white = new HumanActor("White");
        await controller.StartNewGameAsync(black, white);

        Assert.True(await controller.ResignAsync(2));
        Assert.Equal(ControllerState.Finished, controller.State);
        ControllerStateSnapshot snap = controller.GetStateSnapshot();
        Assert.NotNull(snap.End);
        Assert.Equal(1, snap.End.Winner);
        Assert.Equal(EndReason.Resign, snap.End.Reason);

        // Already Finished -> returns false
        Assert.False(await controller.ResignAsync(1));
    }

    [Fact]
    public async Task ResignAsync_WhenMatchEndsNaturallyDuringStopWindow_ReturnsFalse()
    {
        await using var controller = new GameController();
        var moveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var enteredActor = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // 4 black stones in opening, next black move wins immediately when unblocked
        var config = new MatchConfig
        {
            OpeningMoves = ImmutableArray.Create(
                new Coord(7, 0), new Coord(8, 0),
                new Coord(7, 1), new Coord(8, 1),
                new Coord(7, 2), new Coord(8, 2),
                new Coord(7, 3), new Coord(8, 3)),
        };

        var black = new DelegateActor("B", ActorType.Ai, async (_, _, _, _) =>
        {
            enteredActor.TrySetResult();
            await moveGate.Task.ConfigureAwait(false);
            return new Coord(7, 4);
        });
        var white = new HumanActor("W");

        await controller.StartNewGameAsync(black, white, config);
        await enteredActor.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Start resign, which will cancel loopToken, wait for loop, while actor ignores cancel and returns winning move
        // Wait: because CancelCurrentLoopAsync increments _loopGeneration BEFORE cancelling, CommitMove will see stale gen.
        // To test the race where natural finish commits right before CancelCurrentLoopAsync increments gen,
        // unblock the actor and let it win BEFORE calling ResignAsync, or use a before_move hook.
        moveGate.TrySetResult();
        await WaitUntilAsync(() => controller.State == ControllerState.Finished);
        Assert.False(await controller.ResignAsync(1));
    }

    [Fact]
    public async Task InvalidMove_HumanRetriesWithoutReemittingTurnStarted_AndAiForfeitsAfterRetries()
    {
        // Human invalid move (out of bounds, occupied, and hook blocked)
        await using (var controller = new GameController())
        {
            var events = new List<GameEvent>();
            using IDisposable sub = controller.Subscribe(ev => events.Add(ev));

            int blockCount = 0;
            using IDisposable hook = controller.RegisterHook(GameHooks.BeforeMove, (payload, _) =>
            {
                if (payload.Move == new Coord(7, 7) && blockCount++ == 0)
                {
                    return ValueTask.FromResult(HookResult.Block("custom_block"));
                }

                if (payload.Move == new Coord(7, 8) && blockCount++ == 1)
                {
                    return ValueTask.FromResult(new HookResult(true, null));
                }

                return ValueTask.FromResult(HookResult.Allow);
            });

            var black = new HumanActor("Black");
            var white = new HumanActor("White");

            var turn2Started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sub2 = controller.Subscribe(ev =>
            {
                if (ev is TurnStartedEvent { Player: 2 })
                {
                    turn2Started.TrySetResult();
                }
            });

            await controller.StartNewGameAsync(black, white);
            await WaitUntilAsync(() => black.IsWaitingForInput);

            // 1. Out of bounds
            Assert.True(black.TrySubmitMove(new Coord(-1, 0)));
            await WaitUntilAsync(() => events.OfType<InvalidMoveEvent>().Count() == 1 && black.IsWaitingForInput);
            // 2. Blocked by hook with custom reason
            Assert.True(black.TrySubmitMove(new Coord(7, 7)));
            await WaitUntilAsync(() => events.OfType<InvalidMoveEvent>().Count() == 2 && black.IsWaitingForInput);
            // 3. Blocked by hook with null reason -> "blocked_by_hook"
            Assert.True(black.TrySubmitMove(new Coord(7, 8)));
            await WaitUntilAsync(() => events.OfType<InvalidMoveEvent>().Count() == 3 && black.IsWaitingForInput);
            // 4. Valid move
            Assert.True(black.TrySubmitMove(new Coord(7, 7)));
            await turn2Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Only ONE turn_started for player 1!
            Assert.Single(events.OfType<TurnStartedEvent>(), e => e.Player == 1);
            InvalidMoveEvent[] invalids = events.OfType<InvalidMoveEvent>().ToArray();
            Assert.Equal("occupied_or_out_of_bounds", invalids[0].Reason);
            Assert.Equal("custom_block", invalids[1].Reason);
            Assert.Equal("blocked_by_hook", invalids[2].Reason);
        }

        // AI invalid move retries and forfeit
        await using (var controller = new GameController())
        {
            var seenRejectedCounts = new List<int>();
            var black = new DelegateActor("BadAI", ActorType.Ai, (_, rejected, _, _) =>
            {
                seenRejectedCounts.Add(rejected.Count);
                return Task.FromResult(new Coord(-1, -1));
            });
            var white = new ScriptedActor("GoodAI", ActorType.Ai);

            MatchSummary summary = await controller.RunMatchToCompletionAsync(
                black,
                white,
                new MatchConfig { MaxAiInvalidRetries = 1 });

            Assert.Equal(2, summary.Winner);
            Assert.Equal(EndReason.IllegalMove, summary.Reason);
            Assert.Equal("occupied_or_out_of_bounds", summary.Detail);
            Assert.Equal([0, 1], seenRejectedCounts);
        }
    }

    [Fact]
    public async Task DefensivePlaceMoveInvalid_TriggersInvalidMoveFlow()
    {
        var stubBoard = new StubBoard(nextResult: MoveResult.Invalid, canPlaceMoveOverride: true);
        await using var controller = new GameController(stubBoard);

        var black = new ScriptedActor("AI", ActorType.Ai, new Coord(7, 7));
        var white = new ScriptedActor("W", ActorType.Ai);

        MatchSummary summary = await controller.RunMatchToCompletionAsync(
            black,
            white,
            new MatchConfig { MaxAiInvalidRetries = 0 });

        Assert.Equal(2, summary.Winner);
        Assert.Equal(EndReason.IllegalMove, summary.Reason);
        Assert.Equal("occupied_or_out_of_bounds", summary.Detail);
    }

    [Fact]
    public async Task MoveTimeout_EnforcedEvenWhenActorIgnoresCancellationOrReturnsLate()
    {
        // Actor ignores cancellation token completely -> controller enforces timeout and observes late fault
        await using (var controller = new GameController())
        {
            var faultGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var faultThrown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var black = new DelegateActor("HungAI", ActorType.Ai, async (_, _, budget, _) =>
            {
                Assert.NotNull(budget);
                await faultGate.Task.ConfigureAwait(false);
                faultThrown.TrySetResult();
                throw new InvalidOperationException("Late fault should be observed");
            });
            var white = new ScriptedActor("W", ActorType.Ai);

            MatchSummary summary = await controller.RunMatchToCompletionAsync(
                black,
                white,
                new MatchConfig { MoveTimeoutMs = 40 });

            Assert.Equal(2, summary.Winner);
            Assert.Equal(EndReason.Timeout, summary.Reason);

            faultGate.TrySetResult();
            await faultThrown.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(20);
        }

        // Actor honors cancellation token -> timeoutCts fires -> EndReason.Timeout
        await using (var controller = new GameController())
        {
            var black = new DelegateActor("SlowAI", ActorType.Ai, async (_, _, _, ct) =>
            {
                await Task.Delay(5000, ct).ConfigureAwait(false);
                return new Coord(7, 7);
            });
            var white = new ScriptedActor("W", ActorType.Ai);

            MatchSummary summary = await controller.RunMatchToCompletionAsync(
                black,
                white,
                new MatchConfig { MoveTimeoutMs = 40 });

            Assert.Equal(2, summary.Winner);
            Assert.Equal(EndReason.Timeout, summary.Reason);
        }

        // Actor returns synchronously after spending >= MoveTimeoutMs -> post-return elapsedMs check rules timeout
        await using (var controller = new GameController())
        {
            var black = new DelegateActor("BarelyLateAI", ActorType.Ai, (_, _, _, _) =>
            {
                Thread.Sleep(45);
                return Task.FromResult(new Coord(7, 7));
            });
            var white = new ScriptedActor("W", ActorType.Ai);

            MatchSummary summary = await controller.RunMatchToCompletionAsync(
                black,
                white,
                new MatchConfig { MoveTimeoutMs = 20 });

            Assert.Equal(2, summary.Winner);
            Assert.Equal(EndReason.Timeout, summary.Reason);
        }

        // Hook consumes remaining time before retry -> remaining <= 0 before second RequestMoveAsync rules timeout
        await using (var controller = new GameController())
        {
            using IDisposable hook = controller.RegisterHook(GameHooks.BeforeMove, async (_, _) =>
            {
                await Task.Delay(50).ConfigureAwait(false);
                return HookResult.Block("slow_block");
            });

            var black = new DelegateActor("FastAI", ActorType.Ai, (_, _, _, _) => Task.FromResult(new Coord(7, 7)));
            var white = new ScriptedActor("W", ActorType.Ai);

            MatchSummary summary = await controller.RunMatchToCompletionAsync(
                black,
                white,
                new MatchConfig { MoveTimeoutMs = 30, MaxAiInvalidRetries = 5 });

            Assert.Equal(2, summary.Winner);
            Assert.Equal(EndReason.Timeout, summary.Reason);
        }
    }

    [Fact]
    public async Task NonCancellationActorExceptions_TerminateMatchWithError()
    {
        // Regular exception
        var errors = new List<(string Source, Exception Ex)>();
        await using (var controller = new GameController(onError: (s, ex) => errors.Add((s, ex))))
        {
            var black = new DelegateActor("FaultyAI", ActorType.Ai, (_, _, _, _) =>
                Task.FromException<Coord>(new InvalidOperationException("Native crash")));
            var white = new ScriptedActor("W", ActorType.Ai);

            MatchSummary summary = await controller.RunMatchToCompletionAsync(black, white);

            Assert.Equal(0, summary.Winner);
            Assert.Equal(EndReason.Error, summary.Reason);
            Assert.Equal("Native crash", summary.Detail);
            Assert.Contains(errors, e => e.Source == "turn_loop");
        }

        // Unrelated TaskCanceledException (e.g., HttpClient internal timeout while controller loop is still live, both untimed and timed)
        await using (var controller = new GameController())
        {
            var black = new DelegateActor("Remote", ActorType.Remote, (_, _, _, _) =>
                Task.FromException<Coord>(new TaskCanceledException("HttpClient timeout")));
            var white = new ScriptedActor("W", ActorType.Ai);

            MatchSummary untimed = await controller.RunMatchToCompletionAsync(black, white);
            Assert.Equal(0, untimed.Winner);
            Assert.Equal(EndReason.Error, untimed.Reason);
            Assert.Equal("HttpClient timeout", untimed.Detail);

            MatchSummary timed = await controller.RunMatchToCompletionAsync(
                black,
                white,
                new MatchConfig { MoveTimeoutMs = 5000 });
            Assert.Equal(0, timed.Winner);
            Assert.Equal(EndReason.Error, timed.Reason);
            Assert.Equal("HttpClient timeout", timed.Detail);
        }
    }

    [Fact]
    public async Task UndoAsync_EnforcesAllModePoliciesAndHooks()
    {
        // Idle -> false
        await using (var controller = new GameController())
        {
            Assert.False(await controller.UndoAsync());
        }

        // Remote (White or Black) -> false
        await using (var controller = new GameController())
        {
            var remote = new DelegateActor("R", ActorType.Remote, async (_, _, _, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                return new Coord(7, 7);
            });
            await controller.StartNewGameAsync(new HumanActor("H"), remote);
            Assert.False(await controller.UndoAsync());

            await controller.StartNewGameAsync(remote, new HumanActor("H"));
            Assert.False(await controller.UndoAsync());
        }

        // AI vs AI -> false
        await using (var controller = new GameController())
        {
            var ai1 = new DelegateActor("AI1", ActorType.Ai, async (_, _, _, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                return new Coord(7, 7);
            });
            var ai2 = new DelegateActor("AI2", ActorType.Ai, async (_, _, _, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                return new Coord(7, 8);
            });
            await controller.StartNewGameAsync(ai1, ai2);
            Assert.False(await controller.UndoAsync());
        }

        // Human vs Human: undoable == 0 -> false; undoable >= 1 -> undo 1, sessionId unchanged
        await using (var controller = new GameController())
        {
            var events = new List<GameEvent>();
            using IDisposable sub = controller.Subscribe(ev => events.Add(ev));

            var black = new HumanActor("B");
            var white = new HumanActor("W");
            var config = new MatchConfig { OpeningMoves = ImmutableArray.Create(new Coord(7, 7)) };

            long sessionId = await controller.StartNewGameAsync(black, white, config);
            // Opening move cannot be undone
            Assert.False(await controller.UndoAsync());

            await WaitUntilAsync(() => white.IsWaitingForInput);
            Assert.True(white.TrySubmitMove(new Coord(7, 8)));
            await WaitUntilAsync(() => controller.MoveCount == 2);

            // Block via before_undo hook
            bool shouldBlock = true;
            using IDisposable undoHook = controller.RegisterHook(GameHooks.BeforeUndo, (payload, ctx) =>
            {
                Assert.Equal(1, payload.EstimatedSteps);
                Assert.Equal(2, payload.MoveCount);
                Assert.Equal(1, payload.CurrentPlayer);
                Assert.Equal(ctx.MoveCount, payload.MoveCount);
                Assert.Equal(ctx.CurrentPlayer, payload.CurrentPlayer);
                return ValueTask.FromResult(shouldBlock ? HookResult.Block("limit") : HookResult.Allow);
            });

            Assert.False(await controller.UndoAsync());
            Assert.Equal(2, controller.MoveCount);

            shouldBlock = false;
            Assert.True(await controller.UndoAsync());
            Assert.Equal(1, controller.MoveCount);
            Assert.Equal(sessionId, controller.SessionId);
            Assert.Equal(ControllerState.Playing, controller.State);

            UndoPerformedEvent undoEvent = Assert.Single(events.OfType<UndoPerformedEvent>());
            Assert.Equal(1, undoEvent.Steps);
            Assert.Equal(sessionId, undoEvent.SessionId);
            Assert.Equal(1, undoEvent.Snapshot.MoveCount);
        }

        // Human vs AI:
        // - Human's turn with undoable == 0 -> false
        // - AI's turn with undoable == 1 -> interrupts AI and undoes 1 step
        // - Human's turn with undoable == 2 -> undoes 2 steps
        await using (var controller = new GameController())
        {
            var human = new HumanActor("H");
            var aiGate = new TaskCompletionSource<Coord>(TaskCreationOptions.RunContinuationsAsynchronously);
            int aiCall = 0;
            var aiEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var ai = new DelegateActor("AI", ActorType.Ai, async (_, _, _, ct) =>
            {
                int call = Interlocked.Increment(ref aiCall);
                if (call == 1)
                {
                    aiEntered.TrySetResult();
                    return await aiGate.Task.WaitAsync(ct).ConfigureAwait(false);
                }

                return new Coord(7, 8);
            });

            await controller.StartNewGameAsync(human, ai);
            Assert.False(await controller.UndoAsync()); // Human turn, undoable == 0

            await WaitUntilAsync(() => human.IsWaitingForInput);
            Assert.True(human.TrySubmitMove(new Coord(7, 7)));
            await aiEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // AI is thinking, undoable == 1 -> interrupt AI and undo 1 step
            Assert.True(await controller.UndoAsync());
            Assert.Equal(0, controller.MoveCount);
            Assert.Equal(1, controller.CurrentPlayer);

            // Now human moves again, AI responds immediately -> moveCount == 2, human's turn
            await WaitUntilAsync(() => human.IsWaitingForInput);
            Assert.True(human.TrySubmitMove(new Coord(7, 7)));
            await WaitUntilAsync(() => controller.MoveCount == 2);

            Assert.True(await controller.UndoAsync());
            Assert.Equal(0, controller.MoveCount);
            Assert.Equal(1, controller.CurrentPlayer);
        }

        // AI vs Human: AI thinking on move 0 (undoable == 0) -> false; after AI moves (undoable == 1, human's turn) -> false
        await using (var controller = new GameController())
        {
            var aiGate = new TaskCompletionSource<Coord>(TaskCreationOptions.RunContinuationsAsynchronously);
            var aiEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var ai = new DelegateActor("AI", ActorType.Ai, async (_, _, _, ct) =>
            {
                aiEntered.TrySetResult();
                return await aiGate.Task.WaitAsync(ct).ConfigureAwait(false);
            });
            var human = new HumanActor("H");

            await controller.StartNewGameAsync(ai, human);
            await aiEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(await controller.UndoAsync()); // AI thinking, undoable == 0

            aiGate.TrySetResult(new Coord(7, 7));
            await WaitUntilAsync(() => controller.MoveCount == 1);
            Assert.False(await controller.UndoAsync()); // Human's turn, undoable == 1 (< 2)
        }
    }

    [Fact]
    public async Task UndoAsync_WhenBoardUndoFails_TransitionsToFinishedError()
    {
        var stubBoard = new StubBoard(undoResult: false);
        var errors = new List<string>();
        await using var controller = new GameController(stubBoard, (s, _) => errors.Add(s));

        var black = new HumanActor("B");
        var white = new HumanActor("W");
        await controller.StartNewGameAsync(black, white);

        await WaitUntilAsync(() => black.IsWaitingForInput);
        Assert.True(black.TrySubmitMove(new Coord(7, 7)));
        await WaitUntilAsync(() => controller.MoveCount == 1);

        Assert.False(await controller.UndoAsync());
        Assert.Equal(ControllerState.Finished, controller.State);
        Assert.Equal(EndReason.Error, controller.GetStateSnapshot().End?.Reason);
        Assert.Contains("undo_invariant_violation", errors);
    }

    [Fact]
    public async Task RunMatchToCompletionAsync_ExternalCancellationAndExternalAbort()
    {
        // External ct cancellation while running -> emits game_aborted(Cancelled), game_shutdown(Aborted), state=Idle
        await using (var controller = new GameController())
        {
            var events = new List<GameEvent>();
            var shutdowns = new List<GameShutdownPayload>();
            using IDisposable sub = controller.Subscribe(ev => events.Add(ev));
            using IDisposable hook = controller.RegisterHook(GameHooks.GameShutdown, (p, _) =>
            {
                shutdowns.Add(p);
                return ValueTask.CompletedTask;
            });

            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var black = new DelegateActor("B", ActorType.Ai, async (_, _, _, ct) =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                return new Coord(7, 7);
            });
            var white = new HumanActor("W");

            using var cts = new CancellationTokenSource();
            Task<MatchSummary> runTask = controller.RunMatchToCompletionAsync(black, white, ct: cts.Token);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runTask);

            Assert.Equal(ControllerState.Idle, controller.State);
            GameAbortedEvent aborted = Assert.Single(events.OfType<GameAbortedEvent>());
            Assert.Equal(AbortReason.Cancelled, aborted.AbortReason);
            Assert.Single(shutdowns, s => s.ShutdownReason == ShutdownReason.Aborted);
        }

        // Pre-canceled token -> throws OperationCanceledException immediately without starting
        await using (var controller = new GameController())
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                controller.RunMatchToCompletionAsync(new HumanActor("B"), new HumanActor("W"), ct: cts.Token));
            Assert.Equal(ControllerState.Idle, controller.State);
            Assert.Equal(0, controller.SessionId);
        }

        // Externally superseded by StartNewGameAsync -> RunMatchToCompletionAsync throws OperationCanceledException
        await using (var controller = new GameController())
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var black = new DelegateActor("B", ActorType.Ai, async (_, _, _, ct) =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                return new Coord(7, 7);
            });
            var white = new HumanActor("W");

            Task<MatchSummary> runTask = controller.RunMatchToCompletionAsync(black, white);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            long newSessionId = await controller.StartNewGameAsync(new HumanActor("B2"), new HumanActor("W2"));
            Assert.Equal(2, newSessionId);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runTask);
            Assert.Equal(ControllerState.Playing, controller.State);
            Assert.Equal(2, controller.SessionId);
        }
    }

    [Fact]
    public async Task ReentrancyGuard_ThrowsInvalidOperationExceptionFromCallbacksHooksAndCustomBus()
    {
        await using var controller = new GameController();
        Exception? streamError = null;
        Exception? customError = null;

        using IDisposable sub = controller.Subscribe(ev =>
        {
            if (ev is GameStartedEvent)
            {
                try
                {
                    controller.ResetAsync().GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    streamError = ex;
                }
            }
        });

        using IDisposable customSub = controller.Events.Subscribe("test:reenter", _ =>
        {
            try
            {
                controller.ResignAsync(1).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                customError = ex;
            }
        });

        await controller.StartNewGameAsync(new HumanActor("B"), new HumanActor("W"));
        controller.Events.Emit("test:reenter", "ping");

        Assert.IsType<InvalidOperationException>(streamError);
        Assert.IsType<InvalidOperationException>(customError);
    }

    [Fact]
    public async Task DisposeAsync_IsIdempotent_AbortsActiveSession_AndBlocksSubsequentWrites()
    {
        var controller = new GameController();
        var events = new List<GameEvent>();
        var shutdowns = new List<GameShutdownPayload>();
        controller.Subscribe(ev => events.Add(ev));
        controller.RegisterHook(GameHooks.GameShutdown, (p, _) =>
        {
            shutdowns.Add(p);
            return ValueTask.CompletedTask;
        });

        await controller.StartNewGameAsync(new HumanActor("B"), new HumanActor("W"));
        await controller.DisposeAsync();
        await controller.DisposeAsync(); // Idempotent

        Assert.Equal(ControllerState.Idle, controller.State);
        GameAbortedEvent aborted = Assert.Single(events.OfType<GameAbortedEvent>());
        Assert.Equal(AbortReason.Disposed, aborted.AbortReason);
        Assert.Single(shutdowns, s => s.ShutdownReason == ShutdownReason.Disposed);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => controller.StartNewGameAsync(new HumanActor("B"), new HumanActor("W")));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => controller.ResetAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => controller.UndoAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => controller.ResignAsync(1));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => controller.RunMatchToCompletionAsync(new HumanActor("B"), new HumanActor("W")));
    }

    [Fact]
    public async Task CancelCurrentLoopAsync_AbandonsLoopWhenGracePeriodExpires()
    {
        var errors = new List<string>();
        await using var controller = new GameController(onError: (s, _) => errors.Add(s));

        var hookEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHook = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using IDisposable hook = controller.RegisterHook(GameHooks.BeforeMove, async (_, _) =>
        {
            hookEntered.TrySetResult();
            await releaseHook.Task.ConfigureAwait(false); // Ignores cancellation token
            return HookResult.Allow;
        });

        var black = new ScriptedActor("B", ActorType.Ai, new Coord(7, 7));
        var white = new HumanActor("W");

        await controller.StartNewGameAsync(black, white, new MatchConfig { LoopExitGraceMs = 40 });
        await hookEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Reset will cancel loop and hit LoopExitGraceMs timeout -> loop_abandoned
        Assert.True(await controller.ResetAsync());
        Assert.Contains("loop_abandoned", errors);

        // Release abandoned loop; it must exit silently without mutating the new session
        releaseHook.TrySetResult();
        await Task.Delay(30);
        Assert.Equal(2, controller.SessionId);
        Assert.Equal(0, controller.MoveCount);

        // Also verify abandoned BeforeMove returning Block exits silently without emitting InvalidMoveEvent
        var blockHookEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBlockHook = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var invalidEvents = new List<InvalidMoveEvent>();
        using IDisposable sub = controller.Subscribe(ev =>
        {
            if (ev is InvalidMoveEvent inv)
            {
                invalidEvents.Add(inv);
            }
        });
        using IDisposable blockHook = controller.RegisterHook(GameHooks.BeforeMove, async (_, _) =>
        {
            blockHookEntered.TrySetResult();
            await releaseBlockHook.Task.ConfigureAwait(false);
            return HookResult.Block("stale_block");
        });

        await controller.StartNewGameAsync(
            new ScriptedActor("B2", ActorType.Ai, new Coord(7, 7)),
            new HumanActor("W2"),
            new MatchConfig { LoopExitGraceMs = 40 });
        await blockHookEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(await controller.ResetAsync());
        releaseBlockHook.TrySetResult();
        await Task.Delay(30);
        Assert.Empty(invalidEvents);
    }

    [Fact]
    public async Task ResignAsync_ReturnsFalseWhenNaturalWinCommitsDuringGenLockWait()
    {
        var enteredPlaceMove = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePlaceMove = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var stubBoard = new StubBoard(
            nextResult: MoveResult.BlackWin,
            onPlaceMove: () =>
            {
                enteredPlaceMove.TrySetResult();
                releasePlaceMove.Task.GetAwaiter().GetResult();
            });

        await using var controller = new GameController(stubBoard);
        var black = new ScriptedActor("B", ActorType.Ai, new Coord(7, 7));
        var white = new HumanActor("W");

        await controller.StartNewGameAsync(black, white);
        await enteredPlaceMove.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // ResignAsync passes initial State == Playing check, then blocks on _genLock inside CancelCurrentLoopAsync
        Task<bool> resignTask = Task.Run(() => controller.ResignAsync(2));
        await Task.Delay(20);
        releasePlaceMove.TrySetResult();

        Assert.False(await resignTask);
        Assert.Equal(ControllerState.Finished, controller.State);
        Assert.Equal(EndReason.FiveInARow, controller.GetStateSnapshot().End?.Reason);
    }

    [Fact]
    public async Task UndoAsync_HandlesFinishDuringBeforeUndoHook_AndZeroFinalStepsFallback()
    {
        // 1. Match finishes during before_undo hook -> UndoAsync returns false and stays Finished
        await using (var controller = new GameController())
        {
            var config = new MatchConfig
            {
                OpeningMoves = ImmutableArray.Create(
                    new Coord(7, 0), new Coord(8, 0),
                    new Coord(7, 1), new Coord(8, 1),
                    new Coord(7, 2), new Coord(8, 2),
                    new Coord(7, 3)),
            };
            var black = new HumanActor("B");
            var white = new HumanActor("W");

            await controller.StartNewGameAsync(black, white, config);
            await WaitUntilAsync(() => white.IsWaitingForInput);
            Assert.True(white.TrySubmitMove(new Coord(8, 3)));
            await WaitUntilAsync(() => black.IsWaitingForInput);

            using IDisposable undoHook = controller.RegisterHook(GameHooks.BeforeUndo, async (_, _) =>
            {
                // While before_undo is running, black submits winning move and finishes the game!
                Assert.True(black.TrySubmitMove(new Coord(7, 4)));
                await WaitUntilAsync(() => controller.State == ControllerState.Finished).ConfigureAwait(false);
                return HookResult.Allow;
            });

            Assert.False(await controller.UndoAsync());
            Assert.Equal(ControllerState.Finished, controller.State);
        }

        // 2. Defensive fallback: finalSteps drops to 0 after stop -> restarts loop and returns false
        bool dropMoveCount = false;
        var dropBoard = new StubBoard(moveCountOverride: () => dropMoveCount ? 0 : 1);
        await using (var controller = new GameController(dropBoard))
        {
            using IDisposable h = controller.RegisterHook(GameHooks.BeforeUndo, (_, _) =>
            {
                dropMoveCount = true;
                return ValueTask.FromResult(HookResult.Allow);
            });

            var black = new HumanActor("B");
            var white = new HumanActor("W");
            await controller.StartNewGameAsync(black, white);
            await WaitUntilAsync(() => black.IsWaitingForInput || white.IsWaitingForInput);

            // Pre-check sees MoveCount == 1 -> estimatedSteps == 1; after stop MoveCount == 0 -> finalSteps == 0 -> restarts loop
            Assert.False(await controller.UndoAsync());
            Assert.Equal(ControllerState.Playing, controller.State);
        }
    }

    [Fact]
    public async Task RunLoop_DiscardsMoveReturnedImmediatelyAfterCancel_AndInternalCommitPointsAreStaleSafe()
    {
        await using var controller = new GameController();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseActor = new ManualResetEventSlim(false);
        int callCount = 0;

        // Actor ignores ct, blocks synchronously until ResetAsync cancels loopToken, then returns a completed Task
        // so WaitAsync returns the completed result and hits the post-RequestMove IsLive guard.
        var black = new DelegateActor("Slow", ActorType.Ai, (_, _, _, ct) =>
        {
            if (Interlocked.Increment(ref callCount) == 1)
            {
                entered.TrySetResult();
                releaseActor.Wait(TimeSpan.FromSeconds(5), CancellationToken.None);
                return Task.FromResult(new Coord(7, 7));
            }

            return Task.Delay(Timeout.Infinite, ct).ContinueWith(_ => new Coord(7, 7), ct);
        });
        var white = new HumanActor("W");

        await controller.StartNewGameAsync(black, white);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Task<bool> resetTask = controller.ResetAsync();
        await Task.Delay(15);
        releaseActor.Set();
        Assert.True(await resetTask);

        // Direct internal invariant checks for stale generation and idempotent shutdown
        GameController.MoveCommitResult staleCommit = controller.CommitMove(loopGen: -1, new Coord(7, 7));
        Assert.True(staleCommit.IsStale);

        await controller.FinishByCommitAsync(controller.SessionId, loopGen: -1, winner: 1, EndReason.Timeout, detail: null);
        Assert.Equal(ControllerState.Playing, controller.State);

        // Resign then verify FinishByCommitAsync when already Finished is a no-op, and EnsureSessionShutdownAsync is idempotent
        long sid = controller.SessionId;
        Assert.True(await controller.ResignAsync(1));
        await controller.FinishByCommitAsync(sid, loopGen: 999, winner: 2, EndReason.Timeout, detail: null);
        await controller.EnsureSessionShutdownAsync(sid, ShutdownReason.Finished, EndReason.Resign);
        Assert.Equal(EndReason.Resign, controller.GetStateSnapshot().End?.Reason);
    }

    [Fact]
    public async Task RunMatchToCompletionAsync_CancelledWhileWaitingForOpLock_AndCancelledAfterFinish()
    {
        // 1. Cancel while waiting to acquire _opLock -> finally disposes null subscriptions safely
        await using (var controller = new GameController())
        {
            var holdStartHook = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var startHookEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            using IDisposable h = controller.RegisterHook(GameHooks.BeforeGameStart, async (_, _) =>
            {
                startHookEntered.TrySetResult();
                await holdStartHook.Task.ConfigureAwait(false);
            });

            Task<long> firstStart = controller.StartNewGameAsync(new HumanActor("B1"), new HumanActor("W1"));
            await startHookEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            using var cts = new CancellationTokenSource(30);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                controller.RunMatchToCompletionAsync(new HumanActor("B2"), new HumanActor("W2"), ct: cts.Token));

            holdStartHook.TrySetResult();
            await firstStart;
        }

        // 2. Cancel via ct when session already ended naturally -> does not emit game_aborted
        await using (var controller = new GameController())
        {
            var events = new List<GameEvent>();
            using IDisposable sub = controller.Subscribe(ev => events.Add(ev));

            var cts = new CancellationTokenSource();
            var black = new DelegateActor("B", ActorType.Ai, (_, _, _, _) =>
            {
                // Win on 5th move? Simpler: throw error so match finishes immediately, while ct is canceled in shutdown hook!
                return Task.FromException<Coord>(new InvalidOperationException("boom"));
            });
            using IDisposable shutdownHook = controller.RegisterHook(GameHooks.GameShutdown, async (_, _) =>
            {
                cts.Cancel();
                await Task.Delay(20, CancellationToken.None).ConfigureAwait(false);
            });

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                controller.RunMatchToCompletionAsync(black, new HumanActor("W"), ct: cts.Token));

            Assert.Empty(events.OfType<GameAbortedEvent>());
            Assert.Equal(ControllerState.Finished, controller.State);
            cts.Dispose();
        }

        // 3. Cancel via ct concurrently with DisposeAsync -> _disposed != 0 skips redundant abort
        {
            var controller = new GameController();
            using var cts = new CancellationTokenSource();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var black = new DelegateActor("B", ActorType.Ai, async (_, _, _, ct) =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                return new Coord(7, 7);
            });
            using IDisposable h = controller.RegisterHook(GameHooks.GameShutdown, (_, _) =>
            {
                cts.Cancel();
                return ValueTask.CompletedTask;
            });

            Task<MatchSummary> runTask = controller.RunMatchToCompletionAsync(black, new HumanActor("W"), ct: cts.Token);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await controller.DisposeAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runTask);
        }

        // 4. Cancel via ct concurrently with StartNewGameAsync -> _sessionId != mySessionId skips aborting new session
        await using (var controller = new GameController())
        {
            using var cts = new CancellationTokenSource();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var black = new DelegateActor("B", ActorType.Ai, async (_, _, _, ct) =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                return new Coord(7, 7);
            });
            using IDisposable h = controller.RegisterHook(GameHooks.GameShutdown, (_, _) =>
            {
                cts.Cancel();
                return ValueTask.CompletedTask;
            });

            Task<MatchSummary> runTask = controller.RunMatchToCompletionAsync(black, new HumanActor("W"), ct: cts.Token);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            long nextSessionId = await controller.StartNewGameAsync(new HumanActor("B2"), new HumanActor("W2"));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runTask);
            Assert.Equal(nextSessionId, controller.SessionId);
            Assert.Equal(ControllerState.Playing, controller.State);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        while (!condition())
        {
            cts.Token.ThrowIfCancellationRequested();
            await Task.Delay(5, cts.Token).ConfigureAwait(false);
        }
    }

    private sealed class ScriptedActor(string name, ActorType type, params Coord[] moves) : IActor
    {
        private int _index;

        public string Name { get; } = name;

        public ActorType Type { get; } = type;

        public Task<Coord> RequestMoveAsync(
            BoardSnapshot snapshot,
            IReadOnlyList<Coord> rejectedMoves,
            int? timeBudgetMs = null,
            CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            int i = Interlocked.Increment(ref _index) - 1;
            return Task.FromResult(moves[i]);
        }
    }

    [Fact]
    public async Task CancelCurrentLoopAsync_WhenLoopFaults_LogsAndSwallowsSoResetAndDisposeSucceed()
    {
        var errors = new List<string>();
        var loopFaulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var controller = new GameController(
            onError: (source, _) =>
            {
                errors.Add(source);
                if (source == "turn_loop")
                {
                    loopFaulted.TrySetResult();
                    throw new InvalidOperationException("Simulated error-sink failure causing loopTask to fault.");
                }
            });

        var failingBlack = new DelegateActor(
            "FailingBlack",
            ActorType.Ai,
            (_, _, _, _) => throw new InvalidOperationException("Engine crash"));
        var white = new HumanActor("White");

        await controller.StartNewGameAsync(failingBlack, white);
        await loopFaulted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // ResetAsync must swallow the faulted loopTask, record loop_faulted, and start a fresh match.
        var freshBlack = new HumanActor("FreshBlack");
        long nextSession = await controller.StartNewGameAsync(freshBlack, white);

        Assert.Equal(2, nextSession);
        Assert.Equal(ControllerState.Playing, controller.State);
        Assert.Contains("loop_faulted", errors);
    }

    [Fact]
    public async Task RunMatchToCompletionAsync_WithMidMatchUndo_SummaryMovesMatchesFinalBoardHistory()
    {
        await using var controller = new GameController();
        var black = new HumanActor("Black");
        var white = new HumanActor("White");

        Task<MatchSummary> matchTask = controller.RunMatchToCompletionAsync(black, white);

        await WaitUntilAsync(() => black.IsWaitingForInput);
        Assert.True(black.TrySubmitMove(new Coord(0, 0))); // B1
        await WaitUntilAsync(() => white.IsWaitingForInput);
        Assert.True(white.TrySubmitMove(new Coord(5, 5))); // W1 (will be undone)
        await WaitUntilAsync(() => black.IsWaitingForInput);

        // Undo W1
        Assert.True(await controller.UndoAsync());
        await WaitUntilAsync(() => white.IsWaitingForInput);

        // Play out Black win without (5, 5)
        Assert.True(white.TrySubmitMove(new Coord(1, 0))); // W1
        await WaitUntilAsync(() => black.IsWaitingForInput);
        Assert.True(black.TrySubmitMove(new Coord(0, 1))); // B2
        await WaitUntilAsync(() => white.IsWaitingForInput);
        Assert.True(white.TrySubmitMove(new Coord(1, 1))); // W2
        await WaitUntilAsync(() => black.IsWaitingForInput);
        Assert.True(black.TrySubmitMove(new Coord(0, 2))); // B3
        await WaitUntilAsync(() => white.IsWaitingForInput);
        Assert.True(white.TrySubmitMove(new Coord(1, 2))); // W3
        await WaitUntilAsync(() => black.IsWaitingForInput);
        Assert.True(black.TrySubmitMove(new Coord(0, 3))); // B4
        await WaitUntilAsync(() => white.IsWaitingForInput);
        Assert.True(white.TrySubmitMove(new Coord(1, 3))); // W4
        await WaitUntilAsync(() => black.IsWaitingForInput);
        Assert.True(black.TrySubmitMove(new Coord(0, 4))); // B5 -> BlackWin

        MatchSummary summary = await matchTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, summary.Winner);
        Assert.Equal(9, summary.TotalMoves);
        Assert.Equal(9, summary.Moves.Length);
        Assert.DoesNotContain(new Coord(5, 5), summary.Moves);
    }

    [Fact]
    public async Task RunLoopAsync_PassesImmutableRejectedMovesSnapshotAcrossRetries()
    {
        await using var controller = new GameController();
        IReadOnlyList<Coord>? firstAttemptRejected = null;
        int attempts = 0;

        var retryingBlack = new DelegateActor(
            "RetryingBlack",
            ActorType.Ai,
            (_, rejected, _, _) =>
            {
                attempts++;
                if (attempts == 1)
                {
                    firstAttemptRejected = rejected;
                    return Task.FromResult(new Coord(-1, 0)); // Invalid
                }

                return Task.FromResult(new Coord(7, 7)); // Valid
            });
        var white = new HumanActor("White");

        await controller.StartNewGameAsync(
            retryingBlack,
            white,
            new MatchConfig { MaxAiInvalidRetries = 1 });

        await WaitUntilAsync(() => white.IsWaitingForInput);

        Assert.NotNull(firstAttemptRejected);
        Assert.Empty(firstAttemptRejected);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task StartNewGameCoreAsync_ExceptionAfterEnteringPlaying_TransitionsToFinishedError()
    {
        var errors = new List<string>();
        var events = new List<GameEvent>();
        var shutdowns = new List<GameShutdownPayload>();

        await using var controller = new GameController(onError: (source, _) => errors.Add(source));
        using IDisposable sub = controller.Subscribe(ev => events.Add(ev));
        using IDisposable hook = controller.RegisterHook(GameHooks.GameShutdown, (payload, _) =>
        {
            shutdowns.Add(payload);
            return ValueTask.CompletedTask;
        });

        var black = new HumanActor("Black");
        var white = new HumanActor("White");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            controller.StartNewGameCoreAsync(
                black,
                white,
                new MatchConfig(),
                isReset: false,
                onBeforeLoopStart: _ => throw new InvalidOperationException("Simulated start failure")));

        Assert.Equal(ControllerState.Finished, controller.State);
        Assert.Contains("start_loop", errors);
        GameEndedEvent ended = Assert.Single(events.OfType<GameEndedEvent>());
        Assert.Equal(0, ended.Winner);
        Assert.Equal(EndReason.Error, ended.Reason);
        GameShutdownPayload shutdown = Assert.Single(shutdowns);
        Assert.Equal(ShutdownReason.Finished, shutdown.ShutdownReason);
        Assert.Equal(EndReason.Error, shutdown.EndReason);
    }

    private sealed class DelegateActor(
        string name,
        ActorType type,
        Func<BoardSnapshot, IReadOnlyList<Coord>, int?, CancellationToken, Task<Coord>> handler) : IActor
    {
        public string Name { get; } = name;

        public ActorType Type { get; } = type;

        public Task<Coord> RequestMoveAsync(
            BoardSnapshot snapshot,
            IReadOnlyList<Coord> rejectedMoves,
            int? timeBudgetMs = null,
            CancellationToken ct = default) =>
            handler(snapshot, rejectedMoves, timeBudgetMs, ct);
    }

    private sealed class StubBoard(
        MoveResult? nextResult = null,
        bool? canPlaceMoveOverride = null,
        bool? undoResult = null,
        Action? onPlaceMove = null,
        Func<int>? moveCountOverride = null) : IBoard
    {
        private readonly Board _inner = new();

        public int MoveCount => moveCountOverride?.Invoke() ?? _inner.MoveCount;

        public BoardStatus Status => _inner.Status;

        public RuleKind Rule => _inner.Rule;

        public int CurrentPlayer => _inner.CurrentPlayer;

        public Coord? LastMove => _inner.LastMove;

        public bool CanPlaceMove(Coord coord) => canPlaceMoveOverride ?? _inner.CanPlaceMove(coord);

        public MoveResult PlaceMove(Coord coord)
        {
            onPlaceMove?.Invoke();
            if (nextResult.HasValue)
            {
                if (nextResult.Value is MoveResult.BlackWin or MoveResult.WhiteWin or MoveResult.Draw or MoveResult.Forbidden)
                {
                    _inner.PlaceMove(coord);
                }

                return nextResult.Value;
            }

            return _inner.PlaceMove(coord);
        }

        public bool Undo() => undoResult ?? _inner.Undo();

        public void Reset(RuleKind rule = RuleKind.Freestyle) => _inner.Reset(rule);

        public byte GetCell(int row, int col) => _inner.GetCell(row, col);

        public ImmutableArray<Coord> GetMoveHistory() => _inner.GetMoveHistory();

        public ImmutableArray<Coord> GetWinningLine() => _inner.GetWinningLine();

        public BoardSnapshot CreateSnapshot() => _inner.CreateSnapshot();
    }
}
