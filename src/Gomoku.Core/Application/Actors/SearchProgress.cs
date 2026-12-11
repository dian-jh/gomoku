using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Actors;

/// <summary>
/// Incremental search telemetry reported by an <see cref="ISearchEngine"/> during iterative deepening.
/// </summary>
public sealed record SearchProgress(int Depth, Coord BestMove, int Score, long NodesVisited);
