namespace Gomoku.Core.Application.Events;

internal sealed class SubscriptionEntry<THandler>(THandler handler)
{
    public THandler Handler { get; } = handler;
}

internal sealed class UnsubscribeHandle(Action unsubscribe) : IDisposable
{
    private Action? _unsubscribe = unsubscribe;

    public void Dispose()
    {
        Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
    }
}
