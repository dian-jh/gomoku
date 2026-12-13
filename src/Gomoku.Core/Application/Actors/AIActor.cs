using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Actors;

/// <summary>
/// Managed scheduling shell wrapping an <see cref="ISearchEngine"/> with thread-pool dispatch,
/// single-slot reentrancy protection, cancellation bridging, and safe disposal.
/// </summary>
public sealed class AIActor : IActor, ISearchEngineLifecycle, IDisposable, IAsyncDisposable
{
    private readonly ISearchEngine _engine;
    private readonly SemaphoreSlim _searchGate = new(1, 1);
    private readonly Action<SearchProgress>? _onProgress;
    private readonly bool _ownsEngine;
    private int _disposed;

    public AIActor(
        ISearchEngine engine,
        string name = "AI",
        bool ownsEngine = true,
        Action<SearchProgress>? onProgress = null)
    {
        ArgumentNullException.ThrowIfNull(engine);
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Actor name cannot be empty.", nameof(name));
        }

        _engine = engine;
        Name = name;
        _ownsEngine = ownsEngine;
        _onProgress = onProgress;
    }

    public string Name { get; }

    public ActorType Type => ActorType.Ai;

    public async Task<Coord> RequestMoveAsync(
        BoardSnapshot snapshot,
        IReadOnlyList<Coord> rejectedMoves,
        int? timeBudgetMs = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(rejectedMoves);

        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ct.ThrowIfCancellationRequested();

        await _searchGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            ct.ThrowIfCancellationRequested();

            Action<SearchProgress>? onProgress = _onProgress;
            Action<SearchProgress>? progressCallback = onProgress is null
                ? null
                : progress =>
                {
                    try
                    {
                        onProgress(progress);
                    }
                    catch (Exception)
                    {
                        // Isolate progress subscriber failures so search is never aborted.
                    }
                };

            Coord move;
            try
            {
                move = await Task.Run(
                    () =>
                    {
                        var request = new SearchRequest(
                            snapshot.Cells.Span,
                            snapshot.CurrentPlayer,
                            snapshot.MoveCount,
                            snapshot.Rule,
                            snapshot.LastMove,
                            rejectedMoves,
                            timeBudgetMs,
                            progressCallback,
                            ct);
                        return _engine.Search(in request);
                    },
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (ct.IsCancellationRequested && ex.CancellationToken != ct)
            {
                throw new OperationCanceledException(ex.Message, ex, ct);
            }

            ct.ThrowIfCancellationRequested();
            return move;
        }
        finally
        {
            _searchGate.Release();
        }
    }

    /// <inheritdoc />
    public void OnNewGame(RuleKind rule)
    {
        if (Volatile.Read(ref _disposed) != 0 || _engine is not ISearchEngineLifecycle lifecycle)
        {
            return;
        }

        _searchGate.Wait();
        try
        {
            if (Volatile.Read(ref _disposed) == 0)
            {
                lifecycle.OnNewGame(rule);
            }
        }
        finally
        {
            _searchGate.Release();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (!_ownsEngine)
        {
            return;
        }

        _searchGate.Wait();
        try
        {
            _engine.Dispose();
        }
        finally
        {
            _searchGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (!_ownsEngine)
        {
            return;
        }

        await _searchGate.WaitAsync().ConfigureAwait(false);
        try
        {
            _engine.Dispose();
        }
        finally
        {
            _searchGate.Release();
        }
    }
}
