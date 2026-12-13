using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Actors;

/// <summary>
/// Pluggable search backend contract decoupling AI actor scheduling from concrete managed or native search engines.
/// </summary>
public interface ISearchEngine : IDisposable
{
    /// <summary>
    /// Computes the next move for the specified board state and search constraints.
    /// </summary>
    /// <param name="request">Stack-allocated request containing the 225-byte board span, move count, rule, constraints, and cancellation token.</param>
    /// <returns>The chosen 0-based logical coordinate in the 15x15 playable grid.</returns>
    Coord Search(in SearchRequest request);
}
