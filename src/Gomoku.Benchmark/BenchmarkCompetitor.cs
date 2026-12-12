using Gomoku.Core.Application.Actors;

namespace Gomoku.Benchmark;

/// <summary>
/// Immutable descriptor of a benchmark participant paired with a per-match search engine factory.
/// </summary>
public sealed record BenchmarkCompetitor
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BenchmarkCompetitor"/> record.
    /// </summary>
    /// <param name="name">Display name identifying the competitor in progress updates and reports.</param>
    /// <param name="engineFactory">Factory invoked to create an isolated <see cref="ISearchEngine"/> instance for each match.</param>
    public BenchmarkCompetitor(string name, Func<ISearchEngine> engineFactory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(engineFactory);

        Name = name;
        EngineFactory = engineFactory;
    }

    /// <summary>
    /// Gets the display name identifying the competitor.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the factory used to create an isolated <see cref="ISearchEngine"/> instance per match.
    /// </summary>
    public Func<ISearchEngine> EngineFactory { get; }
}
