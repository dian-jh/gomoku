using System.Collections.Immutable;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Domain.Rules;

/// <summary>
/// Freestyle Gomoku rule engine: any contiguous line of 5 or more same-color stones wins.
/// Evaluation follows strict precedence: five-in-a-row win &gt; 225-move draw.
/// </summary>
internal sealed class FreestyleRuleEngine : IRuleEngine
{
    private const int Stride = Coord.StandardBoardSize + 2;
    private const int WinLength = 5;
    private const int MaxMoves = Coord.StandardBoardSize * Coord.StandardBoardSize;

    // Direction steps in the 17x17 sentinel grid: horizontal, vertical, main diagonal, anti-diagonal.
    private static readonly int[] Directions = [1, Stride, Stride + 1, Stride - 1];

    private FreestyleRuleEngine()
    {
    }

    public static FreestyleRuleEngine Instance { get; } = new();

    public RuleKind Kind => RuleKind.Freestyle;

    public RuleEvalResult Evaluate(ReadOnlySpan<sbyte> grid, int lastMoveIndex, sbyte player, int moveCount)
    {
        foreach (int step in Directions)
        {
            int start = lastMoveIndex;
            while (grid[start - step] == player)
            {
                start -= step;
            }

            int end = lastMoveIndex;
            while (grid[end + step] == player)
            {
                end += step;
            }

            int count = ((end - start) / step) + 1;
            if (count >= WinLength)
            {
                ImmutableArray<Coord>.Builder line = ImmutableArray.CreateBuilder<Coord>(count);
                for (int idx = start; idx <= end; idx += step)
                {
                    line.Add(new Coord((idx / Stride) - 1, (idx % Stride) - 1));
                }

                MoveResult winResult = player == 1 ? MoveResult.BlackWin : MoveResult.WhiteWin;
                return new RuleEvalResult(winResult, line.MoveToImmutable());
            }
        }

        return moveCount >= MaxMoves
            ? new RuleEvalResult(MoveResult.Draw, ImmutableArray<Coord>.Empty)
            : new RuleEvalResult(MoveResult.Continue, ImmutableArray<Coord>.Empty);
    }
}
