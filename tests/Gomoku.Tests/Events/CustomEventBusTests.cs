using Gomoku.Core.Application.Events;

namespace Gomoku.Tests.Events;

public sealed class CustomEventBusTests
{
    [Fact]
    public void SubscribeAndEmit_ValidateArguments()
    {
        var bus = new CustomEventBus();

        Assert.Throws<ArgumentNullException>(() => bus.Subscribe(null!, _ => { }));
        Assert.Throws<ArgumentException>(() => bus.Subscribe(string.Empty, _ => { }));
        Assert.Throws<ArgumentException>(() => bus.Subscribe("   ", _ => { }));
        Assert.Throws<ArgumentNullException>(() => bus.Subscribe("ui:toast", null!));

        Assert.Throws<ArgumentNullException>(() => bus.Emit(null!));
        Assert.Throws<ArgumentException>(() => bus.Emit(string.Empty));
        Assert.Throws<ArgumentException>(() => bus.Emit("   "));
    }

    [Fact]
    public void Emit_WithoutSubscribers_IsNoOp()
    {
        var bus = new CustomEventBus();
        bus.Emit("ai:search_progress", new { Depth = 3 });
    }

    [Fact]
    public void SubscribeAndEmit_DeliverInRegistrationOrder_AndSupportTypedChannels()
    {
        var bus = new CustomEventBus();
        var log = new List<string>();
        var channel = new EventChannel<string>("ui:toast");

        using IDisposable sub1 = bus.Subscribe("ui:toast", payload => log.Add($"raw1:{payload}"));
        using IDisposable sub2 = bus.Subscribe(channel, msg => log.Add($"typed:{msg}"));
        using IDisposable sub3 = bus.Subscribe("ui:toast", payload => log.Add($"raw2:{payload}"));

        bus.Emit(channel, "hello");

        Assert.Equal(["raw1:hello", "typed:hello", "raw2:hello"], log);
    }

    [Fact]
    public void Dispose_IsIdempotent_AndRemovesOnlyTargetRegistration()
    {
        var bus = new CustomEventBus();
        int count = 0;
        Action<object?> handler = _ => count++;

        IDisposable first = bus.Subscribe("ui:sound", handler);
        using IDisposable second = bus.Subscribe("ui:sound", handler);

        bus.Emit("ui:sound");
        Assert.Equal(2, count);

        first.Dispose();
        first.Dispose(); // idempotent second dispose must not remove 'second'

        bus.Emit("ui:sound");
        Assert.Equal(3, count);
    }

    [Fact]
    public void Emit_UsesSnapshotIsolation_WhenHandlersMutateSubscriptionsDuringCallback()
    {
        var bus = new CustomEventBus();
        var log = new List<string>();
        IDisposable? selfSub = null;
        IDisposable? lateSub = null;

        selfSub = bus.Subscribe("ui:notify", _ =>
        {
            log.Add("first");
            selfSub!.Dispose();
            lateSub = bus.Subscribe("ui:notify", _ => log.Add("late"));
        });

        using IDisposable secondSub = bus.Subscribe("ui:notify", _ => log.Add("second"));

        bus.Emit("ui:notify");
        Assert.Equal(["first", "second"], log);

        log.Clear();
        bus.Emit("ui:notify");
        Assert.Equal(["second", "late"], log);

        lateSub?.Dispose();
    }

    [Fact]
    public void Emit_IsolatesSubscriberExceptions_AndReportsToErrorHandler()
    {
        var errors = new List<(string Source, Exception Error)>();
        var bus = new CustomEventBus((source, ex) => errors.Add((source, ex)));
        var log = new List<string>();
        var channel = new EventChannel<int>("bench:metric");

        using IDisposable sub1 = bus.Subscribe("bench:metric", _ => log.Add("before"));
        using IDisposable sub2 = bus.Subscribe(channel, _ => log.Add("typed"));
        using IDisposable sub3 = bus.Subscribe("bench:metric", _ => throw new InvalidOperationException("boom"));
        using IDisposable sub4 = bus.Subscribe("bench:metric", _ => log.Add("after"));

        // Wrong payload type triggers InvalidCastException inside typed wrapper, plus sub3 throws InvalidOperationException.
        bus.Emit("bench:metric", "not_an_int");

        Assert.Equal(["before", "after"], log);
        Assert.Equal(2, errors.Count);
        Assert.Equal("custom_event:bench:metric", errors[0].Source);
        Assert.IsType<InvalidCastException>(errors[0].Error);
        Assert.Equal("custom_event:bench:metric", errors[1].Source);
        Assert.IsType<InvalidOperationException>(errors[1].Error);
    }

    [Fact]
    public void Emit_WithoutErrorHandler_StillIsolatesExceptions()
    {
        var bus = new CustomEventBus();
        bool secondCalled = false;

        using IDisposable sub1 = bus.Subscribe("ui:alert", _ => throw new InvalidOperationException("ignored"));
        using IDisposable sub2 = bus.Subscribe("ui:alert", _ => secondCalled = true);

        bus.Emit("ui:alert");

        Assert.True(secondCalled);
    }

    [Fact]
    public void Clear_RemovesAllSubscribers_AndOldHandlesRemainSafeToDispose()
    {
        var bus = new CustomEventBus();
        int oldCalls = 0;
        int newCalls = 0;

        IDisposable oldSubA = bus.Subscribe("chan:a", _ => oldCalls++);
        IDisposable oldSubB = bus.Subscribe("chan:b", _ => oldCalls++);

        bus.Clear();

        bus.Emit("chan:a");
        bus.Emit("chan:b");
        Assert.Equal(0, oldCalls);

        using IDisposable newSubA = bus.Subscribe("chan:a", _ => newCalls++);

        // Disposing handles from before Clear() must be safe whether channel is absent or re-populated.
        oldSubA.Dispose();
        oldSubB.Dispose();

        bus.Emit("chan:a");
        Assert.Equal(0, oldCalls);
        Assert.Equal(1, newCalls);
    }

    [Fact]
    public async Task ConcurrentSubscribeEmitAndDispose_AreThreadSafe()
    {
        var bus = new CustomEventBus();
        int observed = 0;

        Task[] workers = Enumerable.Range(0, 8)
            .Select(workerId => Task.Run(() =>
            {
                for (int i = 0; i < 100; i++)
                {
                    using IDisposable sub = bus.Subscribe("stress:chan", _ => Interlocked.Increment(ref observed));
                    bus.Emit("stress:chan", workerId);
                }
            }))
            .ToArray();

        await Task.WhenAll(workers);
        Assert.True(observed >= 800);
    }
}
