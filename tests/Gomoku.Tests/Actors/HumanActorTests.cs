using Gomoku.Core.Application.Actors;
using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Tests.Actors;

public sealed class HumanActorTests
{
    private static BoardSnapshot CreateSnapshot(int currentPlayer = 1, int moveCount = 0, Coord? lastMove = null)
    {
        var cells = new byte[BoardSnapshot.CellCount];
        if (lastMove is { } coord)
        {
            cells[(coord.Row * BoardSnapshot.BoardSize) + coord.Col] = (byte)(currentPlayer == 1 ? 2 : 1);
        }

        return new BoardSnapshot(cells, currentPlayer, moveCount, lastMove, RuleKind.Freestyle);
    }

    [Fact]
    public void Constructor_SetsNameTypeAndInitialWaitingState()
    {
        var defaultActor = new HumanActor();
        var namedActor = new HumanActor("Alice");

        Assert.Equal("Human", defaultActor.Name);
        Assert.Equal(ActorType.Human, defaultActor.Type);
        Assert.False(defaultActor.IsWaitingForInput);

        Assert.Equal("Alice", namedActor.Name);
        Assert.Equal(ActorType.Human, namedActor.Type);
        Assert.False(namedActor.IsWaitingForInput);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_InvalidName_ThrowsArgumentException(string? invalidName)
    {
        Assert.Throws<ArgumentException>(() => new HumanActor(invalidName!));
    }

    [Fact]
    public async Task RequestMoveAsync_NullArguments_ThrowArgumentNullException()
    {
        var actor = new HumanActor();
        var snapshot = CreateSnapshot();

        await Assert.ThrowsAsync<ArgumentNullException>(() => actor.RequestMoveAsync(null!, []));
        await Assert.ThrowsAsync<ArgumentNullException>(() => actor.RequestMoveAsync(snapshot, null!));
    }

    [Fact]
    public async Task RequestMoveAsync_TrySubmitMove_CompletesWithSubmittedCoordAndPreservesSnapshot()
    {
        var actor = new HumanActor("Player1");
        var snapshot = CreateSnapshot(currentPlayer: 1, moveCount: 1, lastMove: new Coord(7, 7));
        byte[] originalCells = snapshot.Cells.ToArray();

        using var cts = new CancellationTokenSource();
        Task<Coord> moveTask = actor.RequestMoveAsync(snapshot, [], timeBudgetMs: 5000, ct: cts.Token);

        Assert.True(actor.IsWaitingForInput);
        Assert.False(moveTask.IsCompleted);

        var expected = new Coord(7, 8);
        bool accepted = actor.TrySubmitMove(expected);

        Assert.True(accepted);
        Assert.False(actor.IsWaitingForInput);
        Assert.Equal(expected, await moveTask);
        Assert.Equal(originalCells, snapshot.Cells.ToArray());
    }

    [Fact]
    public async Task TrySubmitMove_WhenNotWaiting_ReturnsFalseAndDoesNotBuffer()
    {
        var actor = new HumanActor();

        Assert.False(actor.TrySubmitMove(new Coord(3, 3)));
        Assert.False(actor.IsWaitingForInput);

        Task<Coord> moveTask = actor.RequestMoveAsync(CreateSnapshot(), []);
        Assert.True(actor.IsWaitingForInput);
        Assert.False(moveTask.IsCompleted);

        var nextMove = new Coord(4, 4);
        Assert.True(actor.TrySubmitMove(nextMove));
        Assert.Equal(nextMove, await moveTask);
    }

    [Fact]
    public async Task TrySubmitMove_DoubleSubmit_OnlyFirstSucceeds()
    {
        var actor = new HumanActor();
        Task<Coord> moveTask = actor.RequestMoveAsync(CreateSnapshot(), []);

        Assert.True(actor.TrySubmitMove(new Coord(5, 5)));
        Assert.False(actor.TrySubmitMove(new Coord(6, 6)));
        Assert.Equal(new Coord(5, 5), await moveTask);
    }

    [Fact]
    public async Task RequestMoveAsync_ConcurrentRequest_ThrowsInvalidOperationExceptionAndKeepsFirstPending()
    {
        var actor = new HumanActor();
        var snapshot = CreateSnapshot();

        Task<Coord> firstTask = actor.RequestMoveAsync(snapshot, []);

        await Assert.ThrowsAsync<InvalidOperationException>(() => actor.RequestMoveAsync(snapshot, []));
        Assert.True(actor.IsWaitingForInput);

        var expected = new Coord(2, 2);
        Assert.True(actor.TrySubmitMove(expected));
        Assert.Equal(expected, await firstTask);
    }

    [Fact]
    public async Task RequestMoveAsync_AlreadyCanceledToken_ReturnsCanceledTaskLinkedToToken()
    {
        var actor = new HumanActor();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Task<Coord> task = actor.RequestMoveAsync(CreateSnapshot(), [], ct: cts.Token);

        Assert.False(actor.IsWaitingForInput);
        OperationCanceledException ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal(cts.Token, ex.CancellationToken);
    }

    [Fact]
    public async Task RequestMoveAsync_CanceledWhileWaiting_CancelsWithTokenClearsStateAndAllowsReuse()
    {
        var actor = new HumanActor();
        using var cts = new CancellationTokenSource();

        Task<Coord> firstTask = actor.RequestMoveAsync(CreateSnapshot(), [], ct: cts.Token);
        Assert.True(actor.IsWaitingForInput);

        cts.Cancel();

        OperationCanceledException ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstTask);
        Assert.Equal(cts.Token, ex.CancellationToken);
        Assert.False(actor.IsWaitingForInput);
        Assert.False(actor.TrySubmitMove(new Coord(1, 1)));

        // Stateless reuse after cancellation (e.g., after undo/reset).
        Task<Coord> secondTask = actor.RequestMoveAsync(CreateSnapshot(currentPlayer: 2, moveCount: 0), []);
        Assert.True(actor.TrySubmitMove(new Coord(9, 9)));
        Assert.Equal(new Coord(9, 9), await secondTask);
    }

    [Fact]
    public async Task TrySubmitMove_RunsContinuationAsynchronously()
    {
        var actor = new HumanActor();
        Task<Coord> moveTask = actor.RequestMoveAsync(CreateSnapshot(), []);

        using var submitReturned = new ManualResetEventSlim(false);
        var continuationCompleted = new TaskCompletionSource<Coord>(TaskCreationOptions.RunContinuationsAsynchronously);

        _ = moveTask.ContinueWith(
            t =>
            {
                // If continuation ran synchronously inside TrySubmitMove, waiting here would deadlock.
                Assert.True(submitReturned.Wait(TimeSpan.FromSeconds(5)));
                continuationCompleted.SetResult(t.Result);
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        Assert.True(actor.TrySubmitMove(new Coord(10, 10)));
        submitReturned.Set();

        Assert.Equal(new Coord(10, 10), await continuationCompleted.Task);
    }
}
