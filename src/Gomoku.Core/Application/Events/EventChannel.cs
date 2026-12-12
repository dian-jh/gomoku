namespace Gomoku.Core.Application.Events;

/// <summary>
/// Strongly typed channel descriptor for publishing and subscribing non-null payloads on <see cref="ICustomEventBus"/>.
/// </summary>
public readonly record struct EventChannel<T>
    where T : notnull
{
    public EventChannel(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    public string Name { get; }
}
