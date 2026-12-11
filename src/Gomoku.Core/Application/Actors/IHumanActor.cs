using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Actors;

/// <summary>
/// Push-to-pull adapter contract allowing UI layers to submit human moves to an awaiting turn.
/// </summary>
public interface IHumanActor : IActor
{
    /// <summary>
    /// Indicates whether the actor is currently awaiting a move submission for an active turn.
    /// </summary>
    bool IsWaitingForInput { get; }

    /// <summary>
    /// Attempts to submit a move coordinate for the currently awaiting turn.
    /// </summary>
    /// <param name="coord">The submitted 0-based logical board coordinate.</param>
    /// <returns><see langword="true"/> if the move was accepted into the active turn; otherwise, <see langword="false"/>.</returns>
    bool TrySubmitMove(Coord coord);
}
