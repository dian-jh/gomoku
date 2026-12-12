using Gomoku.Ai.Managed;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Tests.Ai;

public sealed class RandomSearchEngineTests
{
    private const int BoardSize = Coord.StandardBoardSize;
    private const int CellCount = BoardSize * BoardSize;

    [Fact]
    public void Search_OnEmptyBoardWithoutSeed_ReturnsValidEmptyCoord()
    {
        using var engine = new RandomSearchEngine();
        byte[] cells = new byte[CellCount];

        Coord move = engine.Search(cells, currentPlayer: 1, RuleKind.Freestyle, lastMove: null, rejectedMoves: []);

        Assert.True(move.IsInBounds(BoardSize));
        Assert.Equal(0, cells[(move.Row * BoardSize) + move.Col]);
    }

    [Fact]
    public void Search_WithOnlyOneEmptyCell_ReturnsThatCellAndDoesNotMutateInput()
    {
        using var engine = new RandomSearchEngine(seed: 42);
        byte[] cells = new byte[CellCount];
        Array.Fill(cells, (byte)1);
        var expected = new Coord(7, 9);
        cells[(expected.Row * BoardSize) + expected.Col] = 0;
        byte[] snapshotCopy = (byte[])cells.Clone();

        Coord move = engine.Search(cells, currentPlayer: 2, RuleKind.Freestyle, lastMove: new Coord(0, 0), rejectedMoves: []);

        Assert.Equal(expected, move);
        Assert.Equal(snapshotCopy, cells);
    }

    [Fact]
    public void Search_ExcludesRejectedMovesAndIgnoresOutOfBoundsRejections()
    {
        using var engine = new RandomSearchEngine(seed: 123);
        byte[] cells = new byte[CellCount];
        Array.Fill(cells, (byte)1);

        var rejectedA = new Coord(0, 0);
        var rejectedB = new Coord(14, 14);
        var onlyLegal = new Coord(7, 7);
        cells[(rejectedA.Row * BoardSize) + rejectedA.Col] = 0;
        cells[(rejectedB.Row * BoardSize) + rejectedB.Col] = 0;
        cells[(onlyLegal.Row * BoardSize) + onlyLegal.Col] = 0;

        Coord[] rejectedMoves = [rejectedA, rejectedB, new Coord(-1, 0), new Coord(15, 15)];

        Coord move = engine.Search(cells, currentPlayer: 1, RuleKind.Freestyle, lastMove: null, rejectedMoves);

        Assert.Equal(onlyLegal, move);
    }

    [Fact]
    public void Search_WithSameSeed_ProducesIdenticalMoveSequence()
    {
        using var engineA = new RandomSearchEngine(seed: 2026);
        using var engineB = new RandomSearchEngine(seed: 2026);
        byte[] cellsA = new byte[CellCount];
        byte[] cellsB = new byte[CellCount];

        for (int turn = 0; turn < 20; turn++)
        {
            int player = (turn & 1) == 0 ? 1 : 2;
            Coord moveA = engineA.Search(cellsA, player, RuleKind.Freestyle, lastMove: null, rejectedMoves: []);
            Coord moveB = engineB.Search(cellsB, player, RuleKind.Freestyle, lastMove: null, rejectedMoves: []);

            Assert.Equal(moveA, moveB);
            cellsA[(moveA.Row * BoardSize) + moveA.Col] = (byte)player;
            cellsB[(moveB.Row * BoardSize) + moveB.Col] = (byte)player;
        }
    }

    [Fact]
    public void Search_WhenCancelled_ThrowsOperationCanceledException()
    {
        using var engine = new RandomSearchEngine(seed: 7);
        byte[] cells = new byte[CellCount];
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var ex = Assert.Throws<OperationCanceledException>(() =>
            engine.Search(cells, currentPlayer: 1, RuleKind.Freestyle, lastMove: null, rejectedMoves: [], ct: cts.Token));

        Assert.Equal(cts.Token, ex.CancellationToken);
    }

    [Fact]
    public void Search_OnFullBoard_ThrowsInvalidOperationException()
    {
        using var engine = new RandomSearchEngine(seed: 1);
        byte[] cells = new byte[CellCount];
        Array.Fill(cells, (byte)2);

        Assert.Throws<InvalidOperationException>(() =>
            engine.Search(cells, currentPlayer: 1, RuleKind.Freestyle, lastMove: null, rejectedMoves: []));
    }

    [Fact]
    public void Search_WhenAllEmptyCellsRejected_ThrowsInvalidOperationException()
    {
        using var engine = new RandomSearchEngine(seed: 1);
        byte[] cells = new byte[CellCount];
        Array.Fill(cells, (byte)1);
        var emptyA = new Coord(2, 3);
        var emptyB = new Coord(4, 5);
        cells[(emptyA.Row * BoardSize) + emptyA.Col] = 0;
        cells[(emptyB.Row * BoardSize) + emptyB.Col] = 0;

        Assert.Throws<InvalidOperationException>(() =>
            engine.Search(cells, currentPlayer: 2, RuleKind.Freestyle, lastMove: null, rejectedMoves: [emptyA, emptyB]));
    }

    [Fact]
    public void Search_WithInvalidBoardLength_ThrowsArgumentException()
    {
        using var engine = new RandomSearchEngine(seed: 1);
        byte[] invalidCells = new byte[CellCount - 1];

        Assert.Throws<ArgumentException>(() =>
            engine.Search(invalidCells, currentPlayer: 1, RuleKind.Freestyle, lastMove: null, rejectedMoves: []));
    }

    [Fact]
    public void Search_WithNullRejectedMoves_ThrowsArgumentNullException()
    {
        using var engine = new RandomSearchEngine(seed: 1);
        byte[] cells = new byte[CellCount];

        Assert.Throws<ArgumentNullException>(() =>
            engine.Search(cells, currentPlayer: 1, RuleKind.Freestyle, lastMove: null, rejectedMoves: null!));
    }

    [Fact]
    public void Dispose_IsIdempotent()
    {
        var engine = new RandomSearchEngine(seed: 1);

        engine.Dispose();
        engine.Dispose();

        byte[] cells = new byte[CellCount];
        Coord move = engine.Search(cells, currentPlayer: 1, RuleKind.Freestyle, lastMove: null, rejectedMoves: []);
        Assert.True(move.IsInBounds(BoardSize));
    }
}
