namespace Gomoku.Core.Application.Events;

/// <summary>
/// Three-tier event system contract exposing the read-only event stream, interceptable lifecycle hooks, and custom pub/sub bus.
/// </summary>
public interface IEventSystem
{
    /// <summary>
    /// Cross-module publish/subscribe bus for custom channels.
    /// </summary>
    ICustomEventBus Events { get; }

    /// <summary>
    /// Subscribes a read-only observer to the unified <see cref="GameEvent"/> stream.
    /// </summary>
    IDisposable Subscribe(Action<GameEvent> listener);

    /// <summary>
    /// Registers a handler invoked before a match session starts.
    /// </summary>
    IDisposable OnBeforeGameStart(Func<BeforeGameStartPayload, HookContext, ValueTask> handler);

    /// <summary>
    /// Registers an interceptable handler invoked before a candidate move is committed.
    /// </summary>
    IDisposable OnBeforeMove(Func<BeforeMovePayload, HookContext, ValueTask<HookResult>> handler);

    /// <summary>
    /// Registers an interceptable handler invoked before an undo operation is applied.
    /// </summary>
    IDisposable OnBeforeUndo(Func<BeforeUndoPayload, HookContext, ValueTask<HookResult>> handler);

    /// <summary>
    /// Registers a handler invoked once when a match session shuts down.
    /// </summary>
    IDisposable OnGameShutdown(Func<GameShutdownPayload, HookContext, ValueTask> handler);
}
