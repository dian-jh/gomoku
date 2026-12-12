using Gomoku.Core.Application.Controller;

namespace Gomoku.Benchmark;

/// <summary>
/// Immutable configuration controlling a multi-game benchmark run.
/// </summary>
public sealed record BenchmarkOptions
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BenchmarkOptions"/> record.
    /// </summary>
    /// <param name="gameCount">Total number of matches to execute (must be greater than zero).</param>
    /// <param name="maxConcurrency">Maximum number of matches allowed to run concurrently (must be greater than zero).</param>
    /// <param name="swapSides">Whether to alternate black/white seat assignment between competitors across matches.</param>
    /// <param name="matchConfig">Base match configuration applied to each game, or <see langword="null"/> for defaults.</param>
    /// <param name="includeMatchSummaries">Whether to retain per-match <see cref="MatchSummary"/> details in the final report.</param>
    public BenchmarkOptions(
        int gameCount,
        int maxConcurrency = 1,
        bool swapSides = true,
        MatchConfig? matchConfig = null,
        bool includeMatchSummaries = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(gameCount, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxConcurrency, 0);

        MatchConfig resolvedConfig = matchConfig ?? new MatchConfig();
        if (resolvedConfig.MoveTimeoutMs is <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(matchConfig),
                "MatchConfig.MoveTimeoutMs must be greater than zero when specified.");
        }

        if (resolvedConfig.MaxAiInvalidRetries < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(matchConfig),
                "MatchConfig.MaxAiInvalidRetries cannot be negative.");
        }

        if (resolvedConfig.LoopExitGraceMs <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(matchConfig),
                "MatchConfig.LoopExitGraceMs must be greater than zero.");
        }

        GameCount = gameCount;
        MaxConcurrency = maxConcurrency;
        SwapSides = swapSides;
        MatchConfig = resolvedConfig;
        IncludeMatchSummaries = includeMatchSummaries;
    }

    /// <summary>
    /// Gets the total number of matches to execute.
    /// </summary>
    public int GameCount { get; }

    /// <summary>
    /// Gets the maximum number of matches executed concurrently.
    /// </summary>
    public int MaxConcurrency { get; }

    /// <summary>
    /// Gets a value indicating whether competitors alternate black and white seats across matches.
    /// </summary>
    public bool SwapSides { get; }

    /// <summary>
    /// Gets the base match configuration applied to every benchmark game.
    /// </summary>
    public MatchConfig MatchConfig { get; }

    /// <summary>
    /// Gets a value indicating whether per-match <see cref="MatchSummary"/> entries are included in the report.
    /// </summary>
    public bool IncludeMatchSummaries { get; }
}
