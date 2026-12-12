using Gomoku.Core.Application.Actors;
using Gomoku.Core.Application.Controller;
using Gomoku.Core.Application.Events;
using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Tests.Events;

public sealed class EventSystemTests
{
    [Fact]
    public void SubscribeAndPublish_ValidateArguments()
    {
        var events = new EventSystem();

        Assert.Throws<ArgumentNullException>(() => events.Subscribe(null!));
        Assert.Throws<ArgumentNullException>(() => events.Publish((GameEvent)null!));
        Assert.Throws<ArgumentNullException>(() => events.Publish<TurnStartedEvent>(null!));
    }

    [Fact]
    public void Publish_IncrementsSeqMonotonically_SetsTimestamp_AndDeliversInOrder()
    {
        var events = new EventSystem();
        var log = new List<string>();

        Assert.Equal(0, events.CurrentSeq);
        Assert.Equal(1, events.NextSeq());
        Assert.Equal(1, events.CurrentSeq);

        using IDisposable sub1 = events.Subscribe(ev => log.Add($"s1:{ev.Seq}:{ev.SessionId}"));
        using IDisposable sub2 = events.Subscribe(ev => log.Add($"s2:{ev.Seq}:{ev.SessionId}"));

        TurnStartedEvent ev1 = events.Publish((seq, ts) => new TurnStartedEvent(seq, 10, ts, 1, ActorType.Human, 0));
        MoveAppliedEvent ev2 = events.Publish((seq, ts) => new MoveAppliedEvent(seq, 10, ts, 1, new Coord(7, 7), 1, 1.25));

        Assert.Equal(2, ev1.Seq);
        Assert.Equal(3, ev2.Seq);
        Assert.Equal(3, events.CurrentSeq);
        Assert.True(ev1.TimestampMs > 0);
        Assert.True(ev2.TimestampMs >= ev1.TimestampMs);
        Assert.Equal(["s1:2:10", "s2:2:10", "s1:3:10", "s2:3:10"], log);
    }

    [Fact]
    public void Subscribe_DisposeIsIdempotent_AndSupportsSnapshotIsolation()
    {
        var events = new EventSystem();
        var log = new List<string>();
        IDisposable? selfSub = null;
        IDisposable? lateSub = null;

        selfSub = events.Subscribe(_ =>
        {
            log.Add("first");
            selfSub!.Dispose();
            selfSub.Dispose();
            lateSub = events.Subscribe(_ => log.Add("late"));
        });

        using IDisposable secondSub = events.Subscribe(_ => log.Add("second"));

        events.Publish((seq, ts) => new GameAbortedEvent(seq, 1, ts, AbortReason.Cancelled, 0));
        Assert.Equal(["first", "second"], log);

        log.Clear();
        events.Publish((seq, ts) => new GameAbortedEvent(seq, 1, ts, AbortReason.Cancelled, 0));
        Assert.Equal(["second", "late"], log);

        lateSub?.Dispose();
    }

    [Fact]
    public void Publish_IsolatesListenerExceptions_WithAndWithoutErrorHandler()
    {
        var errors = new List<(string Source, Exception Error)>();
        var eventsWithHandler = new EventSystem((source, ex) => errors.Add((source, ex)));
        bool receivedWithHandler = false;

        using IDisposable s1 = eventsWithHandler.Subscribe(_ => throw new InvalidOperationException("listener_fail"));
        using IDisposable s2 = eventsWithHandler.Subscribe(_ => receivedWithHandler = true);

        eventsWithHandler.Publish((seq, ts) => new TurnStartedEvent(seq, 1, ts, 1, ActorType.Ai, 0));

        Assert.True(receivedWithHandler);
        Assert.Single(errors);
        Assert.Equal("event_stream", errors[0].Source);
        Assert.IsType<InvalidOperationException>(errors[0].Error);

        // Without error handler
        var eventsNoHandler = new EventSystem();
        bool receivedNoHandler = false;
        using IDisposable n1 = eventsNoHandler.Subscribe(_ => throw new InvalidOperationException("ignored"));
        using IDisposable n2 = eventsNoHandler.Subscribe(_ => receivedNoHandler = true);

        eventsNoHandler.Publish((seq, ts) => new TurnStartedEvent(seq, 1, ts, 1, ActorType.Ai, 0));
        Assert.True(receivedNoHandler);
    }

