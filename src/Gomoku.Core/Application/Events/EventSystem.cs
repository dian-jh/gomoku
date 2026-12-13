using System.Collections.Immutable;

namespace Gomoku.Core.Application.Events;

/// <summary>
/// Thread-agnostic three-tier event system providing a read-only <see cref="GameEvent"/> stream,
/// open strongly typed lifecycle hooks, and a custom pub/sub event bus.
/// </summary>
public sealed class EventSystem : IEventSystem
{
    private readonly Lock _syncRoot = new();
    private readonly Action<string, Exception>? _onError;
    private readonly CustomEventBus _customEventBus;
    private readonly Dictionary<(string Name, Type PayloadType), ImmutableArray<SubscriptionEntry<Delegate>>> _notificationHooks = [];
    private readonly Dictionary<(string Name, Type PayloadType), ImmutableArray<SubscriptionEntry<Delegate>>> _interceptableHooks = [];
    private ImmutableArray<SubscriptionEntry<Action<GameEvent>>> _streamListeners = [];
    private long _seq;
    private int _notificationHookCount;
    private int _interceptableHookCount;

    /// <summary>
    /// Initializes a new <see cref="EventSystem"/> with an optional error callback for isolated listener and hook exceptions.
    /// </summary>
    public EventSystem(Action<string, Exception>? onError = null)
    {
        _onError = onError;
        _customEventBus = new CustomEventBus(onError);
    }

    /// <inheritdoc />
    public ICustomEventBus Events => _customEventBus;

    internal long CurrentSeq => Volatile.Read(ref _seq);

    internal long NextSeq() => Interlocked.Increment(ref _seq);

    internal bool HasNotificationHandlers<TPayload>(NotificationHook<TPayload> hook)
        where TPayload : notnull
    {
        if (Volatile.Read(ref _notificationHookCount) == 0)
        {
            return false;
        }

        return !GetHookSnapshot(_notificationHooks, (hook.Name, typeof(TPayload))).IsEmpty;
    }

    internal bool HasInterceptableHandlers<TPayload>(InterceptableHook<TPayload> hook)
        where TPayload : notnull
    {
        if (Volatile.Read(ref _interceptableHookCount) == 0)
        {
            return false;
        }

        return !GetHookSnapshot(_interceptableHooks, (hook.Name, typeof(TPayload))).IsEmpty;
    }

    /// <inheritdoc />
    public IDisposable Subscribe(Action<GameEvent> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);

        var entry = new SubscriptionEntry<Action<GameEvent>>(listener);
        lock (_syncRoot)
        {
            _streamListeners = _streamListeners.Add(entry);
        }

