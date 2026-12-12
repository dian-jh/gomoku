namespace Gomoku.Core.Application.Events;

/// <summary>
/// Three-tier event system contract exposing the read-only event stream, open lifecycle hook table, and custom pub/sub bus.
/// </summary>
public interface IEventSystem
{
    /// <summary>
    /// Cross-module publish/subscribe bus for custom channels.
    /// </summary>
    ICustomEventBus Events { get; }

    /// <summary>
    /// Subscribes a read-only observer to the unified <see cref="GameEvent"/> stream.
    /// </summary>
    IDisposable Subscribe(Action<GameEvent> listener);

    /// <summary>
    /// Registers a handler for a non-interceptable lifecycle hook.
    /// </summary>
    IDisposable RegisterHook<TPayload>(
        NotificationHook<TPayload> hook,
        Func<TPayload, HookContext, ValueTask> handler)
        where TPayload : notnull;

    /// <summary>
    /// Registers a handler for an interceptable lifecycle hook.
    /// </summary>
    IDisposable RegisterHook<TPayload>(
        InterceptableHook<TPayload> hook,
        Func<TPayload, HookContext, ValueTask<HookResult>> handler)
        where TPayload : notnull;
}
