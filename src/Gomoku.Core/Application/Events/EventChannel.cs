namespace Gomoku.Core.Application.Events;

/// <summary>
/// Strongly typed channel descriptor for publishing and subscribing on <see cref="ICustomEventBus"/>.
/// </summary>
public readonly record struct EventChannel<T>(string Name);