    [Fact]
    public void EventsProperty_SharesErrorHandler()
    {
        var errors = new List<(string Source, Exception Error)>();
        var events = new EventSystem((source, ex) => errors.Add((source, ex)));

        using IDisposable sub = events.Events.Subscribe("ui:toast", _ => throw new InvalidOperationException("bus_fail"));
        events.Events.Emit("ui:toast", "hello");

        Assert.Single(errors);
        Assert.Equal("custom_event:ui:toast", errors[0].Source);
    }

    [Fact]
    public async Task RegisterAndInvokeNotificationHook_ValidateArguments()
    {
        var events = new EventSystem();
        HookContext ctx = CreateContext(events);

        NotificationHook<BeforeGameStartPayload> defaultHook = default;
        Assert.Throws<ArgumentNullException>(() => events.RegisterHook(defaultHook, (_, _) => ValueTask.CompletedTask));
        Assert.Throws<ArgumentNullException>(() => events.RegisterHook(GameHooks.BeforeGameStart, null!));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            events.InvokeNotificationHookAsync(defaultHook, CreateStartPayload(), ctx).AsTask());
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            events.InvokeNotificationHookAsync(GameHooks.BeforeGameStart, null!, ctx).AsTask());
    }

    [Fact]
    public async Task NotificationHook_RunsInOrder_SupportsCustomHooks_AndIsolatesExceptions()
    {
        var errors = new List<(string Source, Exception Error)>();
        var events = new EventSystem((source, ex) => errors.Add((source, ex)));
        var log = new List<string>();
        var customHook = new NotificationHook<string>("custom:audit");

        // Invoking with no registered handlers is a safe no-op.
        await events.InvokeNotificationHookAsync(GameHooks.BeforeGameStart, CreateStartPayload(), CreateContext(events));

        IDisposable sub1 = events.RegisterHook(GameHooks.BeforeGameStart, async (payload, _) =>
        {
            await Task.Yield();
            log.Add($"start1:{payload.IsReset}");
        });
        using IDisposable sub2 = events.RegisterHook(GameHooks.BeforeGameStart, (_, _) =>
            throw new InvalidOperationException("start_fail"));
        using IDisposable sub3 = events.RegisterHook(GameHooks.BeforeGameStart, (_, _) =>
        {
            log.Add("start3");
            return ValueTask.CompletedTask;
        });
        using IDisposable customSub = events.RegisterHook(customHook, (msg, _) =>
        {
            log.Add($"custom:{msg}");
            return ValueTask.CompletedTask;
        });

        await events.InvokeNotificationHookAsync(GameHooks.BeforeGameStart, CreateStartPayload(), CreateContext(events));
        await events.InvokeNotificationHookAsync(customHook, "ok", CreateContext(events));

        Assert.Equal(["start1:False", "start3", "custom:ok"], log);
        Assert.Single(errors);
        Assert.Equal("hook:before_game_start", errors[0].Source);

        // Unsubscribing sub1 prevents it from running again.
        log.Clear();
        sub1.Dispose();
        sub1.Dispose();
        await events.InvokeNotificationHookAsync(GameHooks.BeforeGameStart, CreateStartPayload(), CreateContext(events));
        Assert.Equal(["start3"], log);

        // Without error handler, exceptions are still isolated.
        var noErrEvents = new EventSystem();
        bool reached = false;
        using IDisposable ne1 = noErrEvents.RegisterHook(GameHooks.GameShutdown, (_, _) =>
            throw new InvalidOperationException("shutdown_fail"));
        using IDisposable ne2 = noErrEvents.RegisterHook(GameHooks.GameShutdown, (_, _) =>
        {
            reached = true;
            return ValueTask.CompletedTask;
        });

        await noErrEvents.InvokeNotificationHookAsync(
            GameHooks.GameShutdown,
            new GameShutdownPayload(1, ShutdownReason.Finished, EndReason.Draw),
            CreateContext(noErrEvents));
        Assert.True(reached);
    }

    [Fact]
    public async Task NotificationHook_CancellationSemantics_DistinguishLinkedVsUnlinkedCancellation()
    {
        var errors = new List<(string Source, Exception Error)>();
        var events = new EventSystem((source, ex) => errors.Add((source, ex)));
        using var cts = new CancellationTokenSource();

        // Unlinked OperationCanceledException (ctx token NOT canceled) -> isolated & logged.
        bool afterUnlinked = false;
        using (events.RegisterHook(GameHooks.BeforeGameStart, (_, _) => throw new OperationCanceledException("rogue")))
        using (events.RegisterHook(GameHooks.BeforeGameStart, (_, _) =>
        {
            afterUnlinked = true;
            return ValueTask.CompletedTask;
        }))
        {
            await events.InvokeNotificationHookAsync(
                GameHooks.BeforeGameStart,
                CreateStartPayload(),
                CreateContext(events, cts.Token));
        }

        Assert.True(afterUnlinked);
        Assert.Single(errors);

        // Linked OperationCanceledException (ctx token IS canceled) -> propagates, NOT logged.
        errors.Clear();
        cts.Cancel();
        bool afterLinked = false;
        using (events.RegisterHook(GameHooks.BeforeGameStart, (_, ctx) =>
        {
            ctx.CancellationToken.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }))
        using (events.RegisterHook(GameHooks.BeforeGameStart, (_, _) =>
        {
            afterLinked = true;
            return ValueTask.CompletedTask;
        }))
        {
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                events.InvokeNotificationHookAsync(
                    GameHooks.BeforeGameStart,
                    CreateStartPayload(),
                    CreateContext(events, cts.Token)).AsTask());
        }

        Assert.False(afterLinked);
        Assert.Empty(errors);
    }

    [Fact]
    public async Task RegisterAndInvokeInterceptableHook_ValidateArguments()
    {
        var events = new EventSystem();
        HookContext ctx = CreateContext(events);

        InterceptableHook<BeforeMovePayload> defaultHook = default;
        Assert.Throws<ArgumentNullException>(() =>
            events.RegisterHook(defaultHook, (_, _) => ValueTask.FromResult(HookResult.Allow)));
        Assert.Throws<ArgumentNullException>(() => events.RegisterHook(GameHooks.BeforeMove, null!));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            events.InvokeInterceptableHookAsync(defaultHook, new BeforeMovePayload(1, new Coord(7, 7), 0), ctx).AsTask());
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            events.InvokeInterceptableHookAsync(GameHooks.BeforeMove, null!, ctx).AsTask());
    }

    [Fact]
    public async Task InterceptableHook_ShortCircuitsOnBlock_AndSupportsCustomHooks()
    {
        var events = new EventSystem();
        var log = new List<string>();
        var payload = new BeforeMovePayload(1, new Coord(7, 7), 0);

        // No handlers -> Allow
        HookResult emptyResult = await events.InvokeInterceptableHookAsync(GameHooks.BeforeMove, payload, CreateContext(events));
        Assert.Equal(HookResult.Allow, emptyResult);

        using IDisposable sub1 = events.RegisterHook(GameHooks.BeforeMove, async (_, _) =>
        {
            await Task.Yield();
            log.Add("h1");
            return HookResult.Allow;
        });
        IDisposable sub2 = events.RegisterHook(GameHooks.BeforeMove, (_, _) =>
        {
            log.Add("h2");
            return ValueTask.FromResult(HookResult.Block("restricted_zone"));
        });
        using IDisposable sub3 = events.RegisterHook(GameHooks.BeforeMove, (_, _) =>
        {
            log.Add("h3");
            return ValueTask.FromResult(HookResult.Allow);
        });

        HookResult blocked = await events.InvokeInterceptableHookAsync(GameHooks.BeforeMove, payload, CreateContext(events));
        Assert.True(blocked.IsBlocked);
        Assert.Equal("restricted_zone", blocked.Reason);
        Assert.Equal(["h1", "h2"], log);

        // After disposing blocking handler, remaining handlers run and allow.
        log.Clear();
        sub2.Dispose();
        sub2.Dispose();

        HookResult allowed = await events.InvokeInterceptableHookAsync(GameHooks.BeforeMove, payload, CreateContext(events));
        Assert.False(allowed.IsBlocked);
        Assert.Equal(["h1", "h3"], log);

        // Custom interceptable hook works identically.
        var customHook = new InterceptableHook<int>("custom:gate");
        using IDisposable customSub = events.RegisterHook(customHook, (value, _) =>
            ValueTask.FromResult(value > 10 ? HookResult.Block("too_high") : HookResult.Allow));

        HookResult customBlocked = await events.InvokeInterceptableHookAsync(customHook, 42, CreateContext(events));
        Assert.Equal(HookResult.Block("too_high"), customBlocked);
    }

    [Fact]
    public async Task InterceptableHook_HonorsFailOpenAndFailClosedPolicies()
    {
        var errors = new List<(string Source, Exception Error)>();
        var events = new EventSystem((source, ex) => errors.Add((source, ex)));
        var log = new List<string>();
        var payload = new BeforeUndoPayload(2, 1, 4);

        using IDisposable throwing = events.RegisterHook(GameHooks.BeforeUndo, (_, _) =>
            throw new InvalidOperationException("hook_boom"));
        using IDisposable followUp = events.RegisterHook(GameHooks.BeforeUndo, (_, _) =>
        {
            log.Add("followUp");
            return ValueTask.FromResult(HookResult.Allow);
        });

        // Default FailOpen: logs error, continues to followUp, returns Allow.
        HookResult failOpenResult = await events.InvokeInterceptableHookAsync(
            GameHooks.BeforeUndo,
            payload,
            CreateContext(events),
            HookErrorPolicy.FailOpen);

        Assert.False(failOpenResult.IsBlocked);
        Assert.Equal(["followUp"], log);
        Assert.Single(errors);
        Assert.Equal("hook:before_undo", errors[0].Source);

        // FailClosed: logs error, short-circuits immediately with HookResult.Block("hook_exception").
        log.Clear();
        errors.Clear();
        HookResult failClosedResult = await events.InvokeInterceptableHookAsync(
            GameHooks.BeforeUndo,
            payload,
            CreateContext(events),
            HookErrorPolicy.FailClosed);

        Assert.True(failClosedResult.IsBlocked);
        Assert.Equal("hook_exception", failClosedResult.Reason);
        Assert.Empty(log);
        Assert.Single(errors);

        // Without error handler, FailOpen and FailClosed still work.
        var noErrEvents = new EventSystem();
        using IDisposable ne = noErrEvents.RegisterHook(GameHooks.BeforeUndo, (_, _) =>
            throw new InvalidOperationException("boom"));
        HookResult noErrResult = await noErrEvents.InvokeInterceptableHookAsync(
            GameHooks.BeforeUndo,
            payload,
            CreateContext(noErrEvents),
            HookErrorPolicy.FailClosed);
        Assert.Equal(HookResult.Block("hook_exception"), noErrResult);
    }

    [Fact]
    public async Task InterceptableHook_CancellationSemantics_PropagateLinkedOnly()
    {
        var errors = new List<(string Source, Exception Error)>();
        var events = new EventSystem((source, ex) => errors.Add((source, ex)));
        var payload = new BeforeMovePayload(1, new Coord(7, 7), 0);
        using var cts = new CancellationTokenSource();

        // Unlinked OperationCanceledException -> treated as normal hook exception.
        using (events.RegisterHook(GameHooks.BeforeMove, (_, _) => throw new OperationCanceledException("rogue")))
        {
            HookResult result = await events.InvokeInterceptableHookAsync(
                GameHooks.BeforeMove,
                payload,
                CreateContext(events, cts.Token),
                HookErrorPolicy.FailClosed);

            Assert.Equal(HookResult.Block("hook_exception"), result);
            Assert.Single(errors);
        }

        // Linked OperationCanceledException -> propagates directly without logging even under FailClosed.
        errors.Clear();
        cts.Cancel();
        using (events.RegisterHook(GameHooks.BeforeMove, (_, ctx) =>
        {
            ctx.CancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(HookResult.Allow);
        }))
        {
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                events.InvokeInterceptableHookAsync(
                    GameHooks.BeforeMove,
                    payload,
                    CreateContext(events, cts.Token),
                    HookErrorPolicy.FailClosed).AsTask());
        }

        Assert.Empty(errors);
    }

    [Fact]
    public async Task Clear_RemovesAllStreamHookAndBusSubscriptions_AndOldHandlesDisposeSafely()
    {
        var events = new EventSystem();
        int streamCalls = 0;
        int notifyCalls = 0;
        int interceptCalls = 0;
        int busCalls = 0;

        IDisposable streamSub = events.Subscribe(_ => streamCalls++);
        IDisposable notifySub = events.RegisterHook(GameHooks.BeforeGameStart, (_, _) =>
        {
            notifyCalls++;
            return ValueTask.CompletedTask;
        });
        IDisposable interceptSub = events.RegisterHook(GameHooks.BeforeMove, (_, _) =>
        {
            interceptCalls++;
            return ValueTask.FromResult(HookResult.Block("old"));
        });
        IDisposable busSub = events.Events.Subscribe("ui:toast", _ => busCalls++);

        events.Clear();

        events.Publish((seq, ts) => new TurnStartedEvent(seq, 1, ts, 1, ActorType.Human, 0));
        await events.InvokeNotificationHookAsync(GameHooks.BeforeGameStart, CreateStartPayload(), CreateContext(events));
        HookResult result = await events.InvokeInterceptableHookAsync(
            GameHooks.BeforeMove,
            new BeforeMovePayload(1, new Coord(7, 7), 0),
            CreateContext(events));
        events.Events.Emit("ui:toast", "msg");

        Assert.Equal(0, streamCalls);
        Assert.Equal(0, notifyCalls);
        Assert.Equal(0, interceptCalls);
        Assert.Equal(0, busCalls);
        Assert.False(result.IsBlocked);

        // Old handles remain safe to dispose after Clear().
        streamSub.Dispose();
        notifySub.Dispose();
        interceptSub.Dispose();
        busSub.Dispose();
    }

    [Fact]
    public async Task ConcurrentOperations_AcrossStreamAndHooks_AreThreadSafe()
    {
        var events = new EventSystem();
        int streamCount = 0;
        int hookCount = 0;

        Task[] tasks = Enumerable.Range(0, 6)
            .Select(_ => Task.Run(async () =>
            {
                for (int i = 0; i < 50; i++)
                {
                    using IDisposable s = events.Subscribe(_ => Interlocked.Increment(ref streamCount));
                    using IDisposable h = events.RegisterHook(GameHooks.BeforeMove, (_, _) =>
                    {
                        Interlocked.Increment(ref hookCount);
                        return ValueTask.FromResult(HookResult.Allow);
                    });

                    events.Publish((seq, ts) => new TurnStartedEvent(seq, 1, ts, 1, ActorType.Human, i));
                    await events.InvokeInterceptableHookAsync(
                        GameHooks.BeforeMove,
                        new BeforeMovePayload(1, new Coord(7, 7), i),
                        CreateContext(events));
                }
            }))
            .ToArray();

        await Task.WhenAll(tasks);
        Assert.True(streamCount >= 300);
        Assert.True(hookCount >= 300);
    }

    private static HookContext CreateContext(EventSystem events, CancellationToken cancellationToken = default) =>
        new(
            SessionId: 1,
            State: ControllerState.Playing,
            MoveCount: 0,
            CurrentPlayer: 1,
            GetBoardSnapshot: static () => new BoardSnapshot(
                new byte[BoardSnapshot.CellCount],
                currentPlayer: 1,
                moveCount: 0,
                lastMove: null,
                rule: RuleKind.Freestyle),
            Events: events.Events,
            CancellationToken: cancellationToken);

    private static BeforeGameStartPayload CreateStartPayload() =>
        new(
            new ActorDescriptor("Black", ActorType.Human),
            new ActorDescriptor("White", ActorType.Ai),
            new MatchConfig(),
            IsReset: false);
}
