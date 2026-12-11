namespace Gomoku.Core.Application.Events;

/// <summary>
/// Determines how exceptions thrown by interceptable lifecycle hooks are handled.
/// </summary>
public enum HookErrorPolicy
{
    FailOpen = 0,
    FailClosed = 1,
}
