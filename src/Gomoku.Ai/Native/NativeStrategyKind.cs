namespace Gomoku.Ai.Native;

/// <summary>
/// Search strategies implemented by the C11 native engine (<c>gomoku_engine</c>).
/// </summary>
public enum NativeStrategyKind
{
    /// <summary>
    /// Uniform random legal move selection using a per-instance SplitMix64 PRNG.
    /// </summary>
    Random = 0,

    /// <summary>
    /// Pure unpruned Minimax search over the game tree.
    /// </summary>
    Minimax = 1,
}
