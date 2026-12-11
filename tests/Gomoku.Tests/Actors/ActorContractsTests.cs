using Gomoku.Core.Application.Actors;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Tests.Actors;

public sealed class ActorContractsTests
{
    [Fact]
    public void ActorDescriptor_ConstructionAndValueEquality_WorkAsExpected()
    {
        var first = new ActorDescriptor("Alice", ActorType.Human);
        var duplicate = new ActorDescriptor("Alice", ActorType.Human);
        var differentType = new ActorDescriptor("Alice", ActorType.Ai);
        var remote = new ActorDescriptor("RemotePlayer", ActorType.Remote);

        Assert.Equal("Alice", first.Name);
        Assert.Equal(ActorType.Human, first.Type);
        Assert.Equal(first, duplicate);
        Assert.NotEqual(first, differentType);
        Assert.Equal(ActorType.Remote, remote.Type);
    }

    [Fact]
    public void SearchProgress_ConstructionAndValueEquality_WorkAsExpected()
    {
        var move = new Coord(7, 7);
        var first = new SearchProgress(Depth: 6, BestMove: move, Score: 1200, NodesVisited: 45_000L);
        var duplicate = new SearchProgress(Depth: 6, BestMove: new Coord(7, 7), Score: 1200, NodesVisited: 45_000L);
        var deeper = first with { Depth = 7, NodesVisited = 120_000L };

        Assert.Equal(6, first.Depth);
        Assert.Equal(move, first.BestMove);
        Assert.Equal(1200, first.Score);
        Assert.Equal(45_000L, first.NodesVisited);
        Assert.Equal(first, duplicate);
        Assert.NotEqual(first, deeper);
        Assert.Equal(7, deeper.Depth);
        Assert.Equal(120_000L, deeper.NodesVisited);
    }
}
