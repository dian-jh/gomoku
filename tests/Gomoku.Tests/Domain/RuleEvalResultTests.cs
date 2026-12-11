using System.Collections.Immutable;
using Gomoku.Core.Domain.Primitives;
using Gomoku.Core.Domain.Rules;

namespace Gomoku.Tests.Domain;

public sealed class RuleEvalResultTests
{
    [Fact]
    public void Constructor_SetsResultAndWinningLine()
    {
        ImmutableArray<Coord> line =
        [
            new Coord(7, 5),
            new Coord(7, 6),
            new Coord(7, 7),
            new Coord(7, 8),
            new Coord(7, 9),
        ];

        var evalResult = new RuleEvalResult(MoveResult.BlackWin, line);

        Assert.Equal(MoveResult.BlackWin, evalResult.Result);
        Assert.Equal(line, evalResult.WinningLine);
    }

    [Fact]
    public void Equality_ComparesResultAndWinningLineBySequenceValue()
    {
        ImmutableArray<Coord> lineA = [new Coord(0, 0), new Coord(0, 1)];
        ImmutableArray<Coord> lineB = [new Coord(0, 0), new Coord(0, 1)];
        ImmutableArray<Coord> lineC = [new Coord(0, 0), new Coord(0, 2)];

        var first = new RuleEvalResult(MoveResult.Continue, lineA);
        var second = new RuleEvalResult(MoveResult.Continue, lineB);
        var differentLine = new RuleEvalResult(MoveResult.Continue, lineC);
        var differentResult = new RuleEvalResult(MoveResult.Forbidden, ImmutableArray<Coord>.Empty);

        Assert.Equal(first, second);
        Assert.True(first == second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, differentLine);
        Assert.NotEqual(first, differentResult);
        Assert.True(first != differentResult);
    }

    [Fact]
    public void DefaultWinningLine_NormalizesToEmptyImmutableArray()
    {
        var fromCtor = new RuleEvalResult(MoveResult.Continue, default);
        RuleEvalResult defaultStruct = default;

        Assert.False(fromCtor.WinningLine.IsDefault);
        Assert.Empty(fromCtor.WinningLine);

        Assert.False(defaultStruct.WinningLine.IsDefault);
        Assert.Empty(defaultStruct.WinningLine);
    }
}
