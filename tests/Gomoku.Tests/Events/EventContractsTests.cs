using System.Collections.Immutable;
using Gomoku.Core.Application.Actors;
using Gomoku.Core.Application.Controller;
using Gomoku.Core.Application.Events;
using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Tests.Events;

public sealed class EventContractsTests
{
    [Fact]
    public void GameEvents_ConstructionAndPatternMatching_CoverAllSevenSubclasses()
    {
        BoardSnapshot snapshot = CreateEmptySnapshot();
        ImmutableArray<Coord> opening = ImmutableArray.Create(new Coord(7, 7));
        ImmutableArray<Coord> winningLine = ImmutableArray.Create(
            new Coord(7, 5),
            new Coord(7, 6),
            new Coord(7, 7),
            new Coord(7, 8),
            new Coord(7, 9));

        GameEvent[] events =
        [
            new GameStartedEvent(
                seq: 1,
                sessionId: 10,
                timestampMs: 1000,
                previousSessionId: 9,
                blackName: "Black",
                whiteName: "White",
                blackType: ActorType.Human,
                whiteType: ActorType.Ai,
                rule: RuleKind.Renju,
                openingMoves: opening,
                moveTimeoutMs: 30_000,
                isReset: false),
            new TurnStartedEvent(
                Seq: 2,
                SessionId: 10,
                TimestampMs: 1010,
                Player: 1,
                ActorType: ActorType.Human,
                MoveCount: 1),
            new MoveAppliedEvent(
                Seq: 3,
                SessionId: 10,
                TimestampMs: 1020,
                Player: 1,
                Move: new Coord(7, 8),
                MoveCount: 2,
                ElapsedMs: 12.5),
            new InvalidMoveEvent(
                Seq: 4,
                SessionId: 10,
                TimestampMs: 1030,
                Player: 2,
                Move: new Coord(7, 8),
                Reason: "occupied"),
            new UndoPerformedEvent(
                Seq: 5,
                SessionId: 10,
                TimestampMs: 1040,
                Steps: 2,
                Snapshot: snapshot),
            new GameEndedEvent(
                seq: 6,
                sessionId: 10,
                timestampMs: 1050,
                winner: 1,
                reason: EndReason.FiveInARow,
                winningLine: winningLine,
                totalMoves: 15,
                detail: "exact_five"),
            new GameAbortedEvent(
                Seq: 7,
                SessionId: 11,
                TimestampMs: 1060,
                AbortReason: AbortReason.Restarted,
                TotalMoves: 4),
        ];

        int matchedCount = 0;
        for (int i = 0; i < events.Length; i++)
        {
            GameEvent ev = events[i];
            Assert.Equal(i + 1, ev.Seq);
            Assert.Equal(1000 + (i * 10), ev.TimestampMs);

            switch (ev)
            {
                case GameStartedEvent started:
                    Assert.Equal(10, started.SessionId);
                    Assert.Equal(9, started.PreviousSessionId);
                    Assert.Equal("Black", started.BlackName);
                    Assert.Equal("White", started.WhiteName);
                    Assert.Equal(ActorType.Human, started.BlackType);
                    Assert.Equal(ActorType.Ai, started.WhiteType);
                    Assert.Equal(RuleKind.Renju, started.Rule);
                    Assert.Equal(opening, started.OpeningMoves);
                    Assert.Equal(30_000, started.MoveTimeoutMs);
                    Assert.False(started.IsReset);
                    matchedCount++;
                    break;

                case TurnStartedEvent turn:
                    Assert.Equal(10, turn.SessionId);
                    Assert.Equal(1, turn.Player);
                    Assert.Equal(ActorType.Human, turn.ActorType);
                    Assert.Equal(1, turn.MoveCount);
                    matchedCount++;
                    break;

                case MoveAppliedEvent applied:
                    Assert.Equal(10, applied.SessionId);
                    Assert.Equal(1, applied.Player);
                    Assert.Equal(new Coord(7, 8), applied.Move);
                    Assert.Equal(2, applied.MoveCount);
                    Assert.Equal(12.5, applied.ElapsedMs);
                    matchedCount++;
                    break;

                case InvalidMoveEvent invalid:
                    Assert.Equal(10, invalid.SessionId);
                    Assert.Equal(2, invalid.Player);
                    Assert.Equal(new Coord(7, 8), invalid.Move);
                    Assert.Equal("occupied", invalid.Reason);
                    matchedCount++;
                    break;

                case UndoPerformedEvent undo:
                    Assert.Equal(10, undo.SessionId);
                    Assert.Equal(2, undo.Steps);
                    Assert.Same(snapshot, undo.Snapshot);
                    matchedCount++;
                    break;

                case GameEndedEvent ended:
                    Assert.Equal(10, ended.SessionId);
                    Assert.Equal(1, ended.Winner);
                    Assert.Equal(EndReason.FiveInARow, ended.Reason);
                    Assert.Equal(winningLine, ended.WinningLine);
                    Assert.Equal(15, ended.TotalMoves);
                    Assert.Equal("exact_five", ended.Detail);
                    matchedCount++;
                    break;

                case GameAbortedEvent aborted:
                    Assert.Equal(11, aborted.SessionId);
                    Assert.Equal(AbortReason.Restarted, aborted.AbortReason);
                    Assert.Equal(4, aborted.TotalMoves);
                    matchedCount++;
                    break;

                default:
                    Assert.Fail("Unexpected GameEvent subtype.");
                    break;
            }
        }

        Assert.Equal(7, matchedCount);

        var endedWithoutDetail = new GameEndedEvent(
            seq: 8,
            sessionId: 12,
            timestampMs: 2000,
            winner: 0,
            reason: EndReason.Draw,
            winningLine: default,
            totalMoves: 225);

        Assert.Null(endedWithoutDetail.Detail);
        Assert.False(endedWithoutDetail.WinningLine.IsDefault);
        Assert.Empty(endedWithoutDetail.WinningLine);
        Assert.Equal(EndReason.Draw, endedWithoutDetail.Reason);
    }

