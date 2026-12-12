using System.Collections.Immutable;
using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;
using Gomoku.Core.Domain.Rules;

namespace Gomoku.Tests.Domain;

public sealed class BoardTests
{
    [Fact]
    public void Constructor_DefaultFreestyle_InitializesCleanPlayableBoard()
    {
        var board = new Board();

        Assert.Equal(0, board.MoveCount);
        Assert.Equal(BoardStatus.Playing, board.Status);
        Assert.Equal(RuleKind.Freestyle, board.Rule);
        Assert.Equal(1, board.CurrentPlayer);
        Assert.Null(board.LastMove);
        Assert.Empty(board.GetMoveHistory());
        Assert.Empty(board.GetWinningLine());

        for (int row = 0; row < Coord.StandardBoardSize; row++)
        {
            for (int col = 0; col < Coord.StandardBoardSize; col++)
            {
                Assert.Equal(0, board.GetCell(row, col));
            }
        }
    }

    [Theory]
    [InlineData(RuleKind.Standard)]
    [InlineData(RuleKind.Renju)]
    public void Constructor_UnsupportedRule_ThrowsNotSupportedException(RuleKind unsupportedRule)
    {
        Assert.Throws<NotSupportedException>(() => new Board(unsupportedRule));
    }

    [Fact]
    public void InternalConstructor_NullFactory_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new Board(null!));
    }

    [Fact]
    public void CanPlaceMove_ValidatesBoundsOccupancyAndBoardStatus()
    {
        var board = new Board();

        Assert.True(board.CanPlaceMove(new Coord(0, 0)));
        Assert.True(board.CanPlaceMove(new Coord(7, 7)));
        Assert.True(board.CanPlaceMove(new Coord(14, 14)));
        Assert.False(board.CanPlaceMove(new Coord(-1, 0)));
        Assert.False(board.CanPlaceMove(new Coord(15, 0)));
        Assert.False(board.CanPlaceMove(new Coord(0, -1)));
        Assert.False(board.CanPlaceMove(new Coord(0, 15)));

        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(7, 7)));
        Assert.False(board.CanPlaceMove(new Coord(7, 7)));

        PlayBlackWin(board);
        Assert.False(board.CanPlaceMove(new Coord(14, 14)));
    }

    [Fact]
    public void PlaceMove_AlternatesPlayersUpdatesHistoryAndRejectsInvalidMoves()
    {
        var board = new Board();

        Assert.Equal(MoveResult.Invalid, board.PlaceMove(new Coord(-1, 7)));
        Assert.Equal(MoveResult.Invalid, board.PlaceMove(new Coord(7, 15)));
        Assert.Equal(0, board.MoveCount);

        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(7, 7)));
        Assert.Equal(1, board.MoveCount);
        Assert.Equal(2, board.CurrentPlayer);
        Assert.Equal(new Coord(7, 7), board.LastMove);
        Assert.Equal(1, board.GetCell(7, 7));

        Assert.Equal(MoveResult.Invalid, board.PlaceMove(new Coord(7, 7)));
        Assert.Equal(1, board.MoveCount);

        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(7, 8)));
        Assert.Equal(2, board.MoveCount);
        Assert.Equal(1, board.CurrentPlayer);
        Assert.Equal(new Coord(7, 8), board.LastMove);
        Assert.Equal(2, board.GetCell(7, 8));
        Assert.Equal<Coord>([new Coord(7, 7), new Coord(7, 8)], board.GetMoveHistory());
    }

    [Fact]
    public void PlaceMove_BlackWin_SetsTerminalStateWinningLineAndBlocksFurtherActions()
    {
        var board = new Board();

        MoveResult finalResult = PlayBlackWin(board);

        Assert.Equal(MoveResult.BlackWin, finalResult);
        Assert.Equal(BoardStatus.BlackWin, board.Status);
        Assert.Equal<Coord>(
            [new Coord(0, 0), new Coord(0, 1), new Coord(0, 2), new Coord(0, 3), new Coord(0, 4)],
            board.GetWinningLine());
        Assert.Equal(MoveResult.Invalid, board.PlaceMove(new Coord(5, 5)));
        Assert.False(board.Undo());
    }

    [Fact]
    public void PlaceMove_WhiteWin_SetsWhiteWinStatusAndWinningLine()
    {
        var board = new Board();

        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(0, 0))); // B1
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(1, 0))); // W1
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(0, 1))); // B2
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(1, 1))); // W2
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(0, 2))); // B3
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(1, 2))); // W3
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(0, 3))); // B4
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(1, 3))); // W4
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(5, 5))); // B5 (non-winning)

        MoveResult result = board.PlaceMove(new Coord(1, 4)); // W5

        Assert.Equal(MoveResult.WhiteWin, result);
        Assert.Equal(BoardStatus.WhiteWin, board.Status);
        Assert.Equal<Coord>(
            [new Coord(1, 0), new Coord(1, 1), new Coord(1, 2), new Coord(1, 3), new Coord(1, 4)],
            board.GetWinningLine());
        Assert.False(board.Undo());
    }

    [Fact]
    public void PlaceMove_FullBoardWithoutWin_ReturnsDrawAndBlocksUndo()
    {
        var board = new Board();
        var blackMoves = new List<Coord>(113);
        var whiteMoves = new List<Coord>(112);

        // Alternating 2x1 stripes shifted every row: max contiguous run is 2 in all 4 directions,
        // with exactly 113 Black and 112 White cells.
        for (int row = 0; row < Coord.StandardBoardSize; row++)
        {
            for (int col = 0; col < Coord.StandardBoardSize; col++)
            {
                if (((row + (col / 2)) & 1) == 0)
                {
                    blackMoves.Add(new Coord(row, col));
                }
                else
                {
                    whiteMoves.Add(new Coord(row, col));
                }
            }
        }

        Assert.Equal(113, blackMoves.Count);
        Assert.Equal(112, whiteMoves.Count);

        for (int i = 0; i < whiteMoves.Count; i++)
        {
            Assert.Equal(MoveResult.Continue, board.PlaceMove(blackMoves[i]));
            Assert.Equal(MoveResult.Continue, board.PlaceMove(whiteMoves[i]));
        }

        MoveResult lastResult = board.PlaceMove(blackMoves[^1]);

        Assert.Equal(MoveResult.Draw, lastResult);
        Assert.Equal(225, board.MoveCount);
        Assert.Equal(BoardStatus.Draw, board.Status);
        Assert.Empty(board.GetWinningLine());
        Assert.False(board.Undo());
    }

    [Fact]
    public void PlaceMove_Forbidden_PreservesStoneAndHistorySetsWhiteWinWithEmptyWinningLine()
    {
        var stubEngine = new StubRuleEngine(RuleKind.Renju, new RuleEvalResult(MoveResult.Forbidden, ImmutableArray<Coord>.Empty));
        var board = new Board(_ => stubEngine, RuleKind.Renju);

        MoveResult result = board.PlaceMove(new Coord(7, 7));

        Assert.Equal(MoveResult.Forbidden, result);
        Assert.Equal(BoardStatus.WhiteWin, board.Status);
        Assert.Equal(1, board.GetCell(7, 7));
        Assert.Equal(1, board.MoveCount);
        Assert.Equal(new Coord(7, 7), board.LastMove);
        Assert.Equal<Coord>([new Coord(7, 7)], board.GetMoveHistory());
        Assert.Empty(board.GetWinningLine());
        Assert.Equal(MoveResult.Invalid, board.PlaceMove(new Coord(7, 8)));
        Assert.False(board.Undo());
    }

    [Fact]
    public void PlaceMove_UnexpectedRuleEvalResult_ThrowsInvalidOperationException()
    {
        var stubEngine = new StubRuleEngine(RuleKind.Freestyle, new RuleEvalResult(MoveResult.Invalid, ImmutableArray<Coord>.Empty));
        var board = new Board(_ => stubEngine, RuleKind.Freestyle);

        Assert.Throws<InvalidOperationException>(() => board.PlaceMove(new Coord(7, 7)));
    }

    [Fact]
    public void Undo_RevertsMostRecentMoveAndReturnsFalseWhenEmpty()
    {
        var board = new Board();

        Assert.False(board.Undo());

        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(7, 7)));
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(7, 8)));

        Assert.True(board.Undo());
        Assert.Equal(1, board.MoveCount);
        Assert.Equal(2, board.CurrentPlayer);
        Assert.Equal(new Coord(7, 7), board.LastMove);
        Assert.Equal(0, board.GetCell(7, 8));
        Assert.Equal<Coord>([new Coord(7, 7)], board.GetMoveHistory());

        Assert.True(board.Undo());
        Assert.Equal(0, board.MoveCount);
        Assert.Equal(1, board.CurrentPlayer);
        Assert.Null(board.LastMove);
        Assert.Equal(0, board.GetCell(7, 7));
        Assert.Empty(board.GetMoveHistory());

        Assert.False(board.Undo());
    }

    [Fact]
    public void Reset_ClearsPlayableInteriorPreservesSentinelsAndSwitchesRule()
    {
        var freestyle = FreestyleRuleEngine.Instance;
        var stubRenju = new StubRuleEngine(RuleKind.Renju, new RuleEvalResult(MoveResult.Continue, ImmutableArray<Coord>.Empty));
        var board = new Board(
            rule => rule switch
            {
                RuleKind.Freestyle => freestyle,
                RuleKind.Renju => stubRenju,
                _ => throw new NotSupportedException(),
            },
            RuleKind.Freestyle);

        PlayBlackWin(board);
        ImmutableArray<Coord> previousWinningLine = board.GetWinningLine();

        // Unsupported rule must fail without mutating existing board state.
        Assert.Throws<NotSupportedException>(() => board.Reset(RuleKind.Standard));
        Assert.Equal(BoardStatus.BlackWin, board.Status);
        Assert.Equal(RuleKind.Freestyle, board.Rule);

        board.Reset(RuleKind.Freestyle);
        Assert.Equal(0, board.MoveCount);
        Assert.Equal(BoardStatus.Playing, board.Status);
        Assert.Equal(1, board.CurrentPlayer);
        Assert.Null(board.LastMove);
        Assert.Empty(board.GetMoveHistory());
        Assert.Empty(board.GetWinningLine());
        Assert.Equal(5, previousWinningLine.Length);

        // Perimeter sentinels must still protect edge scans after Reset.
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(14, 10))); // B1
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(0, 0)));   // W1
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(14, 11))); // B2
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(0, 1)));   // W2
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(14, 12))); // B3
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(0, 2)));   // W3
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(14, 13))); // B4
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(0, 3)));   // W4
        Assert.Equal(MoveResult.BlackWin, board.PlaceMove(new Coord(14, 14))); // B5

        board.Reset(RuleKind.Renju);
        Assert.Equal(RuleKind.Renju, board.Rule);
        Assert.Equal(0, board.MoveCount);
    }

    [Theory]
    [InlineData(-1, 0, "row")]
    [InlineData(15, 0, "row")]
    [InlineData(0, -1, "col")]
    [InlineData(0, 15, "col")]
    public void GetCell_OutOfRange_ThrowsArgumentOutOfRangeException(int row, int col, string expectedParam)
    {
        var board = new Board();

        ArgumentOutOfRangeException exception = Assert.Throws<ArgumentOutOfRangeException>(() => board.GetCell(row, col));

        Assert.Equal(expectedParam, exception.ParamName);
    }

    [Fact]
    public void CreateSnapshot_ExportsIsolated15x15CopyUnaffectedBySubsequentMutations()
    {
        var board = new Board();
        BoardSnapshot emptySnap = board.CreateSnapshot();

        Assert.Equal(BoardSnapshot.CellCount, emptySnap.Cells.Length);
        Assert.Equal(1, emptySnap.CurrentPlayer);
        Assert.Equal(0, emptySnap.MoveCount);
        Assert.Null(emptySnap.LastMove);
        Assert.Equal(RuleKind.Freestyle, emptySnap.Rule);

        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(0, 0)));
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(14, 14)));

        BoardSnapshot midSnap = board.CreateSnapshot();
        Assert.Equal(1, midSnap.CurrentPlayer);
        Assert.Equal(2, midSnap.MoveCount);
        Assert.Equal(new Coord(14, 14), midSnap.LastMove);
        Assert.Equal(1, midSnap.GetCell(0, 0));
        Assert.Equal(2, midSnap.GetCell(14, 14));
        Assert.Equal(0, midSnap.GetCell(7, 7));

        // Mutate board after snapshot; prior snapshots remain intact.
        board.Reset();
        Assert.Equal(0, emptySnap.GetCell(0, 0));
        Assert.Equal(1, midSnap.GetCell(0, 0));
        Assert.Equal(2, midSnap.GetCell(14, 14));
        Assert.Equal(2, midSnap.MoveCount);
    }

    [Fact]
    public async Task ConcurrentMutationsAndSnapshots_NeverTearSnapshotState()
    {
        var board = new Board();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        Task writer = Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                board.PlaceMove(new Coord(7, 7));
                board.PlaceMove(new Coord(7, 8));
                board.Undo();
                board.Reset();
            }
        });

        Task reader = Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                BoardSnapshot snap = board.CreateSnapshot();
                int stoneCount = 0;
                foreach (byte cell in snap.Cells.Span)
                {
                    if (cell != 0)
                    {
                        stoneCount++;
                    }
                }

                Assert.Equal(snap.MoveCount, stoneCount);
                Assert.Equal((snap.MoveCount & 1) == 0 ? 1 : 2, snap.CurrentPlayer);
            }
        });

        await Task.WhenAll(writer, reader);
    }

    private static MoveResult PlayBlackWin(Board board)
    {
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(0, 0))); // B1
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(1, 0))); // W1
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(0, 1))); // B2
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(1, 1))); // W2
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(0, 2))); // B3
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(1, 2))); // W3
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(0, 3))); // B4
        Assert.Equal(MoveResult.Continue, board.PlaceMove(new Coord(1, 3))); // W4
        return board.PlaceMove(new Coord(0, 4)); // B5
    }

    private sealed class StubRuleEngine(RuleKind kind, RuleEvalResult result) : IRuleEngine
    {
        public RuleKind Kind { get; } = kind;

        public RuleEvalResult Evaluate(ReadOnlySpan<sbyte> grid, int lastMoveIndex, sbyte player, int moveCount) =>
            result;
    }
}
