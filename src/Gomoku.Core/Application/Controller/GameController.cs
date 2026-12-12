using System.Collections.Immutable;
using System.Diagnostics;
using Gomoku.Core.Application.Actors;
using Gomoku.Core.Application.Events;
using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Controller;

/// <summary>
/// Central match orchestrator and sole authority permitted to mutate board state.
/// </summary>
public sealed class GameController : IGameController
{
    private const string InvalidOccupiedOrOutOfBoundsReason = "occupied_or_out_of_bounds";
    private const string DefaultBlockedByHookReason = "blocked_by_hook";

    private readonly IBoard _board;
    private readonly EventSystem _eventSystem;
    private readonly ReentrancyGuardedEventBus _customEventBus;
    private readonly Action<string, Exception>? _onError;
    private readonly Func<RuleKind, IBoard> _validationBoardFactory;
    private readonly Lock _genLock = new();
    private readonly SemaphoreSlim _opLock = new(1, 1);
    private readonly AsyncLocal<bool> _inCallback = new();

    private ActiveActors? _actors;
    private ActorDescriptor? _blackInfo;
    private ActorDescriptor? _whiteInfo;
    private MatchConfig _config = new();
    private GameEndInfo? _lastEnd;

    private int _state;
    private long _sessionId;
    private long _activeSessionId;
    private long _loopGeneration;
    private int _disposed;

    private CancellationTokenSource? _turnCts;
    private Task? _loopTask;

    /// <summary>
    /// Initializes a new <see cref="GameController"/> with an optional board instance and error callback.
    /// </summary>
    /// <param name="board">Optional board instance; a new <see cref="Board"/> is created when <see langword="null"/>.</param>
    /// <param name="onError">Optional callback invoked for isolated subscriber, hook, or turn-loop errors.</param>
    public GameController(IBoard? board = null, Action<string, Exception>? onError = null)
        : this(board ?? new Board(), onError, static rule => new Board(rule))
    {
    }

    internal GameController(
        IBoard board,
        Action<string, Exception>? onError,
        Func<RuleKind, IBoard> validationBoardFactory)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(validationBoardFactory);

