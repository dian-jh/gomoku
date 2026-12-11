namespace Gomoku.Core.Application.Events;

/// <summary>
/// Categorizes why a match session entered the shutdown lifecycle hook.
/// </summary>
public enum ShutdownReason
{
    Finished = 0,
    Aborted = 1,
    Disposed = 2,
}
