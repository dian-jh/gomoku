namespace Gomoku.Core.Application.Events;

/// <summary>
/// Zero-allocation result returned by interceptable lifecycle hooks.
/// </summary>
public readonly record struct HookResult(bool IsBlocked, string? Reason = null)
{
    /// <summary>
    /// Allows the intercepted action to proceed.
    /// </summary>
    public static HookResult Allow => default;

    /// <summary>
    /// Blocks the intercepted action with an explanatory reason.
    /// </summary>
    public static HookResult Block(string reason) => new(true, reason);
}