    [Fact]
    public void GameStartedEvent_NormalizationAndValueEquality_WorkAsExpected()
    {
        var first = new GameStartedEvent(
            seq: 1,
            sessionId: 2,
            timestampMs: 100,
            previousSessionId: 1,
            blackName: "Black",
            whiteName: "White",
            blackType: ActorType.Human,
            whiteType: ActorType.Ai,
            rule: RuleKind.Renju,
            openingMoves: ImmutableArray.Create(new Coord(7, 7)),
            moveTimeoutMs: 5000,
            isReset: false);

        var duplicate = new GameStartedEvent(
            seq: 1,
            sessionId: 2,
            timestampMs: 100,
            previousSessionId: 1,
            blackName: "Black",
            whiteName: "White",
            blackType: ActorType.Human,
            whiteType: ActorType.Ai,
            rule: RuleKind.Renju,
            openingMoves: ImmutableArray.Create(new Coord(7, 7)),
            moveTimeoutMs: 5000,
            isReset: false);

        Assert.True(first.Equals(duplicate));
        Assert.Equal(first, duplicate);
        Assert.Equal(first.GetHashCode(), duplicate.GetHashCode());
        Assert.False(first.Equals(null));

        Assert.NotEqual(first, first with { Seq = 2 });
        Assert.NotEqual(first, first with { PreviousSessionId = 0 });
        Assert.NotEqual(first, first with { BlackName = "Other" });
        Assert.NotEqual(first, first with { WhiteName = "Other" });
        Assert.NotEqual(first, first with { BlackType = ActorType.Ai });
        Assert.NotEqual(first, first with { WhiteType = ActorType.Human });
        Assert.NotEqual(first, first with { Rule = RuleKind.Freestyle });
        Assert.NotEqual(first, first with { OpeningMoves = ImmutableArray<Coord>.Empty });
        Assert.NotEqual(first, first with { MoveTimeoutMs = null });
        Assert.NotEqual(first, first with { IsReset = true });

        GameStartedEvent withDefaultOpening = first with { OpeningMoves = default };
        Assert.False(withDefaultOpening.OpeningMoves.IsDefault);
        Assert.Empty(withDefaultOpening.OpeningMoves);
    }