        return new UnsubscribeHandle(() => RemoveStreamListener(entry));
    }

    /// <inheritdoc />
    public IDisposable RegisterHook<TPayload>(
        NotificationHook<TPayload> hook,
        Func<TPayload, HookContext, ValueTask> handler)
        where TPayload : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hook.Name);
        ArgumentNullException.ThrowIfNull(handler);

        return AddHook(_notificationHooks, ref _notificationHookCount, (hook.Name, typeof(TPayload)), handler);
    }

    /// <inheritdoc />
    public IDisposable RegisterHook<TPayload>(
        InterceptableHook<TPayload> hook,
        Func<TPayload, HookContext, ValueTask<HookResult>> handler)
        where TPayload : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hook.Name);
        ArgumentNullException.ThrowIfNull(handler);

        return AddHook(_interceptableHooks, ref _interceptableHookCount, (hook.Name, typeof(TPayload)), handler);
    }

    internal TEvent Publish<TEvent>(Func<long, long, TEvent> eventFactory)
        where TEvent : GameEvent
    {
        ArgumentNullException.ThrowIfNull(eventFactory);

        long seq = NextSeq();
        long timestampMs = Environment.TickCount64;
        TEvent gameEvent = eventFactory(seq, timestampMs);
        Publish(gameEvent);
        return gameEvent;
    }

    internal void Publish(GameEvent gameEvent)
    {
        ArgumentNullException.ThrowIfNull(gameEvent);

        ImmutableArray<SubscriptionEntry<Action<GameEvent>>> snapshot;
        lock (_syncRoot)
        {
            snapshot = _streamListeners;
        }

        foreach (SubscriptionEntry<Action<GameEvent>> entry in snapshot)
        {
            try
            {
                entry.Handler(gameEvent);
            }
            catch (Exception ex)
            {
                _onError?.Invoke("event_stream", ex);
            }
        }
    }

    internal async ValueTask InvokeNotificationHookAsync<TPayload>(
        NotificationHook<TPayload> hook,
        TPayload payload,
        HookContext context)
        where TPayload : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hook.Name);
        ArgumentNullException.ThrowIfNull(payload);

        ImmutableArray<SubscriptionEntry<Delegate>> snapshot =
            GetHookSnapshot(_notificationHooks, (hook.Name, typeof(TPayload)));

        foreach (SubscriptionEntry<Delegate> entry in snapshot)
        {
            var handler = (Func<TPayload, HookContext, ValueTask>)entry.Handler;
            try
            {
                await handler(payload, context).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _onError?.Invoke($"hook:{hook.Name}", ex);
            }
        }
    }

    internal async ValueTask<HookResult> InvokeInterceptableHookAsync<TPayload>(
        InterceptableHook<TPayload> hook,
        TPayload payload,
        HookContext context,
        HookErrorPolicy errorPolicy = HookErrorPolicy.FailOpen)
        where TPayload : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hook.Name);
        ArgumentNullException.ThrowIfNull(payload);

        ImmutableArray<SubscriptionEntry<Delegate>> snapshot =
            GetHookSnapshot(_interceptableHooks, (hook.Name, typeof(TPayload)));

        foreach (SubscriptionEntry<Delegate> entry in snapshot)
        {
            var handler = (Func<TPayload, HookContext, ValueTask<HookResult>>)entry.Handler;
            HookResult result;
            try
            {
                result = await handler(payload, context).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _onError?.Invoke($"hook:{hook.Name}", ex);
                if (errorPolicy == HookErrorPolicy.FailClosed)
                {
                    return HookResult.Block("hook_exception");
                }

                continue;
            }

            if (result.IsBlocked)
            {
                return result;
            }
        }

        return HookResult.Allow;
    }

    internal void Clear()
    {
        lock (_syncRoot)
        {
            _streamListeners = [];
            _notificationHooks.Clear();
            _interceptableHooks.Clear();
            Volatile.Write(ref _notificationHookCount, 0);
            Volatile.Write(ref _interceptableHookCount, 0);
        }

        _customEventBus.Clear();
    }

    private void RemoveStreamListener(SubscriptionEntry<Action<GameEvent>> entry)
    {
        lock (_syncRoot)
        {
            _streamListeners = _streamListeners.Remove(entry);
        }
    }

    private UnsubscribeHandle AddHook(
        Dictionary<(string Name, Type PayloadType), ImmutableArray<SubscriptionEntry<Delegate>>> table,
        ref int counter,
        (string Name, Type PayloadType) key,
        Delegate handler)
    {
        var entry = new SubscriptionEntry<Delegate>(handler);
        lock (_syncRoot)
        {
            table[key] = table.TryGetValue(key, out ImmutableArray<SubscriptionEntry<Delegate>> existing)
                ? existing.Add(entry)
                : [entry];
            Interlocked.Increment(ref counter);
        }

        bool isNotification = ReferenceEquals(table, _notificationHooks);
        return new UnsubscribeHandle(() => RemoveHook(table, isNotification, key, entry));
    }

    private void RemoveHook(
        Dictionary<(string Name, Type PayloadType), ImmutableArray<SubscriptionEntry<Delegate>>> table,
        bool isNotification,
        (string Name, Type PayloadType) key,
        SubscriptionEntry<Delegate> entry)
    {
        lock (_syncRoot)
        {
            if (!table.TryGetValue(key, out ImmutableArray<SubscriptionEntry<Delegate>> existing))
            {
                return;
            }

            ImmutableArray<SubscriptionEntry<Delegate>> updated = existing.Remove(entry);
            if (updated.Length == existing.Length)
            {
                return;
            }

            if (isNotification)
            {
                Interlocked.Decrement(ref _notificationHookCount);
            }
            else
            {
                Interlocked.Decrement(ref _interceptableHookCount);
            }

            if (updated.IsEmpty)
            {
                table.Remove(key);
            }
            else
            {
                table[key] = updated;
            }
        }
    }

    private ImmutableArray<SubscriptionEntry<Delegate>> GetHookSnapshot(
        Dictionary<(string Name, Type PayloadType), ImmutableArray<SubscriptionEntry<Delegate>>> table,
        (string Name, Type PayloadType) key)
    {
        lock (_syncRoot)
        {
            return table.TryGetValue(key, out ImmutableArray<SubscriptionEntry<Delegate>> existing)
                ? existing
                : [];
        }
    }
}
