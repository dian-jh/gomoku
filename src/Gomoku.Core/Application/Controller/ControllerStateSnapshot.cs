using Gomoku.Core.Application.Actors;
using Gomoku.Core.Domain.Board;

namespace Gomoku.Core.Application.Controller;

/// <summary>
/// Point-in-time read-only snapshot of controller state for view recovery,
/// mid-match subscription alignment, and reconnection.
/// </summary>
/// <param name="Seq">Monotonic event sequence number sampled before reading the remaining fields.</param>
/// <param name="SessionId">Current match session identifier (<c>0</c> before any match has started).</param>
/// <param name="State">Current controller lifecycle state (SSOT).</param>
/// <param name="Config">Immutable configuration of the current or most recent match.</param>
/// <param name="BlackInfo">Read-only metadata for the black actor, or <see langword="null"/> if idle.</param>
/// <param name="WhiteInfo">Read-only metadata for the white actor, or <see langword="null"/> if idle.</param>
/// <param name="Board">Storage-agnostic 15x15 read-only board snapshot.</param>
/// <param name="End">Termination details if the match has finished; otherwise <see langword="null"/>.</param>
public sealed record ControllerStateSnapshot(
    long Seq,
    long SessionId,
    ControllerState State,
    MatchConfig Config,
    ActorDescriptor? BlackInfo,
    ActorDescriptor? WhiteInfo,
    BoardSnapshot Board,
    GameEndInfo? End);