    [Fact]
    public void GameEndedEvent_NormalizationAndValueEquality_WorkAsExpected()
    {
        var first = new GameEndedEvent(
            seq: 6,
            sessionId: 10,
            timestampMs: 1050,
            winner: 1,
            reason: EndReason.FiveInARow,
            winningLine: ImmutableArray.Create(new Coord(7, 5), new Coord(7, 6)),
            totalMoves: 15,
            detail: "exact_five");

        var duplicate = new GameEndedEvent(
            seq: 6,
            sessionId: 10,
            timestampMs: 1050,
            winner: 1,
            reason: EndReason.FiveInARow,
            winningLine: ImmutableArray.Create(new Coord(7, 5), new Coord(7, 6)),
            totalMoves: 15,
            detail: "exact_five");

        Assert.True(first.Equals(duplicate));
        Assert.Equal(first, duplicate);
        Assert.Equal(first.GetHashCode(), duplicate.GetHashCode());
        Assert.False(first.Equals(null));

        Assert.NotEqual(first, first with { Seq = 7 });
        Assert.NotEqual(first, first with { Winner = 2 });
        Assert.NotEqual(first, first with { Reason = EndReason.Resign });
        Assert.NotEqual(first, first with { WinningLine = ImmutableArray<Coord>.Empty });
        Assert.NotEqual(first, first with { TotalMoves = 16 });
        Assert.NotEqual(first, first with { Detail = "other" });

        GameEndedEvent withDefaultLine = first with { WinningLine = default };
        Assert.False(withDefaultLine.WinningLine.IsDefault);
        Assert.Empty(withDefaultLine.WinningLine);
    }

    [Fact]
    public void HookResult_AllowDefaultAndBlock_BehaveAsExpected()
    {
        HookResult allowed = HookResult.Allow;
        HookResult defaultResult = default;
        HookResult blocked = HookResult.Block("undo_limit_reached");

        Assert.False(allowed.IsBlocked);
        Assert.Null(allowed.Reason);
        Assert.Equal(defaultResult, allowed);

        Assert.True(blocked.IsBlocked);
        Assert.Equal("undo_limit_reached", blocked.Reason);
        Assert.NotEqual(allowed, blocked);
    }

    [Fact]
    public void HookContext_ExposesStateSnapshotAndCustomEventBus()
    {
        BoardSnapshot expectedSnapshot = CreateEmptySnapshot();
        var bus = new InMemoryCustomEventBus();
        using var cts = new CancellationTokenSource();

        var ctx = new HookContext(
            SessionId: 42,
            State: ControllerState.Playing,
            MoveCount: 5,
            CurrentPlayer: 2,
            GetBoardSnapshot: () => expectedSnapshot,
            Events: bus,
            CancellationToken: cts.Token);

        Assert.Equal(42, ctx.SessionId);
        Assert.Equal(ControllerState.Playing, ctx.State);
        Assert.Equal(5, ctx.MoveCount);
        Assert.Equal(2, ctx.CurrentPlayer);
        Assert.Same(expectedSnapshot, ctx.GetBoardSnapshot());
        Assert.Same(bus, ctx.Events);
        Assert.Equal(cts.Token, ctx.CancellationToken);
    }

