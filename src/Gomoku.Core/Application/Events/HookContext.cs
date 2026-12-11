using Gomoku.Core.Application.Controller;
using Gomoku.Core.Domain.Board;

namespace Gomoku.Core.Application.Events;

/// <summary>
/// Zero-allocation read-only execution context supplied to lifecycle hook handlers.
/// </summary>
public readonly record struct HookContext(
    long SessionId,
    ControllerState State,
    int MoveCount,
    int CurrentPlayer,
    Func<BoardSnapshot> GetBoardSnapshot,
    ICustomEventBus Events,
    CancellationToken CancellationToken);
