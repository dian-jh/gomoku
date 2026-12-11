using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Tests.Domain;

public sealed class BoardSnapshotTests
{
    [Fact]
    public void Constructor_ValidArguments_SetsAllProperties()
    {
        var cells = new byte[BoardSnapshot.CellCount];
        cells[(7 * BoardSnapshot.BoardSize) + 7] = 1;
        var lastMove = new Coord(7, 7);

        var snapshot = new BoardSnapshot(cells, currentPlayer: 2, moveCount: 1, lastMove: lastMove, rule: RuleKind.Renju);

        Assert.Equal(BoardSnapshot.CellCount, snapshot.Cells.Length);
        Assert.Equal(1, snapshot.Cells.Span[(7 * BoardSnapshot.BoardSize) + 7]);
        Assert.Equal(2, snapshot.CurrentPlayer);
        Assert.Equal(1, snapshot.MoveCount);
        Assert.Equal(lastMove, snapshot.LastMove);
        Assert.Equal(RuleKind.Renju, snapshot.Rule);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(224)]
    [InlineData(226)]
    public void Constructor_InvalidCellLength_ThrowsArgumentException(int length)
    {
        var cells = new byte[length];

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            new BoardSnapshot(cells, currentPlayer: 1, moveCount: 0, lastMove: null, rule: RuleKind.Freestyle));

        Assert.Equal("cells", exception.ParamName);
    }

    [Fact]
    public void Constructor_CopiesCellsDefensively_SoSourceMutationDoesNotAffectSnapshot()
    {
        var cells = new byte[BoardSnapshot.CellCount];
        cells[(7 * BoardSnapshot.BoardSize) + 7] = 1;

        var snapshot = new BoardSnapshot(cells, currentPlayer: 2, moveCount: 1, lastMove: new Coord(7, 7), rule: RuleKind.Freestyle);
        int hashBefore = snapshot.GetHashCode();

        cells[(7 * BoardSnapshot.BoardSize) + 7] = 2;
        cells[0] = 1;

        Assert.Equal(1, snapshot.GetCell(7, 7));
        Assert.Equal(0, snapshot.GetCell(0, 0));
        Assert.Equal(hashBefore, snapshot.GetHashCode());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(3)]
    public void Constructor_InvalidCurrentPlayer_ThrowsArgumentOutOfRangeException(int currentPlayer)
    {
        var cells = new byte[BoardSnapshot.CellCount];

        ArgumentOutOfRangeException exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new BoardSnapshot(cells, currentPlayer: currentPlayer, moveCount: 0, lastMove: null, rule: RuleKind.Freestyle));

        Assert.Equal("currentPlayer", exception.ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(226)]
    public void Constructor_InvalidMoveCount_ThrowsArgumentOutOfRangeException(int moveCount)
    {
        var cells = new byte[BoardSnapshot.CellCount];

        ArgumentOutOfRangeException exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new BoardSnapshot(cells, currentPlayer: 1, moveCount: moveCount, lastMove: null, rule: RuleKind.Freestyle));

        Assert.Equal("moveCount", exception.ParamName);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(15, 0)]
    [InlineData(0, -1)]
    [InlineData(0, 15)]
    public void Constructor_OutOfBoundsLastMove_ThrowsArgumentOutOfRangeException(int row, int col)
    {
        var cells = new byte[BoardSnapshot.CellCount];

        ArgumentOutOfRangeException exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new BoardSnapshot(cells, currentPlayer: 1, moveCount: 1, lastMove: new Coord(row, col), rule: RuleKind.Freestyle));

        Assert.Equal("lastMove", exception.ParamName);
    }

    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(7, 7, 2)]
    [InlineData(14, 14, 1)]
    public void GetCell_ValidCoordinates_ReturnsCellValue(int row, int col, byte expected)
    {
        var cells = new byte[BoardSnapshot.CellCount];
        cells[(row * BoardSnapshot.BoardSize) + col] = expected;
        var snapshot = new BoardSnapshot(cells, currentPlayer: 1, moveCount: 1, lastMove: new Coord(row, col), rule: RuleKind.Standard);

        byte actual = snapshot.GetCell(row, col);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(-1, 0, "row")]
    [InlineData(15, 0, "row")]
    [InlineData(0, -1, "col")]
    [InlineData(0, 15, "col")]
    public void GetCell_OutOfRangeCoordinates_ThrowsArgumentOutOfRangeException(int row, int col, string expectedParam)
    {
        var cells = new byte[BoardSnapshot.CellCount];
        var snapshot = new BoardSnapshot(cells, currentPlayer: 1, moveCount: 0, lastMove: null, rule: RuleKind.Freestyle);

        ArgumentOutOfRangeException exception = Assert.Throws<ArgumentOutOfRangeException>(() => snapshot.GetCell(row, col));

        Assert.Equal(expectedParam, exception.ParamName);
    }

    [Fact]
    public void Equality_ComparesBoardContentAndMetadataByValue()
    {
        var cellsA = new byte[BoardSnapshot.CellCount];
        var cellsB = new byte[BoardSnapshot.CellCount];
        cellsA[(7 * BoardSnapshot.BoardSize) + 7] = 1;
        cellsB[(7 * BoardSnapshot.BoardSize) + 7] = 1;

        var snapA = new BoardSnapshot(cellsA, currentPlayer: 2, moveCount: 1, lastMove: new Coord(7, 7), rule: RuleKind.Freestyle);
        var snapB = new BoardSnapshot(cellsB, currentPlayer: 2, moveCount: 1, lastMove: new Coord(7, 7), rule: RuleKind.Freestyle);

        Assert.True(snapA.Equals(snapB));
        Assert.Equal(snapA, snapB);
        Assert.Equal(snapA.GetHashCode(), snapB.GetHashCode());
        Assert.False(snapA.Equals(null));

        var diffCells = new byte[BoardSnapshot.CellCount];
        diffCells[(7 * BoardSnapshot.BoardSize) + 7] = 2;
        Assert.NotEqual(snapA, new BoardSnapshot(diffCells, currentPlayer: 2, moveCount: 1, lastMove: new Coord(7, 7), rule: RuleKind.Freestyle));
        Assert.NotEqual(snapA, new BoardSnapshot(cellsB, currentPlayer: 1, moveCount: 1, lastMove: new Coord(7, 7), rule: RuleKind.Freestyle));
        Assert.NotEqual(snapA, new BoardSnapshot(cellsB, currentPlayer: 2, moveCount: 2, lastMove: new Coord(7, 7), rule: RuleKind.Freestyle));
        Assert.NotEqual(snapA, new BoardSnapshot(cellsB, currentPlayer: 2, moveCount: 1, lastMove: new Coord(7, 8), rule: RuleKind.Freestyle));
        Assert.NotEqual(snapA, new BoardSnapshot(cellsB, currentPlayer: 2, moveCount: 1, lastMove: null, rule: RuleKind.Freestyle));
        Assert.NotEqual(snapA, new BoardSnapshot(cellsB, currentPlayer: 2, moveCount: 1, lastMove: new Coord(7, 7), rule: RuleKind.Renju));

        var emptyA = new BoardSnapshot(new byte[BoardSnapshot.CellCount], currentPlayer: 1, moveCount: 0, lastMove: null, rule: RuleKind.Freestyle);
        var emptyB = new BoardSnapshot(new byte[BoardSnapshot.CellCount], currentPlayer: 1, moveCount: 0, lastMove: null, rule: RuleKind.Freestyle);
        Assert.Equal(emptyA, emptyB);
        Assert.Equal(emptyA.GetHashCode(), emptyB.GetHashCode());
    }
}
