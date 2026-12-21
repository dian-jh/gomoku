using Gomoku.Core.Application.Actors;
using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Tests.Actors;

public sealed class AIActorTests
{
    private static BoardSnapshot CreateSnapshot(
        int currentPlayer = 1,
        int moveCount = 0,
        Coord? lastMove = null,
        RuleKind rule = RuleKind.Freestyle)
    {
        var cells = new byte[BoardSnapshot.CellCount];
        if (lastMove is { } coord)
        {
            cells[(coord.Row * BoardSnapshot.BoardSize) + coord.Col] = (byte)(currentPlayer == 1 ? 2 : 1);
        }

        return new BoardSnapshot(cells, currentPlayer, moveCount, lastMove, rule);
    }

    [Fact]
    public void Constructor_SetsPropertiesAndValidatesArguments()
    {
        using var engine = new FakeSearchEngine((_, _, _, _, _, _, _, _) => new Coord(7, 7));

        using var defaultActor = new AIActor(engine, ownsEngine: false);
        using var namedActor = new AIActor(engine, name: "CSharp-Greedy", ownsEngine: false);

        Assert.Equal("AI", defaultActor.Name);
        Assert.Equal(ActorType.Ai, defaultActor.Type);
        Assert.Equal("CSharp-Greedy", namedActor.Name);
        Assert.Equal(ActorType.Ai, namedActor.Type);

        Assert.Throws<ArgumentNullException>(() => new AIActor(null!));
        Assert.Throws<ArgumentException>(() => new AIActor(engine, name: ""));
        Assert.Throws<ArgumentException>(() => new AIActor(engine, name: "   "));
    }

    [Fact]
    public async Task RequestMoveAsync_NullArguments_ThrowArgumentNullException()
    {
        using var engine = new FakeSearchEngine((_, _, _, _, _, _, _, _) => new Coord(7, 7));
        using var actor = new AIActor(engine);
        var snapshot = CreateSnapshot();

        await Assert.ThrowsAsync<ArgumentNullException>(() => actor.RequestMoveAsync(null!, []));
        await Assert.ThrowsAsync<ArgumentNullException>(() => actor.RequestMoveAsync(snapshot, null!));
    }

    [Fact]
    public async Task RequestMoveAsync_ForwardsAllParametersAndRunsOnThreadPool()
    {
        byte[]? capturedCells = null;
        int capturedPlayer = 0;
        RuleKind capturedRule = default;
        Coord? capturedLastMove = null;
        IReadOnlyList<Coord>? capturedRejected = null;
        int? capturedBudget = null;
        bool hadProgressCallback = true;
        bool ranOnThreadPool = false;
        int searchThreadId = -1;

        using var engine = new FakeSearchEngine((cells, player, rule, lastMove, rejected, budget, onProgress, ct) =>
        {
            capturedCells = cells.ToArray();
            capturedPlayer = player;
            capturedRule = rule;
            capturedLastMove = lastMove;
            capturedRejected = rejected;
            capturedBudget = budget;
            hadProgressCallback = onProgress is not null;
            ranOnThreadPool = Thread.CurrentThread.IsThreadPoolThread;
            searchThreadId = Environment.CurrentManagedThreadId;
            return new Coord(8, 8);
        });

        using var actor = new AIActor(engine, name: "TestAI");
        var snapshot = CreateSnapshot(currentPlayer: 2, moveCount: 1, lastMove: new Coord(7, 7), rule: RuleKind.Renju);
        byte[] originalCells = snapshot.Cells.ToArray();
        Coord[] rejected = [new Coord(7, 8), new Coord(6, 7)];

        int callerThreadId = -1;
        Coord result = default;
        Exception? threadError = null;

        var dedicatedThread = new Thread(() =>
        {
            try
            {
                callerThreadId = Environment.CurrentManagedThreadId;
                result = actor.RequestMoveAsync(snapshot, rejected, timeBudgetMs: 1500).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                threadError = ex;
            }
        });
        dedicatedThread.Start();
        dedicatedThread.Join();

        Assert.Null(threadError);
        Assert.Equal(new Coord(8, 8), result);
        Assert.Equal(originalCells, capturedCells);
        Assert.Equal(originalCells, snapshot.Cells.ToArray());
        Assert.Equal(2, capturedPlayer);
        Assert.Equal(RuleKind.Renju, capturedRule);
        Assert.Equal(new Coord(7, 7), capturedLastMove);
        Assert.Same(rejected, capturedRejected);
        Assert.Equal(1500, capturedBudget);
        Assert.False(hadProgressCallback);
        Assert.True(ranOnThreadPool);
        Assert.NotEqual(callerThreadId, searchThreadId);
    }

