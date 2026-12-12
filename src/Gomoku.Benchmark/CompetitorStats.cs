namespace Gomoku.Benchmark;

/// <summary>
/// Immutable per-competitor outcome and move-timing statistics aggregated across a benchmark run.
/// </summary>
public sealed record CompetitorStats
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CompetitorStats"/> record.
    /// </summary>
    /// <param name="name">Display name of the competitor.</param>
    /// <param name="wins">Total wins across all seats.</param>
    /// <param name="losses">Total losses across all seats.</param>
    /// <param name="draws">Total drawn games.</param>
    /// <param name="blackWins">Wins achieved while playing black (first mover).</param>
    /// <param name="whiteWins">Wins achieved while playing white (second mover).</param>
    /// <param name="timeoutLosses">Losses caused by exceeding the per-turn move timeout.</param>
    /// <param name="illegalMoveLosses">Losses caused by illegal or forbidden moves.</param>
    /// <param name="errorGames">Matches terminated due to an unhandled runtime error.</param>
    /// <param name="averageMoveMs">Average single-move elapsed time in milliseconds.</param>
    /// <param name="maxMoveMs">Maximum single-move elapsed time in milliseconds.</param>
    public CompetitorStats(
        string name,
        int wins,
        int losses,
        int draws,
        int blackWins,
        int whiteWins,
        int timeoutLosses,
        int illegalMoveLosses,
        int errorGames,
        double averageMoveMs,
        double maxMoveMs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(wins);
        ArgumentOutOfRangeException.ThrowIfNegative(losses);
        ArgumentOutOfRangeException.ThrowIfNegative(draws);
        ArgumentOutOfRangeException.ThrowIfNegative(blackWins);
        ArgumentOutOfRangeException.ThrowIfNegative(whiteWins);
        ArgumentOutOfRangeException.ThrowIfNegative(timeoutLosses);
        ArgumentOutOfRangeException.ThrowIfNegative(illegalMoveLosses);
        ArgumentOutOfRangeException.ThrowIfNegative(errorGames);

        if ((long)blackWins + whiteWins != wins)
        {
            throw new ArgumentOutOfRangeException(
                nameof(wins),
                "BlackWins plus WhiteWins must equal Wins.");
        }

        if ((long)timeoutLosses + illegalMoveLosses > losses)
        {
            throw new ArgumentOutOfRangeException(
                nameof(losses),
                "TimeoutLosses plus IllegalMoveLosses cannot exceed Losses.");
        }

        if (!double.IsFinite(averageMoveMs) || averageMoveMs < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(averageMoveMs),
                "AverageMoveMs must be a finite non-negative number.");
        }

        if (!double.IsFinite(maxMoveMs) || maxMoveMs < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxMoveMs),
                "MaxMoveMs must be a finite non-negative number.");
        }

        Name = name;
        Wins = wins;
        Losses = losses;
        Draws = draws;
        BlackWins = blackWins;
        WhiteWins = whiteWins;
        TimeoutLosses = timeoutLosses;
        IllegalMoveLosses = illegalMoveLosses;
        ErrorGames = errorGames;
        AverageMoveMs = averageMoveMs;
        MaxMoveMs = maxMoveMs;
    }

    /// <summary>
    /// Gets the display name of the competitor.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the total number of wins.
    /// </summary>
    public int Wins { get; }

    /// <summary>
    /// Gets the total number of losses.
    /// </summary>
    public int Losses { get; }

    /// <summary>
    /// Gets the total number of draws.
    /// </summary>
    public int Draws { get; }

    /// <summary>
    /// Gets the number of wins achieved while playing black (first mover).
    /// </summary>
    public int BlackWins { get; }

    /// <summary>
    /// Gets the number of wins achieved while playing white (second mover).
    /// </summary>
    public int WhiteWins { get; }

    /// <summary>
    /// Gets the number of losses caused by per-turn timeout.
    /// </summary>
    public int TimeoutLosses { get; }

    /// <summary>
    /// Gets the number of losses caused by illegal or forbidden moves.
    /// </summary>
    public int IllegalMoveLosses { get; }

    /// <summary>
    /// Gets the number of matches terminated due to errors.
    /// </summary>
    public int ErrorGames { get; }

    /// <summary>
    /// Gets the average single-move elapsed time in milliseconds.
    /// </summary>
    public double AverageMoveMs { get; }

    /// <summary>
    /// Gets the maximum single-move elapsed time in milliseconds.
    /// </summary>
    public double MaxMoveMs { get; }
}