        _board = board;
        _onError = onError;
        _validationBoardFactory = validationBoardFactory;
        _eventSystem = new EventSystem(onError);
        _customEventBus = new ReentrancyGuardedEventBus(_eventSystem.Events, _inCallback);
    }

    /// <inheritdoc />
    public ControllerState State => (ControllerState)Volatile.Read(ref _state);

    /// <inheritdoc />
    public long SessionId => Interlocked.Read(ref _sessionId);

    /// <inheritdoc />
    public int MoveCount => _board.MoveCount;

    /// <inheritdoc />
    public int CurrentPlayer => _board.CurrentPlayer;

    /// <inheritdoc />
    public ICustomEventBus Events => _customEventBus;

    /// <inheritdoc />
    public BoardSnapshot GetBoardSnapshot() => _board.CreateSnapshot();

    /// <inheritdoc />
    public ControllerStateSnapshot GetStateSnapshot()
    {
        // Seq MUST be sampled first so all state changes for events with seq <= Seq are visible.
        long seq = _eventSystem.CurrentSeq;
        long sessionId = Interlocked.Read(ref _sessionId);
        ControllerState state = State;
        MatchConfig config = Volatile.Read(ref _config);
        ActorDescriptor? blackInfo = Volatile.Read(ref _blackInfo);
        ActorDescriptor? whiteInfo = Volatile.Read(ref _whiteInfo);
        GameEndInfo? end = Volatile.Read(ref _lastEnd);
        BoardSnapshot board = _board.CreateSnapshot();

        return new ControllerStateSnapshot(
            seq,
            sessionId,
            state,
            config,
            blackInfo,
            whiteInfo,
            board,
            end);
    }

    /// <inheritdoc />
    public IDisposable Subscribe(Action<GameEvent> listener) => _eventSystem.Subscribe(listener);

    /// <inheritdoc />
    public IDisposable RegisterHook<TPayload>(
        NotificationHook<TPayload> hook,
        Func<TPayload, HookContext, ValueTask> handler)
        where TPayload : notnull =>
        _eventSystem.RegisterHook(hook, handler);

    /// <inheritdoc />
    public IDisposable RegisterHook<TPayload>(
        InterceptableHook<TPayload> hook,
        Func<TPayload, HookContext, ValueTask<HookResult>> handler)
        where TPayload : notnull =>
        _eventSystem.RegisterHook(hook, handler);

    /// <inheritdoc />
    public async Task<long> StartNewGameAsync(IActor black, IActor white, MatchConfig? config = null)
    {
        ThrowIfReentrant();
        ArgumentNullException.ThrowIfNull(black);
        ArgumentNullException.ThrowIfNull(white);

        MatchConfig effectiveConfig = config ?? new MatchConfig();
        ValidateMatchConfig(effectiveConfig);
        ThrowIfDisposed();

        await _opLock.WaitAsync().ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            return await StartNewGameCoreAsync(black, white, effectiveConfig, isReset: false, onBeforeLoopStart: null)
                .ConfigureAwait(false);
        }
        finally
        {
            _opLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> ResetAsync()
    {
        ThrowIfReentrant();
        ThrowIfDisposed();

        await _opLock.WaitAsync().ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (_actors is not { } actors || State == ControllerState.Idle)
            {
                return false;
            }

            await StartNewGameCoreAsync(actors.Black, actors.White, _config, isReset: true, onBeforeLoopStart: null)
                .ConfigureAwait(false);
            return true;
        }
        finally
        {
            _opLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> UndoAsync()
    {
        ThrowIfReentrant();
        ThrowIfDisposed();

        await _opLock.WaitAsync().ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();

            // Phase 1: pre-check without interrupting the active turn loop.
            ControllerState preState = State;
            int preMoveCount = _board.MoveCount;
            int prePlayer = (preMoveCount & 1) == 0 ? 1 : 2;
            if (_actors is not { } actors || preState != ControllerState.Playing)
            {
                return false;
            }

            int estimatedSteps = CalculateUndoSteps(
                actors.Black.Type,
                actors.White.Type,
                preMoveCount,
                _config.OpeningMoves.Length,
                prePlayer);
            if (estimatedSteps <= 0)
            {
                return false;
            }

            long sessionId = Interlocked.Read(ref _sessionId);
            var payload = new BeforeUndoPayload(estimatedSteps, prePlayer, preMoveCount);
            HookContext ctx = CreateHookContext(sessionId, preState, preMoveCount, prePlayer, CancellationToken.None);
            HookResult hookResult = await InvokeInterceptableHookAsync(
                GameHooks.BeforeUndo,
                payload,
                ctx,
                _config.HookErrorPolicy).ConfigureAwait(false);
            if (hookResult.IsBlocked)
            {
                return false;
            }

            // Phase 2: stop the active turn loop and re-check state/steps.
            await CancelCurrentLoopAsync().ConfigureAwait(false);
            if (State != ControllerState.Playing)
            {
                return false;
            }

            int finalSteps = CalculateUndoSteps(
                actors.Black.Type,
                actors.White.Type,
                _board.MoveCount,
                _config.OpeningMoves.Length,
                _board.CurrentPlayer);
            if (finalSteps <= 0)
            {
                StartLoop(actors.Black, actors.White);
                return false;
            }

            for (int i = 0; i < finalSteps; i++)
            {
                if (!_board.Undo())
                {
                    var invariantEx = new InvalidOperationException("Board.Undo returned false during a validated undo.");
                    ReportError("undo_invariant_violation", invariantEx);
                    await CommitImmediateFinishAndPublishAsync(sessionId, 0, EndReason.Error, invariantEx.Message)
                        .ConfigureAwait(false);
                    return false;
                }
            }

            BoardSnapshot snapshotAfterUndo = _board.CreateSnapshot();
            PublishEvent((seq, ts) => new UndoPerformedEvent(seq, sessionId, ts, finalSteps, snapshotAfterUndo));
            StartLoop(actors.Black, actors.White);
            return true;
        }
        finally
        {
            _opLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> ResignAsync(int player)
    {
        ThrowIfReentrant();
        if (player is not (1 or 2))
        {
            throw new ArgumentOutOfRangeException(nameof(player), player, "Player must be 1 (black) or 2 (white).");
        }

        ThrowIfDisposed();

        await _opLock.WaitAsync().ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (State != ControllerState.Playing)
            {
                return false;
            }

            await CancelCurrentLoopAsync().ConfigureAwait(false);
            if (State != ControllerState.Playing)
            {
                return false;
            }

            long sessionId = Interlocked.Read(ref _sessionId);
            await CommitImmediateFinishAndPublishAsync(sessionId, GetOpponent(player), EndReason.Resign, detail: null)
                .ConfigureAwait(false);
            return true;
        }
        finally
        {
            _opLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<MatchSummary> RunMatchToCompletionAsync(
        IActor black,
        IActor white,
        MatchConfig? config = null,
        CancellationToken ct = default)
    {
        ThrowIfReentrant();
        ArgumentNullException.ThrowIfNull(black);
        ArgumentNullException.ThrowIfNull(white);

        MatchConfig effectiveConfig = config ?? new MatchConfig();
        ValidateMatchConfig(effectiveConfig);
        ThrowIfDisposed();
        ct.ThrowIfCancellationRequested();

        var tcs = new TaskCompletionSource<MatchSummary>(TaskCreationOptions.RunContinuationsAsynchronously);
        double blackTotalMs = 0;
        double blackMaxMs = 0;
        int blackMoves = 0;
        double whiteTotalMs = 0;
        double whiteMaxMs = 0;
        int whiteMoves = 0;
        MatchSummary? pendingSummary = null;

        IDisposable? streamSub = null;
        IDisposable? shutdownSub = null;
        long mySessionId;

        try
        {
            await _opLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ThrowIfDisposed();
                mySessionId = await StartNewGameCoreAsync(
                    black,
                    white,
                    effectiveConfig,
                    isReset: false,
                    onBeforeLoopStart: sid =>
                    {
                        streamSub = Subscribe(ev =>
                        {
                            if (ev.SessionId != sid)
                            {
                                return;
                            }

                            if (ev is MoveAppliedEvent moveApplied)
                            {
                                if (moveApplied.Player == 1)
                                {
                                    blackMoves++;
                                    blackTotalMs += moveApplied.ElapsedMs;
                                    if (moveApplied.ElapsedMs > blackMaxMs)
                                    {
                                        blackMaxMs = moveApplied.ElapsedMs;
                                    }
                                }
                                else
                                {
                                    whiteMoves++;
                                    whiteTotalMs += moveApplied.ElapsedMs;
                                    if (moveApplied.ElapsedMs > whiteMaxMs)
                                    {
                                        whiteMaxMs = moveApplied.ElapsedMs;
                                    }
                                }
                            }
                            else if (ev is GameEndedEvent gameEnded)
                            {
                                pendingSummary = new MatchSummary(
                                    gameEnded.Winner,
                                    gameEnded.Reason,
                                    gameEnded.Detail,
                                    gameEnded.TotalMoves,
                                    _board.GetMoveHistory(),
                                    blackMoves > 0 ? blackTotalMs / blackMoves : 0,
                                    blackMaxMs,
                                    whiteMoves > 0 ? whiteTotalMs / whiteMoves : 0,
                                    whiteMaxMs);
                            }
                        });

                        shutdownSub = RegisterHook(GameHooks.GameShutdown, (payload, _) =>
                        {
                            if (payload.SessionId == sid)
                            {
                                if (payload.ShutdownReason == ShutdownReason.Finished && pendingSummary is not null)
                                {
                                    tcs.TrySetResult(pendingSummary);
                                }
                                else
                                {
                                    tcs.TrySetCanceled();
                                }
                            }

                            return ValueTask.CompletedTask;
                        });
                    }).ConfigureAwait(false);
            }
            finally
            {
                _opLock.Release();
            }

            try
            {
                return await tcs.Task.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                await _opLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                try
                {
                    if (Volatile.Read(ref _disposed) == 0
                        && Interlocked.Read(ref _sessionId) == mySessionId
                        && State == ControllerState.Playing)
                    {
                        await CancelCurrentLoopAsync().ConfigureAwait(false);
                        if (State == ControllerState.Playing)
                        {
                            PublishEvent((seq, ts) => new GameAbortedEvent(
                                seq,
                                mySessionId,
                                ts,
                                AbortReason.Cancelled,
                                _board.MoveCount));
                            await EnsureSessionShutdownAsync(mySessionId, ShutdownReason.Aborted).ConfigureAwait(false);
                            Volatile.Write(ref _state, (int)ControllerState.Idle);
                        }
                    }
                }
                finally
                {
                    _opLock.Release();
                }

                throw;
            }
        }
        finally
        {
            streamSub?.Dispose();
            shutdownSub?.Dispose();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        ThrowIfReentrant();
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await _opLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await CancelCurrentLoopAsync().ConfigureAwait(false);

            long activeId = Interlocked.Read(ref _activeSessionId);
            if (activeId != 0)
            {
                PublishEvent((seq, ts) => new GameAbortedEvent(
                    seq,
                    activeId,
                    ts,
                    AbortReason.Disposed,
                    _board.MoveCount));
                await EnsureSessionShutdownAsync(activeId, ShutdownReason.Disposed).ConfigureAwait(false);
            }

            Volatile.Write(ref _state, (int)ControllerState.Idle);
            _eventSystem.Clear();
        }
        finally
        {
            // Do not call _opLock.Dispose(); concurrent callers awaiting _opLock.WaitAsync() must
            // observe ObjectDisposedException cleanly after acquiring the lock rather than racing disposal.
            _opLock.Release();
        }
    }

    internal async Task<long> StartNewGameCoreAsync(
        IActor black,
        IActor white,
        MatchConfig effectiveConfig,
        bool isReset,
        Action<long>? onBeforeLoopStart)
    {
        await CancelCurrentLoopAsync().ConfigureAwait(false);

        long activeId = Interlocked.Read(ref _activeSessionId);
        if (activeId != 0)
        {
            PublishEvent((seq, ts) => new GameAbortedEvent(
                seq,
                activeId,
                ts,
                AbortReason.Restarted,
                _board.MoveCount));
            await EnsureSessionShutdownAsync(activeId, ShutdownReason.Aborted).ConfigureAwait(false);
        }

        Volatile.Write(ref _state, (int)ControllerState.Idle);

        long previousSessionId = Interlocked.Read(ref _sessionId);
        _board.Reset(effectiveConfig.Rule);
        foreach (Coord openingMove in effectiveConfig.OpeningMoves)
        {
            _board.PlaceMove(openingMove);
        }

        var blackInfo = new ActorDescriptor(black.Name, black.Type);
        var whiteInfo = new ActorDescriptor(white.Name, white.Type);

        _actors = new ActiveActors(black, white);
        Volatile.Write(ref _blackInfo, blackInfo);
        Volatile.Write(ref _whiteInfo, whiteInfo);
        Volatile.Write(ref _config, effectiveConfig);
        Volatile.Write(ref _lastEnd, null);

        long newSessionId = Interlocked.Increment(ref _sessionId);

        var startPayload = new BeforeGameStartPayload(blackInfo, whiteInfo, effectiveConfig, isReset);
        HookContext startCtx = CreateHookContext(
            newSessionId,
            ControllerState.Idle,
            _board.MoveCount,
            _board.CurrentPlayer,
            CancellationToken.None);
        await InvokeNotificationHookAsync(GameHooks.BeforeGameStart, startPayload, startCtx).ConfigureAwait(false);

        Volatile.Write(ref _state, (int)ControllerState.Playing);
        Interlocked.Exchange(ref _activeSessionId, newSessionId);

        try
        {
            PublishEvent((seq, ts) => new GameStartedEvent(
                seq,
                newSessionId,
                ts,
                previousSessionId,
                blackInfo.Name,
                whiteInfo.Name,
                blackInfo.Type,
                whiteInfo.Type,
                effectiveConfig.Rule,
                effectiveConfig.OpeningMoves,
                effectiveConfig.MoveTimeoutMs,
                isReset));

            onBeforeLoopStart?.Invoke(newSessionId);
            StartLoop(black, white);
        }
        catch (Exception ex)
        {
            ReportError("start_loop", ex);
            await CommitImmediateFinishAndPublishAsync(newSessionId, 0, EndReason.Error, ex.Message)
                .ConfigureAwait(false);
            throw;
        }

        return newSessionId;
    }

    private void StartLoop(IActor black, IActor white)
    {
        var cts = new CancellationTokenSource();
        long sessionId = Interlocked.Read(ref _sessionId);
        long loopGen = Volatile.Read(ref _loopGeneration);
        CancellationToken loopToken = cts.Token;

        _turnCts = cts;
        _loopTask = Task.Run(() => RunLoopAsync(sessionId, loopGen, black, white, loopToken), CancellationToken.None);
    }

    private async Task CancelCurrentLoopAsync()
    {
        lock (_genLock)
        {
            _loopGeneration++;
        }

        CancellationTokenSource? cts = _turnCts;
        Task? loopTask = _loopTask;
        _turnCts = null;
        _loopTask = null;

        if (cts is not null)
        {
            cts.Cancel();
        }

        bool abandoned = false;
        if (loopTask is not null)
        {
            int graceMs = _config.LoopExitGraceMs;
            try
            {
                await loopTask.WaitAsync(TimeSpan.FromMilliseconds(graceMs)).ConfigureAwait(false);
            }
            catch (TimeoutException ex)
            {
                abandoned = true;
                ReportError("loop_abandoned", ex);
            }
            catch (Exception ex)
            {
                ReportError("loop_faulted", ex);
            }
        }

        if (cts is not null && !abandoned)
        {
            cts.Dispose();
        }
    }

    private async Task RunLoopAsync(long sessionId, long loopGen, IActor black, IActor white, CancellationToken loopToken)
    {
        try
        {
            while (IsLive(loopGen, loopToken))
            {
                int player = _board.CurrentPlayer;
                IActor actor = player == 1 ? black : white;
                int moveCount = _board.MoveCount;

                PublishEvent((seq, ts) => new TurnStartedEvent(seq, sessionId, ts, player, actor.Type, moveCount));

                BoardSnapshot turnSnapshot = _board.CreateSnapshot();
                int? moveTimeoutMs = _config.MoveTimeoutMs;
                long turnStartTimestamp = Stopwatch.GetTimestamp();
                ImmutableArray<Coord> rejectedMoves = ImmutableArray<Coord>.Empty;
                int consecutiveInvalid = 0;

                CancellationTokenSource? timeoutCts = moveTimeoutMs.HasValue
                    ? new CancellationTokenSource(moveTimeoutMs.Value)
                    : null;
                CancellationTokenSource? linkedCts = timeoutCts is not null
                    ? CancellationTokenSource.CreateLinkedTokenSource(loopToken, timeoutCts.Token)
                    : null;
                CancellationToken turnToken = linkedCts?.Token ?? loopToken;

                try
                {
                    while (true)
                    {
                        int? remainingBudgetMs = null;
                        if (moveTimeoutMs.HasValue)
                        {
                            double elapsedBeforeRequest = Stopwatch.GetElapsedTime(turnStartTimestamp).TotalMilliseconds;
                            double remaining = moveTimeoutMs.Value - elapsedBeforeRequest;
                            if (remaining <= 0)
                            {
                                await FinishByCommitAsync(sessionId, loopGen, GetOpponent(player), EndReason.Timeout, detail: null)
                                    .ConfigureAwait(false);
                                return;
                            }

                            remainingBudgetMs = Math.Max(1, (int)Math.Ceiling(remaining));
                        }

                        Coord move;
                        try
                        {
                            Task<Coord> moveTask = actor.RequestMoveAsync(
                                turnSnapshot,
                                rejectedMoves,
                                remainingBudgetMs,
                                turnToken);
                            move = await AwaitMoveWithEnforcementAsync(moveTask, remainingBudgetMs, loopToken)
                                .ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
                        {
                            if (!IsLive(loopGen, loopToken))
                            {
                                return;
                            }

                            if (ex is TimeoutException || (timeoutCts is not null && timeoutCts.IsCancellationRequested))
                            {
                                await FinishByCommitAsync(sessionId, loopGen, GetOpponent(player), EndReason.Timeout, detail: null)
                                    .ConfigureAwait(false);
                                return;
                            }

                            throw;
                        }

                        double elapsedMs = Stopwatch.GetElapsedTime(turnStartTimestamp).TotalMilliseconds;
                        if (moveTimeoutMs.HasValue && elapsedMs >= moveTimeoutMs.Value)
                        {
                            await FinishByCommitAsync(sessionId, loopGen, GetOpponent(player), EndReason.Timeout, detail: null)
                                .ConfigureAwait(false);
                            return;
                        }

                        if (!IsLive(loopGen, loopToken))
                        {
                            return;
                        }

                        string? invalidReason = _board.CanPlaceMove(move)
                            ? null
                            : InvalidOccupiedOrOutOfBoundsReason;

                        if (invalidReason is null)
                        {
                            int currentMoveCount = _board.MoveCount;
                            var payload = new BeforeMovePayload(player, move, currentMoveCount);
                            HookContext ctx = CreateHookContext(
                                sessionId,
                                ControllerState.Playing,
                                currentMoveCount,
                                player,
                                loopToken);
                            HookResult hookResult = await InvokeInterceptableHookAsync(
                                GameHooks.BeforeMove,
                                payload,
                                ctx,
                                _config.HookErrorPolicy).ConfigureAwait(false);

                            if (hookResult.IsBlocked)
                            {
                                if (!IsLive(loopGen, loopToken))
                                {
                                    return;
                                }

                                invalidReason = hookResult.Reason ?? DefaultBlockedByHookReason;
                            }
                        }

                        if (invalidReason is null)
                        {
                            MoveCommitResult commit = CommitMove(loopGen, move);
                            if (commit.IsStale)
                            {
                                return;
                            }

                            if (commit.Result != MoveResult.Invalid)
                            {
                                PublishEvent((seq, ts) => new MoveAppliedEvent(
                                    seq,
                                    sessionId,
                                    ts,
                                    player,
                                    move,
                                    commit.MoveCount,
                                    elapsedMs));

                                if (commit.EndInfo is not null)
                                {
                                    await PublishEndAndShutdownAsync(sessionId, commit.EndInfo).ConfigureAwait(false);
                                    return;
                                }

                                break;
                            }

                            invalidReason = InvalidOccupiedOrOutOfBoundsReason;
                        }

                        PublishEvent((seq, ts) => new InvalidMoveEvent(seq, sessionId, ts, player, move, invalidReason));
                        rejectedMoves = rejectedMoves.Add(move);

                        if (actor.Type != ActorType.Human && ++consecutiveInvalid > _config.MaxAiInvalidRetries)
                        {
                            await FinishByCommitAsync(
                                sessionId,
                                loopGen,
                                GetOpponent(player),
                                EndReason.IllegalMove,
                                invalidReason).ConfigureAwait(false);
                            return;
                        }
                    }
                }
                finally
                {
                    linkedCts?.Dispose();
                    timeoutCts?.Dispose();
                }
            }
        }
        catch (OperationCanceledException) when (!IsLive(loopGen, loopToken))
        {
            // Expected cancellation triggered by external control command.
        }
        catch (Exception ex)
        {
            ReportError("turn_loop", ex);
            await FinishByCommitAsync(sessionId, loopGen, 0, EndReason.Error, ex.Message).ConfigureAwait(false);
        }
    }

    private static Task<Coord> AwaitMoveWithEnforcementAsync(
        Task<Coord> moveTask,
        int? remainingBudgetMs,
        CancellationToken loopToken)
    {
        if (!moveTask.IsCompleted)
        {
            _ = moveTask.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        return remainingBudgetMs.HasValue
            ? moveTask.WaitAsync(TimeSpan.FromMilliseconds(remainingBudgetMs.Value), loopToken)
            : moveTask.WaitAsync(loopToken);
    }

    internal MoveCommitResult CommitMove(long loopGen, Coord move)
    {
        lock (_genLock)
        {
            if (Volatile.Read(ref _loopGeneration) != loopGen)
            {
                return MoveCommitResult.Stale;
            }

            MoveResult result = _board.PlaceMove(move);
            int moveCount = _board.MoveCount;

            GameEndInfo? endInfo = result switch
            {
                MoveResult.BlackWin => new GameEndInfo(1, EndReason.FiveInARow, _board.GetWinningLine(), moveCount),
                MoveResult.WhiteWin => new GameEndInfo(2, EndReason.FiveInARow, _board.GetWinningLine(), moveCount),
                MoveResult.Draw => new GameEndInfo(0, EndReason.Draw, ImmutableArray<Coord>.Empty, moveCount),
                MoveResult.Forbidden => new GameEndInfo(2, EndReason.Forbidden, ImmutableArray<Coord>.Empty, moveCount),
                _ => null,
            };

            if (endInfo is not null)
            {
                Volatile.Write(ref _lastEnd, endInfo);
                Volatile.Write(ref _state, (int)ControllerState.Finished);
            }

            return new MoveCommitResult(false, result, moveCount, endInfo);
        }
    }

    internal async Task FinishByCommitAsync(long sessionId, long loopGen, int winner, EndReason reason, string? detail)
    {
        GameEndInfo? endInfo = null;
        lock (_genLock)
        {
            if (Volatile.Read(ref _loopGeneration) == loopGen && State == ControllerState.Playing)
            {
                endInfo = new GameEndInfo(winner, reason, ImmutableArray<Coord>.Empty, _board.MoveCount, detail);
                Volatile.Write(ref _lastEnd, endInfo);
                Volatile.Write(ref _state, (int)ControllerState.Finished);
            }
        }

        if (endInfo is not null)
        {
            await PublishEndAndShutdownAsync(sessionId, endInfo).ConfigureAwait(false);
        }
    }

    private async Task CommitImmediateFinishAndPublishAsync(long sessionId, int winner, EndReason reason, string? detail)
    {
        GameEndInfo endInfo;
        lock (_genLock)
        {
            endInfo = new GameEndInfo(winner, reason, ImmutableArray<Coord>.Empty, _board.MoveCount, detail);
            Volatile.Write(ref _lastEnd, endInfo);
            Volatile.Write(ref _state, (int)ControllerState.Finished);
        }

        await PublishEndAndShutdownAsync(sessionId, endInfo).ConfigureAwait(false);
    }

    private async Task PublishEndAndShutdownAsync(long sessionId, GameEndInfo endInfo)
    {
        PublishEvent((seq, ts) => new GameEndedEvent(
            seq,
            sessionId,
            ts,
            endInfo.Winner,
            endInfo.Reason,
            endInfo.WinningLine,
            endInfo.TotalMoves,
            endInfo.Detail));

        await EnsureSessionShutdownAsync(sessionId, ShutdownReason.Finished, endInfo.Reason).ConfigureAwait(false);
    }

    internal async Task EnsureSessionShutdownAsync(long sessionId, ShutdownReason shutdownReason, EndReason? endReason = null)
    {
        if (Interlocked.CompareExchange(ref _activeSessionId, 0, sessionId) != sessionId)
        {
            return;
        }

        var payload = new GameShutdownPayload(sessionId, shutdownReason, endReason);
        HookContext ctx = CreateHookContext(
            sessionId,
            State,
            _board.MoveCount,
            _board.CurrentPlayer,
            CancellationToken.None);
        await InvokeNotificationHookAsync(GameHooks.GameShutdown, payload, ctx).ConfigureAwait(false);
    }

    private void PublishEvent<TEvent>(Func<long, long, TEvent> factory)
        where TEvent : GameEvent
    {
        bool previous = _inCallback.Value;
        _inCallback.Value = true;
        try
        {
            _eventSystem.Publish(factory);
        }
        finally
        {
            _inCallback.Value = previous;
        }
    }

    private async ValueTask InvokeNotificationHookAsync<TPayload>(
        NotificationHook<TPayload> hook,
        TPayload payload,
        HookContext context)
        where TPayload : notnull
    {
        bool previous = _inCallback.Value;
        _inCallback.Value = true;
        try
        {
            await _eventSystem.InvokeNotificationHookAsync(hook, payload, context).ConfigureAwait(false);
        }
        finally
        {
            _inCallback.Value = previous;
        }
    }

    private async ValueTask<HookResult> InvokeInterceptableHookAsync<TPayload>(
        InterceptableHook<TPayload> hook,
        TPayload payload,
        HookContext context,
        HookErrorPolicy errorPolicy)
        where TPayload : notnull
    {
        bool previous = _inCallback.Value;
        _inCallback.Value = true;
        try
        {
            return await _eventSystem.InvokeInterceptableHookAsync(hook, payload, context, errorPolicy)
                .ConfigureAwait(false);
        }
        finally
        {
            _inCallback.Value = previous;
        }
    }

    private HookContext CreateHookContext(
        long sessionId,
        ControllerState state,
        int moveCount,
        int currentPlayer,
        CancellationToken ct) =>
        new(sessionId, state, moveCount, currentPlayer, _board.CreateSnapshot, _customEventBus, ct);

    private void ValidateMatchConfig(MatchConfig config)
    {
        if (config.MoveTimeoutMs is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(config), "MoveTimeoutMs must be greater than zero when specified.");
        }

        if (config.MaxAiInvalidRetries < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(config), "MaxAiInvalidRetries cannot be negative.");
        }

        if (config.LoopExitGraceMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(config), "LoopExitGraceMs must be greater than zero.");
        }

        if (config.OpeningMoves.Length >= BoardSnapshot.CellCount)
        {
            throw new ArgumentException("OpeningMoves must contain fewer than 225 moves.", nameof(config));
        }

        IBoard validationBoard = _validationBoardFactory(config.Rule);
        foreach (Coord coord in config.OpeningMoves)
        {
            if (!coord.IsInBounds())
            {
                throw new ArgumentException($"Opening move ({coord.Row}, {coord.Col}) is out of bounds.", nameof(config));
            }

            MoveResult result = validationBoard.PlaceMove(coord);
            if (result != MoveResult.Continue)
            {
                throw new ArgumentException(
                    $"Opening move ({coord.Row}, {coord.Col}) is invalid or terminates the match ({result}).",
                    nameof(config));
            }
        }
    }

    private void ReportError(string source, Exception ex) => _onError?.Invoke(source, ex);

    private bool IsLive(long loopGen, CancellationToken loopToken) =>
        Volatile.Read(ref _loopGeneration) == loopGen && !loopToken.IsCancellationRequested;

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

    private void ThrowIfReentrant()
    {
        if (_inCallback.Value)
        {
            throw new InvalidOperationException(
                "Controller write operations cannot be invoked synchronously from event callbacks or lifecycle hooks. " +
                "Dispatch the command asynchronously instead.");
        }
    }

    private static int CalculateUndoSteps(
        ActorType blackType,
        ActorType whiteType,
        int moveCount,
        int openingLength,
        int currentPlayer)
    {
        if (blackType == ActorType.Remote || whiteType == ActorType.Remote)
        {
            return 0;
        }

        if (blackType == ActorType.Ai && whiteType == ActorType.Ai)
        {
            return 0;
        }

        int undoable = moveCount - openingLength;
        if (blackType == ActorType.Human && whiteType == ActorType.Human)
        {
            return undoable >= 1 ? 1 : 0;
        }

        ActorType currentType = currentPlayer == 1 ? blackType : whiteType;
        if (currentType == ActorType.Human)
        {
            return undoable >= 2 ? 2 : 0;
        }

        return undoable >= 1 ? 1 : 0;
    }

    private static int GetOpponent(int player) => player == 1 ? 2 : 1;

    private sealed record ActiveActors(IActor Black, IActor White);

    internal readonly record struct MoveCommitResult(
        bool IsStale,
        MoveResult Result,
        int MoveCount,
        GameEndInfo? EndInfo)
    {
        public static MoveCommitResult Stale { get; } = new(true, MoveResult.Invalid, 0, null);
    }

    private sealed class ReentrancyGuardedEventBus(ICustomEventBus inner, AsyncLocal<bool> inCallback) : ICustomEventBus
    {
        public IDisposable Subscribe(string channel, Action<object?> handler) =>
            inner.Subscribe(channel, handler);

        public void Emit(string channel, object? payload = null)
        {
            bool previous = inCallback.Value;
            inCallback.Value = true;
            try
            {
                inner.Emit(channel, payload);
            }
            finally
            {
                inCallback.Value = previous;
            }
        }
    }
}