    [Fact]
    public async Task RequestMoveAsync_HonorsRejectedMovesAndIsStatelessAcrossSnapshots()
    {
        using var engine = new FakeSearchEngine((cells, _, _, _, rejected, _, _, _) =>
        {
            for (int r = 0; r < BoardSnapshot.BoardSize; r++)
            {
                for (int c = 0; c < BoardSnapshot.BoardSize; c++)
                {
                    var coord = new Coord(r, c);
                    if (cells[(r * BoardSnapshot.BoardSize) + c] == 0 && !rejected.Contains(coord))
                    {
                        return coord;
                    }
                }
            }

            throw new InvalidOperationException("No legal move available.");
        });

        using var actor = new AIActor(engine);
        var snapshot1 = CreateSnapshot(currentPlayer: 1, moveCount: 1, lastMove: new Coord(0, 0));

        Coord move1 = await actor.RequestMoveAsync(snapshot1, [new Coord(0, 1)]);
        Assert.Equal(new Coord(0, 2), move1);

        // Simulate rollback to empty board (non-monotonic progression).
        var emptySnapshot = CreateSnapshot(currentPlayer: 1, moveCount: 0, lastMove: null);
        Coord move2 = await actor.RequestMoveAsync(emptySnapshot, []);
        Assert.Equal(new Coord(0, 0), move2);
    }

    [Fact]
    public async Task RequestMoveAsync_ProgressCallback_ForwardsUpdatesAndIsolatesExceptions()
    {
        var received = new List<SearchProgress>();

        using var engine = new FakeSearchEngine((_, _, _, _, _, _, onProgress, _) =>
        {
            Assert.NotNull(onProgress);
            onProgress(new SearchProgress(1, new Coord(7, 7), 10, 100));
            onProgress(new SearchProgress(2, new Coord(7, 8), 25, 500));
            return new Coord(7, 8);
        });

        using var actor = new AIActor(
            engine,
            onProgress: progress =>
            {
                received.Add(progress);
                if (progress.Depth == 1)
                {
                    throw new InvalidOperationException("Subscriber failure should be isolated.");
                }
            });

        Coord result = await actor.RequestMoveAsync(CreateSnapshot(), []);

        Assert.Equal(new Coord(7, 8), result);
        Assert.Equal(2, received.Count);
        Assert.Equal(1, received[0].Depth);
        Assert.Equal(2, received[1].Depth);
    }

