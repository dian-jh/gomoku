namespace Gomoku.Core.Application.Events;

/// <summary>
/// Built-in lifecycle hook descriptors emitted by the game controller.
/// </summary>
public static class GameHooks
{
    /// <summary>
    /// Invoked before a match session starts.
    /// </summary>
    public static NotificationHook<BeforeGameStartPayload> BeforeGameStart { get; } = new("before_game_start");

    /// <summary>
    /// Interceptable hook invoked before a candidate move is committed.
    /// </summary>
    public static InterceptableHook<BeforeMovePayload> BeforeMove { get; } = new("before_move");

    /// <summary>
    /// Interceptable hook invoked before an undo operation is applied.
    /// </summary>
    public static InterceptableHook<BeforeUndoPayload> BeforeUndo { get; } = new("before_undo");

    /// <summary>
    /// Invoked once when a match session shuts down.
    /// </summary>
    public static NotificationHook<GameShutdownPayload> GameShutdown { get; } = new("game_shutdown");
}