    [Fact]
    public void HookPayloads_StoreExpectedValues()
    {
        var black = new ActorDescriptor("Black", ActorType.Human);
        var white = new ActorDescriptor("White", ActorType.Ai);
        var config = new MatchConfig { Rule = RuleKind.Standard, HookErrorPolicy = HookErrorPolicy.FailClosed };

        var beforeStart = new BeforeGameStartPayload(black, white, config, IsReset: true);
        var beforeMove = new BeforeMovePayload(Player: 1, Move: new Coord(7, 7), MoveCount: 0);
        var beforeUndo = new BeforeUndoPayload(EstimatedSteps: 2, CurrentPlayer: 1, MoveCount: 4);
        var shutdownFinished = new GameShutdownPayload(SessionId: 3, ShutdownReason: ShutdownReason.Finished, EndReason: EndReason.Resign);
        var shutdownAborted = new GameShutdownPayload(SessionId: 4, ShutdownReason: ShutdownReason.Aborted);

        Assert.Equal(black, beforeStart.BlackInfo);
        Assert.Equal(white, beforeStart.WhiteInfo);
        Assert.Equal(config, beforeStart.Config);
        Assert.True(beforeStart.IsReset);

        Assert.Equal(1, beforeMove.Player);
        Assert.Equal(new Coord(7, 7), beforeMove.Move);
        Assert.Equal(0, beforeMove.MoveCount);

        Assert.Equal(2, beforeUndo.EstimatedSteps);
        Assert.Equal(1, beforeUndo.CurrentPlayer);
        Assert.Equal(4, beforeUndo.MoveCount);

        Assert.Equal(3, shutdownFinished.SessionId);
        Assert.Equal(ShutdownReason.Finished, shutdownFinished.ShutdownReason);
        Assert.Equal(EndReason.Resign, shutdownFinished.EndReason);

        Assert.Equal(4, shutdownAborted.SessionId);
        Assert.Equal(ShutdownReason.Aborted, shutdownAborted.ShutdownReason);
        Assert.Null(shutdownAborted.EndReason);
    }

    [Fact]
    public void EventChannel_AndCustomEventBusExtensions_RouteTypedPayloadsAndValidateTypes()
    {
        var channel = new EventChannel<SearchProgress>("ai:search_progress");
        var duplicate = new EventChannel<SearchProgress>("ai:search_progress");
        var other = new EventChannel<SearchProgress>("ui:toast");

        Assert.Equal("ai:search_progress", channel.Name);
        Assert.Equal(channel, duplicate);
        Assert.NotEqual(channel, other);

        var bus = new InMemoryCustomEventBus();
        SearchProgress? received = null;
        var expected = new SearchProgress(Depth: 4, BestMove: new Coord(7, 7), Score: 300, NodesVisited: 1024);

        using IDisposable subscription = bus.Subscribe(channel, progress => received = progress);
        bus.Emit(channel, expected);
        Assert.Equal(expected, received);

        InvalidCastException wrongType = Assert.Throws<InvalidCastException>(() => bus.Emit(channel.Name, "wrong_payload"));
        Assert.Contains("String", wrongType.Message, StringComparison.Ordinal);

        InvalidCastException nullPayload = Assert.Throws<InvalidCastException>(() => bus.Emit(channel.Name, null));
        Assert.Contains("null", nullPayload.Message, StringComparison.Ordinal);

        ICustomEventBus? nullBus = null;
        Assert.Throws<ArgumentNullException>(() => nullBus!.Subscribe(channel, _ => { }));
        Assert.Throws<ArgumentNullException>(() => bus.Subscribe(channel, null!));
        Assert.Throws<ArgumentNullException>(() => nullBus!.Emit(channel, expected));
        Assert.Throws<ArgumentNullException>(() => bus.Emit(channel, null!));

        Assert.Throws<ArgumentNullException>(() => new EventChannel<SearchProgress>(null!));
        Assert.Throws<ArgumentException>(() => new EventChannel<SearchProgress>(string.Empty));
        Assert.Throws<ArgumentException>(() => new EventChannel<SearchProgress>("   "));

        EventChannel<SearchProgress> defaultChannel = default;
        Assert.Throws<ArgumentNullException>(() => bus.Subscribe(defaultChannel, _ => { }));
        Assert.Throws<ArgumentNullException>(() => bus.Emit(defaultChannel, expected));
    }

