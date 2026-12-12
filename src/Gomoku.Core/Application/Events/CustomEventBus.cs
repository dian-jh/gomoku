using System.Collections.Immutable;

namespace Gomoku.Core.Application.Events;

/// <summary>
/// Thread-safe, snapshot-isolated publish/subscribe bus for custom cross-module channels.
/// </summary>
public sealed class CustomEventBus : ICustomEventBus
{
    private readonly Lock _syncRoot = new();
    private readonly Dictionary<string, ImmutableArray<SubscriptionEntry<Action<object?>>>> _channels = new(StringComparer.Ordinal);
    private readonly Action<string, Exception>? _onError;

    /// <summary>
    /// Initializes a new <see cref="CustomEventBus"/> with an optional error callback for isolated subscriber exceptions.
    /// </summary>
    public CustomEventBus(Action<string, Exception>? onError = null)
    {
        _onError = onError;
    }

    /// <inheritdoc />
    public IDisposable Subscribe(string channel, Action<object?> handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channel);
        ArgumentNullException.ThrowIfNull(handler);

        var entry = new SubscriptionEntry<Action<object?>>(handler);
        lock (_syncRoot)
        {
            _channels[channel] = _channels.TryGetValue(channel, out ImmutableArray<SubscriptionEntry<Action<object?>>> existing)
                ? existing.Add(entry)
                : [entry];
        }

        return new UnsubscribeHandle(() => Unsubscribe(channel, entry));
    }

    /// <inheritdoc />
    public void Emit(string channel, object? payload = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channel);

        ImmutableArray<SubscriptionEntry<Action<object?>>> snapshot;
        lock (_syncRoot)
        {
            if (!_channels.TryGetValue(channel, out snapshot))
            {
                return;
            }
        }

        foreach (SubscriptionEntry<Action<object?>> entry in snapshot)
        {
            try
            {
                entry.Handler(payload);
            }
            catch (Exception ex)
            {
                _onError?.Invoke($"custom_event:{channel}", ex);
            }
        }
    }

    internal void Clear()
    {
        lock (_syncRoot)
        {
            _channels.Clear();
        }
    }

    private void Unsubscribe(string channel, SubscriptionEntry<Action<object?>> entry)
    {
        lock (_syncRoot)
        {
            if (!_channels.TryGetValue(channel, out ImmutableArray<SubscriptionEntry<Action<object?>>> existing))
            {
                return;
            }

            ImmutableArray<SubscriptionEntry<Action<object?>>> updated = existing.Remove(entry);
            if (updated.IsEmpty)
            {
                _channels.Remove(channel);
            }
            else
            {
                _channels[channel] = updated;
            }
        }
    }
}
