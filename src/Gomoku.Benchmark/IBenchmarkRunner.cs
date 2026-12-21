namespace Gomoku.Benchmark;

/// <summary>
/// Orchestrates headless multi-game benchmark matches between two search engine competitors.
/// </summary>
public interface IBenchmarkRunner
{
    /// <summary>
    /// Runs a benchmark series between <paramref name="first"/> and <paramref name="second"/> according to <paramref name="options"/>.
    /// </summary>
    /// <param name="first">The first competitor.</param>
    /// <param name="second">The second competitor.</param>
    /// <param name="options">Immutable benchmark execution options.</param>
    /// <param name="progress">Optional progress sink notified as matches complete.</param>
    /// <param name="ct">Cancellation token used to abort the benchmark run.</param>
    /// <returns>An aggregated <see cref="BenchmarkReport"/> for the completed benchmark series.</returns>
    Task<BenchmarkReport> RunAsync(
        BenchmarkCompetitor first,
        BenchmarkCompetitor second,
        BenchmarkOptions options,
        IProgress<BenchmarkProgress>? progress = null,
        CancellationToken ct = default);
}
