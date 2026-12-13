using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Controller;

/// <summary>
/// Validates <see cref="MatchConfig"/> numeric bounds and opening move legality.
/// </summary>
internal static class MatchConfigValidator
{
    public static void Validate(MatchConfig config, Func<RuleKind, IBoard> validationBoardFactory)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(validationBoardFactory);

        config.Validate(nameof(config));

        if (config.OpeningMoves.Length >= BoardSnapshot.CellCount)
        {
            throw new ArgumentException("OpeningMoves must contain fewer than 225 moves.", nameof(config));
        }

        IBoard validationBoard = validationBoardFactory(config.Rule);
        foreach (Coord coord in config.OpeningMoves)
        {
            if (!coord.IsInBounds())
            {
                throw new ArgumentException($"Opening move ({coord.Row}, {coord.Col}) is out of bounds.", nameof(config));
            }

            MoveResult result = validationBoard.PlaceMove(coord);
            if (result != MoveResult.Continue)
            {
                throw new ArgumentException(
                    $"Opening move ({coord.Row}, {coord.Col}) is invalid or terminates the match ({result}).",
                    nameof(config));
            }
        }
    }
}
