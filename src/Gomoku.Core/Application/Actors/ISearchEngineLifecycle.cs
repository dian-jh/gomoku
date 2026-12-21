using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Actors;

/// <summary>
/// Optional lifecycle contract for stateful search engines and actors (e.g., transposition tables,
/// history heuristics, or MCTS trees) that benefit from an explicit new-game reset notification.
/// </summary>
public interface ISearchEngineLifecycle
{
    /// <summary>
    /// Notifies the engine that a new game (or reset) is starting under the specified rule set.
    /// Implementations should age or clear cross-game caches while still remaining resilient to undo via snapshots.
    /// </summary>
    /// <param name="rule">Rule variant for the upcoming match.</param>
    void OnNewGame(RuleKind rule);
}
