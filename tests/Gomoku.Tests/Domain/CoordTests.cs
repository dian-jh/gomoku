using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Tests.Domain;

public sealed class CoordTests
{
    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(7, 7, true)]
    [InlineData(14, 14, true)]
    [InlineData(-1, 0, false)]
    [InlineData(15, 0, false)]
    [InlineData(0, -1, false)]
    [InlineData(0, 15, false)]
    public void IsInBounds_ValidatesStandard15x15Boundaries(int row, int col, bool expected)
    {
        Coord coord = new(row, col);

        Assert.Equal(expected, coord.IsInBounds());
    }

    [Fact]
    public void Equality_UsesValueSemantics()
    {
        Coord a = new(3, 11);
        Coord b = new(3, 11);
        Coord c = new(11, 3);

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
        Assert.Equal(3, a.Row);
        Assert.Equal(11, a.Col);
    }
}
