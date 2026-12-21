using System.Collections.Immutable;
using Gomoku.Core.Application.Actors;

namespace Gomoku.Ai.Managed;

/// <summary>
/// Factory creating managed <see cref="ISearchEngine"/> instances by strategy kind.
/// </summary>
public static class SearchStrategyFactory
{
    private static readonly ImmutableArray<SearchStrategyKind> AvailableStrategies =
        [SearchStrategyKind.Random];

    /// <summary>
    /// Returns the collection of managed search strategies supported by this factory.
    /// </summary>
    public static IReadOnlyList<SearchStrategyKind> GetAvailableStrategies() => AvailableStrategies;

    /// <summary>
    /// Creates a new <see cref="ISearchEngine"/> instance for the specified strategy <paramref name="kind"/>.
    /// </summary>
    /// <param name="kind">The search strategy to create.</param>
    /// <param name="seed">Optional deterministic random seed for strategies using randomness.</param>
    /// <returns>A newly created <see cref="ISearchEngine"/> instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="kind"/> is not supported.</exception>
    public static ISearchEngine Create(SearchStrategyKind kind, int? seed = null) =>
        kind switch
        {
            SearchStrategyKind.Random => new RandomSearchEngine(seed),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, $"Unsupported search strategy: '{kind}'."),
        };
}
