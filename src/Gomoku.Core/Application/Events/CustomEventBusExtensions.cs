namespace Gomoku.Core.Application.Events;

/// <summary>
/// Strongly typed <see cref="EventChannel{T}"/> extension methods over <see cref="ICustomEventBus"/>.
/// </summary>
public static class CustomEventBusExtensions
{
    /// <summary>
    /// Subscribes a strongly typed handler to the specified <see cref="EventChannel{T}"/>.
    /// Throws <see cref="InvalidCastException"/> if a publisher emits a payload of an incompatible type on the same channel.
    /// </summary>
    public static IDisposable Subscribe<T>(
        this ICustomEventBus bus,
        EventChannel<T> channel,
        Action<T> handler)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentException.ThrowIfNullOrWhiteSpace(channel.Name);
        ArgumentNullException.ThrowIfNull(handler);

        return bus.Subscribe(channel.Name, payload =>
        {
            if (payload is T typed)
            {
                handler(typed);
                return;
            }

            throw new InvalidCastException(
                $"Channel '{channel.Name}' expected payload of type '{typeof(T).Name}', but received '{payload?.GetType().Name ?? "null"}'.");
        });
    }

    /// <summary>
    /// Emits a strongly typed payload to all subscribers on the specified <see cref="EventChannel{T}"/>.
    /// </summary>
    public static void Emit<T>(this ICustomEventBus bus, EventChannel<T> channel, T payload)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentException.ThrowIfNullOrWhiteSpace(channel.Name);
        ArgumentNullException.ThrowIfNull(payload);
        bus.Emit(channel.Name, payload);
    }
}
