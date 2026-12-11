namespace Gomoku.Core.Application.Controller;

/// <summary>
/// Lifecycle state of a game controller, serving as the single source of truth (SSOT)
/// for whether a match is active or terminated.
/// </summary>
public enum ControllerState
{
    /// <summary>
    /// No active match is running.
    /// </summary>
    Idle = 0,

    /// <summary>
    /// A match is currently in progress.
    /// </summary>
    Playing = 1,

    /// <summary>
    /// The most recent match has terminated (by natural board outcome, resignation,
    /// timeout, illegal move forfeit, or error).
    /// </summary>
    Finished = 2,
}