    [Fact]
    public async Task RequestMoveAsync_AlreadyCanceledToken_ThrowsWithoutCallingEngine()
    {
        int calls = 0;
        using var engine = new FakeSearchEngine((_, _, _, _, _, _, _, _) =>
        {
            Interlocked.Increment(ref calls);
            return new Coord(7, 7);
        });
        using var actor = new AIActor(engine);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        OperationCanceledException ex = await Assert.ThrowsAsync<OperationCanceledException>(
            () => actor.RequestMoveAsync(CreateSnapshot(), [], ct: cts.Token));

        Assert.Equal(cts.Token, ex.CancellationToken);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task RequestMoveAsync_EngineThrowsLinkedOperationCanceled_PropagatesWithCt()
    {
        using var cts = new CancellationTokenSource();
        using var engine = new FakeSearchEngine((_, _, _, _, _, _, _, ct) =>
        {
            cts.Cancel();
            ct.ThrowIfCancellationRequested();
            return new Coord(7, 7);
        });
        using var actor = new AIActor(engine);

        OperationCanceledException ex = await Assert.ThrowsAsync<OperationCanceledException>(
            () => actor.RequestMoveAsync(CreateSnapshot(), [], ct: cts.Token));

        Assert.Equal(cts.Token, ex.CancellationToken);
    }

    [Fact]
    public async Task RequestMoveAsync_EngineThrowsUnlinkedOperationCanceledWhenCtCanceled_LinksToCt()
    {
        using var cts = new CancellationTokenSource();
        using var engine = new FakeSearchEngine((_, _, _, _, _, _, _, _) =>
        {
            cts.Cancel();
            throw new OperationCanceledException("Unlinked cancellation");
        });
        using var actor = new AIActor(engine);

        OperationCanceledException ex = await Assert.ThrowsAsync<OperationCanceledException>(
            () => actor.RequestMoveAsync(CreateSnapshot(), [], ct: cts.Token));

        Assert.Equal(cts.Token, ex.CancellationToken);
    }

    [Fact]
    public async Task RequestMoveAsync_EngineReturnsAfterCtCanceled_ThrowsOperationCanceledLinkedToCt()
    {
        using var cts = new CancellationTokenSource();
        using var engine = new FakeSearchEngine((_, _, _, _, _, _, _, _) =>
        {
            cts.Cancel();
            return new Coord(7, 7);
        });
        using var actor = new AIActor(engine);

        OperationCanceledException ex = await Assert.ThrowsAsync<OperationCanceledException>(
            () => actor.RequestMoveAsync(CreateSnapshot(), [], ct: cts.Token));

        Assert.Equal(cts.Token, ex.CancellationToken);
    }

    [Fact]
    public async Task RequestMoveAsync_NonCancellationExceptions_PropagateUnchanged()
    {
        var engineError = new InvalidOperationException("Native engine fault.");
        using var failingEngine = new FakeSearchEngine((_, _, _, _, _, _, _, _) => throw engineError);
        using var failingActor = new AIActor(failingEngine);

        InvalidOperationException caughtError = await Assert.ThrowsAsync<InvalidOperationException>(
            () => failingActor.RequestMoveAsync(CreateSnapshot(), []));
        Assert.Same(engineError, caughtError);

        // An OperationCanceledException NOT caused by ct must propagate as-is (not disguised as ct).
        using var unrelatedCts = new CancellationTokenSource();
        unrelatedCts.Cancel();
        using var turnCts = new CancellationTokenSource();
        using var internalCancelEngine = new FakeSearchEngine((_, _, _, _, _, _, _, _) =>
            throw new OperationCanceledException("Internal timeout", unrelatedCts.Token));
        using var internalCancelActor = new AIActor(internalCancelEngine);

        OperationCanceledException caughtCancel = await Assert.ThrowsAsync<OperationCanceledException>(
            () => internalCancelActor.RequestMoveAsync(CreateSnapshot(), [], ct: turnCts.Token));
        Assert.Equal(unrelatedCts.Token, caughtCancel.CancellationToken);
        Assert.NotEqual(turnCts.Token, caughtCancel.CancellationToken);
    }

    [Fact]
    public async Task RequestMoveAsync_SerializesConcurrentCallsAndCancelsWaiterPromptly()
    {
        using var firstEntered = new ManualResetEventSlim(false);
        using var releaseFirst = new ManualResetEventSlim(false);
        int activeCount = 0;
        int maxConcurrency = 0;
        int callCount = 0;

        using var engine = new FakeSearchEngine((_, _, _, _, _, _, _, _) =>
        {
            int current = Interlocked.Increment(ref activeCount);
            if (current > maxConcurrency)
            {
                Interlocked.Exchange(ref maxConcurrency, current);
            }

            try
            {
                int call = Interlocked.Increment(ref callCount);
                if (call == 1)
                {
                    firstEntered.Set();
                    Assert.True(releaseFirst.Wait(TimeSpan.FromSeconds(5), CancellationToken.None));
                    return new Coord(1, 1);
                }

                return new Coord(2, 2);
            }
            finally
            {
                Interlocked.Decrement(ref activeCount);
            }
        });

        using var actor = new AIActor(engine);
        var snapshot = CreateSnapshot();

        Task<Coord> firstTask = actor.RequestMoveAsync(snapshot, []);
        Assert.True(firstEntered.Wait(TimeSpan.FromSeconds(5)));

        // Second request blocks on gate and can be canceled cleanly without waiting for first search.
        using var secondCts = new CancellationTokenSource();
        Task<Coord> secondTask = actor.RequestMoveAsync(snapshot, [], ct: secondCts.Token);
        secondCts.Cancel();

        OperationCanceledException ex = await Assert.ThrowsAsync<OperationCanceledException>(() => secondTask);
        Assert.Equal(secondCts.Token, ex.CancellationToken);

        // Third request waits for first to complete, then runs sequentially.
        Task<Coord> thirdTask = actor.RequestMoveAsync(snapshot, []);
        releaseFirst.Set();

        Assert.Equal(new Coord(1, 1), await firstTask);
        Assert.Equal(new Coord(2, 2), await thirdTask);
        Assert.Equal(1, maxConcurrency);
        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task Dispose_WhenOwnsEngineTrue_WaitsForInFlightSearchAndIsIdempotent()
    {
        using var searchEntered = new ManualResetEventSlim(false);
        using var releaseSearch = new ManualResetEventSlim(false);

        var engine = new FakeSearchEngine((_, _, _, _, _, _, _, _) =>
        {
            searchEntered.Set();
            Assert.True(releaseSearch.Wait(TimeSpan.FromSeconds(5), CancellationToken.None));
            return new Coord(3, 3);
        });

        var actor = new AIActor(engine, ownsEngine: true);
        Task<Coord> inFlight = actor.RequestMoveAsync(CreateSnapshot(), []);
        Assert.True(searchEntered.Wait(TimeSpan.FromSeconds(5)));

        Task disposeTask = Task.Run(() => actor.Dispose());

        // New requests are rejected immediately while dispose is waiting for the in-flight search.
        await WaitUntilAsync(() => actor.RequestMoveAsync(CreateSnapshot(), []).IsFaulted);
        Assert.Equal(0, engine.DisposeCount);

        releaseSearch.Set();
        Assert.Equal(new Coord(3, 3), await inFlight);
        await disposeTask;

        Assert.Equal(1, engine.DisposeCount);

        // Idempotent second dispose.
        actor.Dispose();
        Assert.Equal(1, engine.DisposeCount);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => actor.RequestMoveAsync(CreateSnapshot(), []));
    }

    [Fact]
    public async Task DisposeAsync_WhenOwnsEngineTrue_WaitsForInFlightSearchAndRejectsQueuedWaiter()
    {
        using var searchEntered = new ManualResetEventSlim(false);
        using var releaseSearch = new ManualResetEventSlim(false);

        var engine = new FakeSearchEngine((_, _, _, _, _, _, _, _) =>
        {
            searchEntered.Set();
            Assert.True(releaseSearch.Wait(TimeSpan.FromSeconds(5), CancellationToken.None));
            return new Coord(4, 4);
        });

        var actor = new AIActor(engine, ownsEngine: true);
        Task<Coord> inFlight = actor.RequestMoveAsync(CreateSnapshot(), []);
        Assert.True(searchEntered.Wait(TimeSpan.FromSeconds(5)));

        // Queue a second caller behind the search gate BEFORE disposing.
        Task<Coord> queuedWaiter = actor.RequestMoveAsync(CreateSnapshot(), []);

        ValueTask disposeTask = actor.DisposeAsync();
        Assert.Equal(0, engine.DisposeCount);

        releaseSearch.Set();
        Assert.Equal(new Coord(4, 4), await inFlight);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => queuedWaiter);
        await disposeTask;

        Assert.Equal(1, engine.DisposeCount);

        // Idempotent second DisposeAsync.
        await actor.DisposeAsync();
        Assert.Equal(1, engine.DisposeCount);
    }

