using System.Runtime.InteropServices;
using Gomoku.Core.Application.Actors;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Ai.Native;

/// <summary>
/// Managed <see cref="ISearchEngine"/> adapter backed by the C11 native library (<c>gomoku_engine</c>).
/// </summary>
public sealed unsafe class NativeSearchEngine : ISearchEngine
{
    private const int BoardSize = Coord.StandardBoardSize;
    private const int CellCount = BoardSize * BoardSize;

    private readonly EngineSafeHandle _handle;
    private int _disposed;

    /// <summary>
    /// Initializes a new <see cref="NativeSearchEngine"/> using the specified <paramref name="options"/>.
    /// </summary>
    public NativeSearchEngine(NativeEngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var config = new NativeMethods.NativeEngineConfig
        {
            Strategy = (int)options.Strategy,
            MaxDepth = options.MaxDepth,
            CandidateRadius = options.CandidateRadius,
            UseSeed = options.Seed.HasValue ? 1 : 0,
            Seed = options.Seed ?? 0UL,
        };

        EngineSafeHandle handle = NativeMethods.Create(in config);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            throw new InvalidOperationException(
                $"Failed to create native gomoku engine (strategy={options.Strategy}, depth={options.MaxDepth}, radius={options.CandidateRadius}).");
        }

        _handle = handle;
    }

    /// <summary>
    /// Returns the semantic version string reported by the loaded native engine binary.
    /// </summary>
    public static string GetEngineVersion()
    {
        nint ptr = NativeMethods.Version();
        return Marshal.PtrToStringUTF8(ptr) ?? string.Empty;
    }

    /// <inheritdoc />
    public Coord Search(in SearchRequest request)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        request.CancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request.RejectedMoves);

        ReadOnlySpan<byte> cells = request.Cells;
        if (cells.Length != CellCount)
        {
            throw new ArgumentException($"Board cell span must contain exactly {CellCount} elements.", nameof(request));
        }

        Span<int> rejectedBuffer = stackalloc int[CellCount];
        int rejectedCount = 0;
        IReadOnlyList<Coord> rejectedMoves = request.RejectedMoves;
        for (int i = 0; i < rejectedMoves.Count && rejectedCount < CellCount; i++)
        {
            Coord coord = rejectedMoves[i];
            if (coord.IsInBounds(BoardSize))
            {
                rejectedBuffer[rejectedCount++] = (coord.Row * BoardSize) + coord.Col;
            }
        }

        int[] cancelBox = new int[1];
        using CancellationTokenRegistration cancelRegistration = request.CancellationToken.Register(
            static state => Volatile.Write(ref ((int[])state!)[0], 1),
            cancelBox);

        int status;
        NativeMethods.NativeSearchResult result;

        fixed (byte* cellsPtr = cells)
        fixed (int* rejectedPtr = rejectedBuffer)
        fixed (int* cancelPtr = cancelBox)
        {
            var nativeRequest = new NativeMethods.NativeSearchRequest
            {
                Cells = cellsPtr,
                CurrentPlayer = request.CurrentPlayer,
                MoveCount = request.MoveCount,
                Rule = (int)request.Rule,
                LastMoveIndex = request.LastMove.HasValue
                    ? (request.LastMove.Value.Row * BoardSize) + request.LastMove.Value.Col
                    : -1,
                RejectedIndices = rejectedCount > 0 ? rejectedPtr : null,
                RejectedCount = rejectedCount,
                TimeBudgetMs = request.TimeBudgetMs ?? 0,
                CancelFlag = cancelPtr,
            };

            status = NativeMethods.Search(_handle, in nativeRequest, out result);
        }

        if (status == NativeMethods.StatusCancelled)
        {
            request.CancellationToken.ThrowIfCancellationRequested();
            throw new OperationCanceledException(request.CancellationToken);
        }

        if (status == NativeMethods.StatusNoLegalMove)
        {
            throw new InvalidOperationException("No legal empty cells are available.");
        }

        if (status == NativeMethods.StatusInvalidArg)
        {
            throw new ArgumentException("Native search engine rejected invalid search arguments.", nameof(request));
        }

        if (status != NativeMethods.StatusOk)
        {
            throw new InvalidOperationException($"Native search engine failed with status code {status}.");
        }

        var bestMove = new Coord(result.BestRow, result.BestCol);
        request.OnProgress?.Invoke(new SearchProgress(
            result.DepthReached,
            bestMove,
            result.Score,
            (long)result.NodesVisited));

        return bestMove;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _handle.Dispose();
        }
    }
}
