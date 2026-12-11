namespace Gomoku.Core.Application.Actors;

/// <summary>
/// Immutable participant metadata exposed to events and hooks without leaking mutable <see cref="IActor"/> instances.
/// </summary>
public sealed record ActorDescriptor(string Name, ActorType Type);
