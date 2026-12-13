using Gomoku.Ai.Managed;
using Gomoku.Core.Application.Actors;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Tests.Ai;

public sealed class SearchStrategyFactoryTests
{
    [Fact]
    public void GetAvailableStrategies_ContainsRandom()
    {
        IReadOnlyList<SearchStrategyKind> strategies = SearchStrategyFactory.GetAvailableStrategies();

        Assert.Single(strategies);
        Assert.Contains(SearchStrategyKind.Random, strategies);
    }

    [Fact]
    public void Create_WithRandom_ReturnsFunctionalRandomSearchEngine()
    {
        using ISearchEngine engine = SearchStrategyFactory.Create(SearchStrategyKind.Random);

        Assert.IsType<RandomSearchEngine>(engine);

        byte[] cells = new byte[Coord.StandardBoardSize * Coord.StandardBoardSize];
        var request = new SearchRequest(cells, currentPlayer: 1, moveCount: 0, RuleKind.Freestyle, lastMove: null, rejectedMoves: []);
        Coord move = engine.Search(in request);
        Assert.True(move.IsInBounds());
    }

    [Fact]
    public void Create_WithRandomAndSeed_ProducesDeterministicResults()
    {
        using ISearchEngine engineA = SearchStrategyFactory.Create(SearchStrategyKind.Random, seed: 99);
        using ISearchEngine engineB = SearchStrategyFactory.Create(SearchStrategyKind.Random, seed: 99);
        byte[] cells = new byte[Coord.StandardBoardSize * Coord.StandardBoardSize];

        var request = new SearchRequest(cells, currentPlayer: 1, moveCount: 0, RuleKind.Freestyle, lastMove: null, rejectedMoves: []);
        Coord moveA = engineA.Search(in request);
        Coord moveB = engineB.Search(in request);

        Assert.Equal(moveA, moveB);
    }

    [Fact]
    public void Create_WithUnsupportedStrategy_ThrowsArgumentOutOfRangeException()
    {
        var invalidKind = (SearchStrategyKind)999;

        Assert.Throws<ArgumentOutOfRangeException>(() => SearchStrategyFactory.Create(invalidKind));
    }
}