    [Fact]
    public async Task RequestMoveAsync_ForwardsMoveCountAndOnNewGameToLifecycleEngine()
    {
        int observedMoveCount = -1;
        RuleKind? notifiedRule = null;
        using var engine = new LifecycleFakeSearchEngine(
            (in SearchRequest req) =>
            {
                observedMoveCount = req.MoveCount;
                return new Coord(6, 6);
            },
            rule => notifiedRule = rule);

        using var actor = new AIActor(engine, ownsEngine: false);
        actor.OnNewGame(RuleKind.Freestyle);

        var board = new Board();
        board.PlaceMove(new Coord(7, 7));
        board.PlaceMove(new Coord(7, 8));
        Coord move = await actor.RequestMoveAsync(board.CreateSnapshot(), []);

        Assert.Equal(new Coord(6, 6), move);
        Assert.Equal(2, observedMoveCount);
        Assert.Equal(RuleKind.Freestyle, notifiedRule);
    }

    [Fact]
    public async Task DisposeAndDisposeAsync_WhenOwnsEngineFalse_DoNotDisposeEngine()
    {
        using var engine = new FakeSearchEngine((_, _, _, _, _, _, _, _) => new Coord(5, 5));

        var syncActor = new AIActor(engine, ownsEngine: false);
        syncActor.Dispose();
        Assert.Equal(0, engine.DisposeCount);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => syncActor.RequestMoveAsync(CreateSnapshot(), []));

