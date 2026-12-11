using System.Collections.Immutable;

namespace Gomoku.Core.Domain.Primitives;

internal static class CoordArrayHelper
{
    public static ImmutableArray<Coord> Normalize(ImmutableArray<Coord> array) =>
        array.IsDefault ? ImmutableArray<Coord>.Empty : array;

    public static bool SequenceEqual(ImmutableArray<Coord> left, ImmutableArray<Coord> right) =>
        Normalize(left).AsSpan().SequenceEqual(Normalize(right).AsSpan());

    public static void AddToHashCode(ref HashCode hash, ImmutableArray<Coord> array)
    {
        foreach (Coord coord in Normalize(array))
        {
            hash.Add(coord);
        }
    }
}
