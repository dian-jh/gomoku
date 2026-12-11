namespace Gomoku.Core.Application.Actors;

/// <summary>
/// Categorizes the decision source of an <see cref="IActor"/>.
/// </summary>
public enum ActorType
{
    Human = 0,
    Ai = 1,
    Remote = 2,
}