    [Fact]
    public void HookDescriptors_AndGameHooks_ValidateNamesAndSupportOpenRegistration()
    {
        Assert.Equal("before_game_start", GameHooks.BeforeGameStart.Name);
        Assert.Equal("before_move", GameHooks.BeforeMove.Name);
        Assert.Equal("before_undo", GameHooks.BeforeUndo.Name);
        Assert.Equal("game_shutdown", GameHooks.GameShutdown.Name);

        Assert.Equal(new NotificationHook<BeforeGameStartPayload>("before_game_start"), GameHooks.BeforeGameStart);
        Assert.Equal(new InterceptableHook<BeforeMovePayload>("before_move"), GameHooks.BeforeMove);
        Assert.NotEqual(new NotificationHook<BeforeGameStartPayload>("custom:start"), GameHooks.BeforeGameStart);
        Assert.NotEqual(new InterceptableHook<BeforeMovePayload>("custom:move"), GameHooks.BeforeMove);

        Assert.Throws<ArgumentNullException>(() => new NotificationHook<BeforeGameStartPayload>(null!));
        Assert.Throws<ArgumentException>(() => new NotificationHook<BeforeGameStartPayload>(string.Empty));
        Assert.Throws<ArgumentException>(() => new NotificationHook<BeforeGameStartPayload>("   "));

        Assert.Throws<ArgumentNullException>(() => new InterceptableHook<BeforeMovePayload>(null!));
        Assert.Throws<ArgumentException>(() => new InterceptableHook<BeforeMovePayload>(string.Empty));
        Assert.Throws<ArgumentException>(() => new InterceptableHook<BeforeMovePayload>("   "));

        var registeredHooks = new List<string>();
        IEventSystem eventSystem = new RecordingEventSystem(registeredHooks);

        using IDisposable startSub = eventSystem.RegisterHook(GameHooks.BeforeGameStart, (_, _) => ValueTask.CompletedTask);
        using IDisposable moveSub = eventSystem.RegisterHook(GameHooks.BeforeMove, (_, _) => ValueTask.FromResult(HookResult.Allow));
        using IDisposable undoSub = eventSystem.RegisterHook(GameHooks.BeforeUndo, (_, _) => ValueTask.FromResult(HookResult.Block("limit")));
        using IDisposable shutdownSub = eventSystem.RegisterHook(GameHooks.GameShutdown, (_, _) => ValueTask.CompletedTask);

        Assert.Equal(
            ["before_game_start", "before_move", "before_undo", "game_shutdown"],
            registeredHooks);
    }

    private static BoardSnapshot CreateEmptySnapshot() =>
        new(new byte[BoardSnapshot.CellCount], currentPlayer: 1, moveCount: 0, lastMove: null, rule: RuleKind.Freestyle);

    private sealed class InMemoryCustomEventBus : ICustomEventBus
    {
        private readonly Dictionary<string, List<Action<object?>>> _handlers = new(StringComparer.Ordinal);

        public IDisposable Subscribe(string channel, Action<object?> handler)
        {
            if (!_handlers.TryGetValue(channel, out List<Action<object?>>? list))
            {
                list = [];
                _handlers[channel] = list;
            }

            list.Add(handler);
            return new ActionDisposable(() => list.Remove(handler));
        }

        public void Emit(string channel, object? payload = null)
        {
            if (!_handlers.TryGetValue(channel, out List<Action<object?>>? list))
            {
                return;
            }

            foreach (Action<object?> handler in list.ToArray())
            {
                handler(payload);
            }
        }
    }

    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    private sealed class RecordingEventSystem(List<string> registeredHooks) : IEventSystem
    {
        public ICustomEventBus Events { get; } = new InMemoryCustomEventBus();

        public IDisposable Subscribe(Action<GameEvent> listener) => new ActionDisposable(() => { });

        public IDisposable RegisterHook<TPayload>(
            NotificationHook<TPayload> hook,
            Func<TPayload, HookContext, ValueTask> handler)
            where TPayload : notnull
        {
            registeredHooks.Add(hook.Name);
            return new ActionDisposable(() => { });
        }

        public IDisposable RegisterHook<TPayload>(
            InterceptableHook<TPayload> hook,
            Func<TPayload, HookContext, ValueTask<HookResult>> handler)
            where TPayload : notnull
        {
            registeredHooks.Add(hook.Name);
            return new ActionDisposable(() => { });
        }
    }
}
