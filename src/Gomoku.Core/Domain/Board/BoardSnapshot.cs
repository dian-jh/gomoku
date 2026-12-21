using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Domain.Board;

/// <summary>
/// Immutable, storage-agnostic snapshot of the 15x15 playable board state.
/// </summary>
public sealed record BoardSnapshot
{
    public const int BoardSize = Coord.StandardBoardSize;
    public const int CellCount = BoardSize * BoardSize;

    public BoardSnapshot(
        ReadOnlyMemory<byte> cells,
        int currentPlayer,
        int moveCount,
        Coord? lastMove,
        RuleKind rule)
        : this(CopyAndValidateCells(cells), currentPlayer, moveCount, lastMove, rule)
    {
    }

    private BoardSnapshot(
        byte[] ownedCells,
        int currentPlayer,
        int moveCount,
        Coord? lastMove,
        RuleKind rule)
    {
        if (currentPlayer is not (1 or 2))
        {
            throw new ArgumentOutOfRangeException(nameof(currentPlayer), currentPlayer, "Current player must be 1 (black) or 2 (white).");
        }

        if (moveCount is < 0 or > CellCount)
        {
            throw new ArgumentOutOfRangeException(nameof(moveCount), moveCount, "Move count must be within 0..225.");
        }

        if (lastMove is { } coord && !coord.IsInBounds(BoardSize))
        {
            throw new ArgumentOutOfRangeException(nameof(lastMove), lastMove, "Last move must be within 0..14.");
        }

        Cells = ownedCells;
        CurrentPlayer = currentPlayer;
        MoveCount = moveCount;
        LastMove = lastMove;
        Rule = rule;
    }

    internal static BoardSnapshot CreateOwned(
        byte[] ownedCells,
        int currentPlayer,
        int moveCount,
        Coord? lastMove,
        RuleKind rule) =>
        new(ownedCells, currentPlayer, moveCount, lastMove, rule);

    private static byte[] CopyAndValidateCells(ReadOnlyMemory<byte> cells)
    {
        if (cells.Length != CellCount)
        {
            throw new ArgumentException("Board snapshot must contain exactly 225 cells.", nameof(cells));
        }

        return cells.ToArray();
    }

    public ReadOnlyMemory<byte> Cells { get; }

    public int CurrentPlayer { get; }

    public int MoveCount { get; }

    public Coord? LastMove { get; }

    public RuleKind Rule { get; }

    public byte GetCell(int row, int col)
    {
        if ((uint)row >= BoardSize)
        {
            throw new ArgumentOutOfRangeException(nameof(row));
        }

        if ((uint)col >= BoardSize)
        {
            throw new ArgumentOutOfRangeException(nameof(col));
        }

        return Cells.Span[(row * BoardSize) + col];
    }

    public bool Equals(BoardSnapshot? other)
    {
        if (other is null)
        {
            return false;
        }

        return CurrentPlayer == other.CurrentPlayer
            && MoveCount == other.MoveCount
            && Nullable.Equals(LastMove, other.LastMove)
            && Rule == other.Rule
            && Cells.Span.SequenceEqual(other.Cells.Span);
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(CurrentPlayer);
        hash.Add(MoveCount);
        hash.Add(LastMove);
        hash.Add(Rule);
        hash.AddBytes(Cells.Span);
        return hash.ToHashCode();
    }
}
