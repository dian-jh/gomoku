using Gomoku.Core.Application.Actors;
using Gomoku.Core.Application.Controller;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Events;

/// <summary>
/// Payload delivered to <c>before_game_start</c> lifecycle hooks.
/// </summary>
public sealed record BeforeGameStartPayload(
    ActorDescriptor BlackInfo,
    ActorDescriptor WhiteInfo,
    MatchConfig Config,
    bool IsReset);

/// <summary>
/// Payload delivered to <c>before_move</c> lifecycle hooks.
/// </summary>
public sealed record BeforeMovePayload(int Player, Coord Move, int MoveCount);

/// <summary>
/// Payload delivered to <c>before_undo</c> lifecycle hooks.
/// </summary>
public sealed record BeforeUndoPayload(int EstimatedSteps, int CurrentPlayer, int MoveCount);

/// <summary>
/// Payload delivered to <c>game_shutdown</c> lifecycle hooks.
/// </summary>
public sealed record GameShutdownPayload(
    long SessionId,
    ShutdownReason ShutdownReason,
    EndReason? EndReason = null);
