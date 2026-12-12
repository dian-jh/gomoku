using System.Collections.Immutable;
using Gomoku.Core.Domain.Primitives;
using Gomoku.Core.Domain.Rules;

namespace Gomoku.Tests.Domain;

public sealed class FreestyleRuleEngineTests
{
    private const int BoardSize = Coord.StandardBoardSize;
    private const int Stride = BoardSize + 2;

    [Fact]
    public void Kind_ReturnsFreestyle()
    {
        Assert.Equal(RuleKind.Freestyle, FreestyleRuleEngine.Instance.Kind);
    }

    [Fact]
    public void Evaluate_FourInARow_ReturnsContinueWithEmptyWinningLine()
    {
        sbyte[] grid = CreateEmptySentinelGrid();
        Place(grid, new Coord(7, 5), 1);
        Place(grid, new Coord(7, 6), 1);
        Place(grid, new Coord(7, 7), 1);
        int lastIndex = Place(grid, new Coord(7, 8), 1);

        RuleEvalResult result = FreestyleRuleEngine.Instance.Evaluate(grid, lastIndex, player: 1, moveCount: 7);

        Assert.Equal(MoveResult.Continue, result.Result);
        Assert.Empty(result.WinningLine);
    }

    [Theory]
    [MemberData(nameof(FourDirectionWinCases))]
    public void Evaluate_FiveInARowAllDirections_ReturnsOrderedWinningLine(
        sbyte player,
        MoveResult expectedResult,
        Coord[] stones,
        int lastMovePosition)
    {
        sbyte[] grid = CreateEmptySentinelGrid();
        int lastIndex = 0;
        for (int i = 0; i < stones.Length; i++)
        {
            int idx = Place(grid, stones[i], player);
            if (i == lastMovePosition)
            {
                lastIndex = idx;
            }
        }

        RuleEvalResult result = FreestyleRuleEngine.Instance.Evaluate(grid, lastIndex, player, moveCount: 9);

        Assert.Equal(expectedResult, result.Result);
        Assert.Equal(stones, result.WinningLine);
    }

    public static TheoryData<sbyte, MoveResult, Coord[], int> FourDirectionWinCases =>
        new()
        {
            // Horizontal on top border (verifies top/left/right sentinels)
            {
                1,
                MoveResult.BlackWin,
                [new Coord(0, 0), new Coord(0, 1), new Coord(0, 2), new Coord(0, 3), new Coord(0, 4)],
                2
            },
            // Vertical on right border
            {
                2,
                MoveResult.WhiteWin,
                [new Coord(10, 14), new Coord(11, 14), new Coord(12, 14), new Coord(13, 14), new Coord(14, 14)],
                0
            },
            // Main diagonal ending at bottom-right corner
            {
                1,
                MoveResult.BlackWin,
                [new Coord(10, 10), new Coord(11, 11), new Coord(12, 12), new Coord(13, 13), new Coord(14, 14)],
                4
            },
            // Anti-diagonal ending at bottom-left corner
            {
                2,
                MoveResult.WhiteWin,
                [new Coord(10, 4), new Coord(11, 3), new Coord(12, 2), new Coord(13, 1), new Coord(14, 0)],
                3
            },
        };

    [Fact]
    public void Evaluate_OverlineSixInARow_WinsAndReturnsAllContiguousStonesInOrder()
    {
        sbyte[] grid = CreateEmptySentinelGrid();
        Coord[] expected =
        [
            new Coord(7, 3),
            new Coord(7, 4),
            new Coord(7, 5),
            new Coord(7, 6),
            new Coord(7, 7),
            new Coord(7, 8),
        ];

        foreach (Coord coord in expected)
        {
            Place(grid, coord, 1);
        }

        int lastIndex = ToInternalIndex(new Coord(7, 5));
        RuleEvalResult result = FreestyleRuleEngine.Instance.Evaluate(grid, lastIndex, player: 1, moveCount: 11);

        Assert.Equal(MoveResult.BlackWin, result.Result);
        Assert.Equal(expected, result.WinningLine);
    }

    [Fact]
    public void Evaluate_DoubleFiveIntersection_ReturnsFirstDirectionInFixedOrder()
    {
        sbyte[] grid = CreateEmptySentinelGrid();

        // Horizontal: (7,5)..(7,9), Vertical: (5,7)..(9,7), intersection at (7,7)
        Coord[] horizontal =
        [
            new Coord(7, 5), new Coord(7, 6), new Coord(7, 7), new Coord(7, 8), new Coord(7, 9),
        ];
        Coord[] vertical =
        [
            new Coord(5, 7), new Coord(6, 7), new Coord(7, 7), new Coord(8, 7), new Coord(9, 7),
        ];

        foreach (Coord coord in horizontal)
        {
            Place(grid, coord, 1);
        }

        foreach (Coord coord in vertical)
        {
            Place(grid, coord, 1);
        }

        RuleEvalResult result = FreestyleRuleEngine.Instance.Evaluate(grid, ToInternalIndex(new Coord(7, 7)), player: 1, moveCount: 17);

        Assert.Equal(MoveResult.BlackWin, result.Result);
        Assert.Equal(horizontal, result.WinningLine);
    }

    [Fact]
    public void Evaluate_Move225WithoutWin_ReturnsDraw()
    {
        sbyte[] grid = CreateEmptySentinelGrid();
        int lastIndex = Place(grid, new Coord(14, 14), 1);

        RuleEvalResult result = FreestyleRuleEngine.Instance.Evaluate(grid, lastIndex, player: 1, moveCount: 225);

        Assert.Equal(MoveResult.Draw, result.Result);
        Assert.Empty(result.WinningLine);
    }

    [Fact]
    public void Evaluate_Move225WithFiveInARow_WinTakesPrecedenceOverDraw()
    {
        sbyte[] grid = CreateEmptySentinelGrid();
        Coord[] line =
        [
            new Coord(14, 10), new Coord(14, 11), new Coord(14, 12), new Coord(14, 13), new Coord(14, 14),
        ];
        foreach (Coord coord in line)
        {
            Place(grid, coord, 1);
        }

        RuleEvalResult result = FreestyleRuleEngine.Instance.Evaluate(grid, ToInternalIndex(new Coord(14, 14)), player: 1, moveCount: 225);

        Assert.Equal(MoveResult.BlackWin, result.Result);
        Assert.Equal(line, result.WinningLine);
    }

    private static sbyte[] CreateEmptySentinelGrid()
    {
        var grid = new sbyte[Stride * Stride];
        Array.Fill(grid, (sbyte)-1);
        for (int row = 0; row < BoardSize; row++)
        {
            Array.Clear(grid, ((row + 1) * Stride) + 1, BoardSize);
        }

        return grid;
    }

    private static int ToInternalIndex(Coord coord) =>
        ((coord.Row + 1) * Stride) + (coord.Col + 1);

    private static int Place(sbyte[] grid, Coord coord, sbyte player)
    {
        int index = ToInternalIndex(coord);
        grid[index] = player;
        return index;
    }
}
