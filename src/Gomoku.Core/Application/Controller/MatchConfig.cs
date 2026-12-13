using System.Collections.Immutable;
using Gomoku.Core.Application.Events;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Core.Application.Controller;

/// <summary>
/// Immutable configuration for a Gomoku match.
/// </summary>
public sealed record MatchConfig
{
    private readonly ImmutableArray<Coord> _openingMoves = ImmutableArray<Coord>.Empty;

    /// <summary>
    /// Gets the rule set governing win and forbidden-move evaluation.
    /// </summary>
    public RuleKind Rule { get; init; } = RuleKind.Freestyle;

    /// <summary>
    /// Gets the fixed opening moves placed alternately before the turn loop starts.
    /// Default uninitialized arrays are normalized to <see cref="ImmutableArray{T}.Empty"/>.
    /// </summary>
    public ImmutableArray<Coord> OpeningMoves
    {
        get => _openingMoves;
        init => _openingMoves = CoordArrayHelper.Normalize(value);
    }

    /// <summary>
    /// Gets the optional per-turn time limit in milliseconds, or <see langword="null"/> for untimed play.
    /// </summary>
    public int? MoveTimeoutMs { get; init; }

    /// <summary>
    /// Gets the maximum number of invalid move retries allowed for non-human actors per turn before forfeit.
    /// </summary>
    public int MaxAiInvalidRetries { get; init; }

    /// <summary>
    /// Gets the error handling policy applied when an interceptable lifecycle hook throws an unexpected exception.
    /// </summary>
    public HookErrorPolicy HookErrorPolicy { get; init; } = HookErrorPolicy.FailOpen;

    /// <summary>
    /// Gets the grace period in milliseconds to wait for a canceled turn loop to exit before abandoning it.
    /// </summary>
    public int LoopExitGraceMs { get; init; } = 2000;

    /// <summary>
    /// Validates basic numeric invariants of this configuration.
    /// </summary>
    /// <param name="paramName">Optional caller parameter name used in thrown exceptions.</param>
    public void Validate(string? paramName = null)
    {
        if (MoveTimeoutMs is <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName ?? nameof(MoveTimeoutMs),
                MoveTimeoutMs,
                "MatchConfig.MoveTimeoutMs must be greater than zero when specified.");
        }

        if (MaxAiInvalidRetries < 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName ?? nameof(MaxAiInvalidRetries),
                MaxAiInvalidRetries,
                "MatchConfig.MaxAiInvalidRetries cannot be negative.");
        }

        if (LoopExitGraceMs <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName ?? nameof(LoopExitGraceMs),
                LoopExitGraceMs,
                "MatchConfig.LoopExitGraceMs must be greater than zero.");
        }
    }

    public bool Equals(MatchConfig? other)
    {
        if (other is null)
        {
            return false;
        }

        return Rule == other.Rule
            && CoordArrayHelper.SequenceEqual(_openingMoves, other._openingMoves)
            && MoveTimeoutMs == other.MoveTimeoutMs
            && MaxAiInvalidRetries == other.MaxAiInvalidRetries
            && HookErrorPolicy == other.HookErrorPolicy
            && LoopExitGraceMs == other.LoopExitGraceMs;
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(Rule);
        CoordArrayHelper.AddToHashCode(ref hash, _openingMoves);
        hash.Add(MoveTimeoutMs);
        hash.Add(MaxAiInvalidRetries);
        hash.Add(HookErrorPolicy);
        hash.Add(LoopExitGraceMs);
        return hash.ToHashCode();
    }
}
