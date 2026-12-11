namespace Gomoku.Core.Application.Events;

/// <summary>
/// Categorizes the terminal reason a match ended.
/// </summary>
public enum EndReason
{
    FiveInARow = 0,
    Draw = 1,
    Resign = 2,
    Timeout = 3,
    Forbidden = 4,
    IllegalMove = 5,
    Error = 6,
}
