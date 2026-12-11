namespace Gomoku.Core.Application.Events;

/// <summary>
/// Categorizes why an active match session was aborted prior to natural completion.
/// </summary>
public enum AbortReason
{
    Restarted = 0,
    Cancelled = 1,
    Disposed = 2,
}