        var asyncActor = new AIActor(engine, ownsEngine: false);
        await asyncActor.DisposeAsync();
        Assert.Equal(0, engine.DisposeCount);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => asyncActor.RequestMoveAsync(CreateSnapshot(), []));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condition was not met within the timeout.");
            }

            await Task.Delay(5);
        }
    }

    private delegate Coord SearchHandler(
        ReadOnlySpan<byte> cells,
        int currentPlayer,
        RuleKind rule,
        Coord? lastMove,
        IReadOnlyList<Coord> rejectedMoves,
        int? timeBudgetMs,
        Action<SearchProgress>? onProgress,
        CancellationToken ct);

    private sealed class FakeSearchEngine : ISearchEngine
    {
        private readonly SearchHandler _search;
        private int _disposeCount;

        public FakeSearchEngine(SearchHandler search)
        {
            _search = search;
        }

        public int DisposeCount => Volatile.Read(ref _disposeCount);

        public Coord Search(in SearchRequest request) =>
            _search(
                request.Cells,
                request.CurrentPlayer,
                request.Rule,
                request.LastMove,
                request.RejectedMoves,
                request.TimeBudgetMs,
                request.OnProgress,
                request.CancellationToken);

        public void Dispose() => Interlocked.Increment(ref _disposeCount);
    }

    private delegate Coord RequestSearchHandler(in SearchRequest request);

    private sealed class LifecycleFakeSearchEngine(
        RequestSearchHandler search,
        Action<RuleKind> onNewGame) : ISearchEngine, ISearchEngineLifecycle
    {
        public Coord Search(in SearchRequest request) => search(in request);

        public void OnNewGame(RuleKind rule) => onNewGame(rule);

        public void Dispose()
        {
        }
    }
}
