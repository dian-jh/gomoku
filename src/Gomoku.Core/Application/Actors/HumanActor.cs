using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Actors;

/// <summary>
/// Push-to-pull adapter translating UI move submissions into cancellable <see cref="IActor"/> requests.
/// </summary>
public sealed class HumanActor : IHumanActor
{
    private TaskCompletionSource<Coord>? _pendingTcs;

    public HumanActor(string name = "Human")
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Actor name cannot be empty.", nameof(name));
        }

        Name = name;
    }

    public string Name { get; }

    public ActorType Type => ActorType.Human;

    public bool IsWaitingForInput => Volatile.Read(ref _pendingTcs) is not null;

    public Task<Coord> RequestMoveAsync(
        BoardSnapshot snapshot,
        IReadOnlyList<Coord> rejectedMoves,
        int? timeBudgetMs = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(rejectedMoves);

        if (ct.IsCancellationRequested)
        {
            return Task.FromCanceled<Coord>(ct);
        }

        var tcs = new TaskCompletionSource<Coord>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _pendingTcs, tcs, null) is not null)
        {
            throw new InvalidOperationException("HumanActor already has a pending move request.");
        }

        if (ct.CanBeCanceled)
        {
            CancellationTokenRegistration registration = ct.Register(() =>
            {
                _ = Interlocked.CompareExchange(ref _pendingTcs, null, tcs);
                tcs.TrySetCanceled(ct);
            });

            _ = tcs.Task.ContinueWith(
                _ => registration.Dispose(),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        return tcs.Task;
    }

    public bool TrySubmitMove(Coord coord)
    {
        TaskCompletionSource<Coord>? tcs = Interlocked.Exchange(ref _pendingTcs, null);
        return tcs is not null && tcs.TrySetResult(coord);
    }
}
