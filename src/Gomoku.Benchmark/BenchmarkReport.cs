using System.Collections.Immutable;
using Gomoku.Core.Application.Controller;

namespace Gomoku.Benchmark;

/// <summary>
/// Immutable aggregated summary produced at the end of a benchmark run.
/// </summary>
public sealed record BenchmarkReport
{
    private readonly ImmutableArray<MatchSummary> _matchSummaries;

    /// <summary>
    /// Initializes a new instance of the <see cref="BenchmarkReport"/> record.
    /// </summary>
    /// <param name="first">Aggregated statistics for the first competitor.</param>
    /// <param name="second">Aggregated statistics for the second competitor.</param>
    /// <param name="totalGames">Total number of matches completed in the benchmark.</param>
    /// <param name="totalElapsed">Total wall-clock duration of the benchmark run.</param>
    /// <param name="matchSummaries">Optional per-match summaries; default uninitialized arrays are normalized to empty.</param>
    public BenchmarkReport(
        CompetitorStats first,
        CompetitorStats second,
        int totalGames,
        TimeSpan totalElapsed,
        ImmutableArray<MatchSummary> matchSummaries = default)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        ArgumentOutOfRangeException.ThrowIfNegative(totalGames);
        ArgumentOutOfRangeException.ThrowIfLessThan(totalElapsed, TimeSpan.Zero);

        First = first;
        Second = second;
        TotalGames = totalGames;
        TotalElapsed = totalElapsed;
        _matchSummaries = matchSummaries.IsDefault ? ImmutableArray<MatchSummary>.Empty : matchSummaries;
    }

    /// <summary>
    /// Gets the aggregated statistics for the first competitor.
    /// </summary>
    public CompetitorStats First { get; }

    /// <summary>
    /// Gets the aggregated statistics for the second competitor.
    /// </summary>
    public CompetitorStats Second { get; }

    /// <summary>
    /// Gets the total number of matches completed.
    /// </summary>
    public int TotalGames { get; }

    /// <summary>
    /// Gets the total wall-clock elapsed duration of the benchmark run.
    /// </summary>
    public TimeSpan TotalElapsed { get; }

    /// <summary>
    /// Gets the throughput in completed games per second.
    /// </summary>
    public double GamesPerSecond => TotalElapsed > TimeSpan.Zero ? TotalGames / TotalElapsed.TotalSeconds : 0d;

    /// <summary>
    /// Gets the optional per-match summaries recorded during the run.
    /// </summary>
    public ImmutableArray<MatchSummary> MatchSummaries => _matchSummaries;

    public bool Equals(BenchmarkReport? other)
    {
        if (other is null)
        {
            return false;
        }

        return First.Equals(other.First)
            && Second.Equals(other.Second)
            && TotalGames == other.TotalGames
            && TotalElapsed == other.TotalElapsed
            && _matchSummaries.SequenceEqual(other._matchSummaries);
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(First);
        hash.Add(Second);
        hash.Add(TotalGames);
        hash.Add(TotalElapsed);
        foreach (MatchSummary summary in _matchSummaries)
        {
            hash.Add(summary);
        }

        return hash.ToHashCode();
    }
}
