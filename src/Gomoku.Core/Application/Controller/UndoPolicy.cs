using Gomoku.Core.Application.Actors;

namespace Gomoku.Core.Application.Controller;

/// <summary>
/// Single source of truth for calculating allowed undo steps across controller and presentation layers.
/// </summary>
public static class UndoPolicy
{
    /// <summary>
    /// Computes how many plies can be undone for the given actor pairing and board state.
    /// Returns <c>0</c> when undo is disallowed.
    /// </summary>
    public static int CalculateUndoSteps(
        ActorType blackType,
        ActorType whiteType,
        int moveCount,
        int openingLength,
        int currentPlayer)
    {
        if (blackType == ActorType.Remote || whiteType == ActorType.Remote)
        {
            return 0;
        }

        if (blackType == ActorType.Ai && whiteType == ActorType.Ai)
        {
            return 0;
        }

        int undoable = moveCount - openingLength;
        if (blackType == ActorType.Human && whiteType == ActorType.Human)
        {
            return undoable >= 1 ? 1 : 0;
        }

        ActorType currentType = currentPlayer == 1 ? blackType : whiteType;
        if (currentType == ActorType.Human)
        {
            return undoable >= 2 ? 2 : 0;
        }

        return undoable >= 1 ? 1 : 0;
    }

    /// <summary>
    /// Returns <see langword="true"/> when at least one ply can be undone for the given state.
    /// </summary>
    public static bool CanUndo(
        ActorType blackType,
        ActorType whiteType,
        int moveCount,
        int openingLength,
        int currentPlayer) =>
        CalculateUndoSteps(blackType, whiteType, moveCount, openingLength, currentPlayer) > 0;
}
