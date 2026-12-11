namespace Gomoku.Core.Application.Events;

/// <summary>
/// Loosely coupled publish/subscribe event bus for custom cross-module channels.
/// Strongly typed <see cref="EventChannel{T}"/> helpers are provided via <see cref="CustomEventBusExtensions"/>.
/// </summary>
public interface ICustomEventBus
{
    /// <summary>
    /// Subscribes an untyped handler to the specified channel name.
    /// </summary>
    IDisposable Subscribe(string channel, Action<object?> handler);

    /// <summary>
    /// Emits an untyped payload to all subscribers on the specified channel name.
    /// </summary>
    void Emit(string channel, object? payload = null);
}
