namespace Gomoku.Core.Domain.Primitives;

/// <summary>
/// Natural rule-level status of the board.
/// </summary>
public enum BoardStatus
{
    Playing = 0,
    BlackWin = 1,
    WhiteWin = 2,
    Draw = 3,
}
