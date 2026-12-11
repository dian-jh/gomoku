using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Domain.Rules;

/// <summary>
/// Internal strategy for evaluating move outcomes on the board's private 17x17 sentinel grid.
/// Kept internal so the 17x17 storage layout and internal indices never leak outside <c>Gomoku.Core</c>.
/// Evaluation follows strict precedence: five-in-a-row win &gt; Renju forbidden move (Black) &gt; 225-move draw.
/// </summary>
internal interface IRuleEngine
{
    /// <summary>
    /// Gets the rule variant implemented by this engine.
    /// </summary>
    RuleKind Kind { get; }

    /// <summary>
    /// Evaluates the board immediately after a move has been written to the internal grid and <paramref name="moveCount"/> incremented.
    /// </summary>
    /// <param name="grid">Internal 17x17 sentinel grid (length 289; <c>-1</c> border sentinel, <c>0</c> empty, <c>1</c> black, <c>2</c> white).</param>
    /// <param name="lastMoveIndex">Internal 17x17 index <c>(row + 1) * 17 + (col + 1)</c> of the move just placed.</param>
    /// <param name="player">Stone value of the player who just moved (<c>1</c> black, <c>2</c> white).</param>
    /// <param name="moveCount">Total move count after placing the current move (<c>1..225</c>).</param>
    /// <returns>The evaluated move outcome and ordered winning line (or empty).</returns>
    RuleEvalResult Evaluate(ReadOnlySpan<sbyte> grid, int lastMoveIndex, sbyte player, int moveCount);
}
