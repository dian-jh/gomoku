namespace Gomoku.Core.Domain.Primitives;

/// <summary>
/// Outcome of attempting to place a stone on the board.
/// </summary>
public enum MoveResult
{
    Invalid = -1,
    Continue = 0,
    BlackWin = 1,
    WhiteWin = 2,
    Draw = 3,
    Forbidden = 4,
}
