namespace Gomoku.Core.Application.Events;

/// <summary>
/// Strongly typed descriptor for a non-interceptable lifecycle notification hook.
/// </summary>
public readonly record struct NotificationHook<TPayload>
    where TPayload : notnull
{
    public NotificationHook(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    public string Name { get; }
}

/// <summary>
/// Strongly typed descriptor for an interceptable lifecycle hook that returns a <see cref="HookResult"/>.
/// </summary>
public readonly record struct InterceptableHook<TPayload>
    where TPayload : notnull
{
    public InterceptableHook(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    public string Name { get; }
}
