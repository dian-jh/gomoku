namespace Gomoku.Ai.Native;

/// <summary>
/// Configuration options for creating a <see cref="NativeSearchEngine"/> instance.
/// </summary>
/// <param name="Strategy">The C11 search strategy to execute.</param>
/// <param name="MaxDepth">Search depth for tree strategies (1..16).</param>
/// <param name="CandidateRadius">
/// Chebyshev distance radius around existing stones for move generation.
/// Set to <c>0</c> to search the entire 15x15 board exhaustively.
/// </param>
/// <param name="Seed">Optional deterministic seed for strategies using randomness.</param>
public sealed record NativeEngineOptions(
    NativeStrategyKind Strategy,
    int MaxDepth = 2,
    int CandidateRadius = 2,
    ulong? Seed = null);
