namespace Gomoku.Benchmark;

/// <summary>
/// Immutable snapshot of incremental benchmark execution progress.
/// </summary>
public sealed record BenchmarkProgress
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BenchmarkProgress"/> record.
    /// </summary>
    /// <param name="completedGames">Number of matches completed so far.</param>
    /// <param name="totalGames">Total number of matches scheduled for the benchmark.</param>
    /// <param name="firstWins">Cumulative wins recorded for the first competitor.</param>
    /// <param name="secondWins">Cumulative wins recorded for the second competitor.</param>
    /// <param name="draws">Cumulative drawn matches recorded so far.</param>
    /// <param name="errors">Cumulative matches terminated due to an error so far.</param>
    public BenchmarkProgress(
        int completedGames,
        int totalGames,
        int firstWins,
        int secondWins,
        int draws,
        int errors = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(completedGames);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(totalGames, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(completedGames, totalGames);
        ArgumentOutOfRangeException.ThrowIfNegative(firstWins);
        ArgumentOutOfRangeException.ThrowIfNegative(secondWins);
        ArgumentOutOfRangeException.ThrowIfNegative(draws);
        ArgumentOutOfRangeException.ThrowIfNegative(errors);

        long recordedOutcomes = (long)firstWins + secondWins + draws + errors;
        if (recordedOutcomes > completedGames)
        {
            throw new ArgumentOutOfRangeException(
                nameof(completedGames),
                "The sum of wins, draws, and errors cannot exceed completedGames.");
        }

        CompletedGames = completedGames;
        TotalGames = totalGames;
        FirstWins = firstWins;
        SecondWins = secondWins;
        Draws = draws;
        Errors = errors;
    }

    /// <summary>
    /// Gets the number of matches completed so far.
    /// </summary>
    public int CompletedGames { get; }

    /// <summary>
    /// Gets the total number of matches scheduled for the benchmark.
    /// </summary>
    public int TotalGames { get; }

    /// <summary>
    /// Gets the cumulative win count for the first competitor.
    /// </summary>
    public int FirstWins { get; }

    /// <summary>
    /// Gets the cumulative win count for the second competitor.
    /// </summary>
    public int SecondWins { get; }

    /// <summary>
    /// Gets the cumulative draw count.
    /// </summary>
    public int Draws { get; }

    /// <summary>
    /// Gets the cumulative count of matches terminated due to errors.
    /// </summary>
    public int Errors { get; }
}
