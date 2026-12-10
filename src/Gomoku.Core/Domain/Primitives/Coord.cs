namespace Gomoku.Core.Domain.Primitives;

/// <summary>
/// Logical 0-based board coordinate in the 15x15 playable grid.
/// </summary>
public readonly record struct Coord(int Row, int Col)
{
    public const int StandardBoardSize = 15;

    public bool IsInBounds(int boardSize = StandardBoardSize) =>
        Row >= 0 && Row < boardSize && Col >= 0 && Col < boardSize;
}
