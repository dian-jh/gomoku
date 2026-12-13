using System.Collections.Immutable;
using Gomoku.Core.Application.Actors;
using Gomoku.Core.Application.Controller;
using Gomoku.Core.Application.Events;
using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;
using Gomoku.Web.State;

namespace Gomoku.Tests.Web;

public sealed class GameViewStateTests
{
    [Fact]
    public void InitializeFromSnapshot_PopulatesBoardAndFiltersStaleEvents()
    {
        var board = new Board();
        board.PlaceMove(new Coord(7, 7));
        var config = new MatchConfig { OpeningMoves = [new Coord(7, 7)] };
        var snapshot = new ControllerStateSnapshot(
            10,
            2,
            ControllerState.Playing,
            config,
            new ActorDescriptor("Human", ActorType.Human),
            new ActorDescriptor("AI", ActorType.Ai),
            board.CreateSnapshot(),
            null);

        var viewState = new GameViewState();
        viewState.InitializeFromSnapshot(snapshot);

        Assert.Equal(2, viewState.ActiveSessionId);
        Assert.Equal(10, viewState.LastAppliedSeq);
        Assert.Equal(ControllerState.Playing, viewState.ControllerState);
        Assert.Equal(1, viewState.GetCell(7, 7));
        Assert.Equal(2, viewState.CurrentPlayer);
        Assert.Equal(ActorType.Ai, viewState.CurrentActorType);
        Assert.Equal(1, viewState.OpeningMoveCount);
        Assert.False(viewState.CanUndo(GameMode.HumanVsAi));

        // Events with seq <= LastAppliedSeq or mismatched sessionId must be ignored.
        bool staleSeqApplied = viewState.ApplyEvent(new MoveAppliedEvent(10, 2, 100, 2, new Coord(7, 8), 2, 5));
        bool wrongSessionApplied = viewState.ApplyEvent(new MoveAppliedEvent(11, 1, 101, 2, new Coord(7, 8), 2, 5));

        Assert.False(staleSeqApplied);
        Assert.False(wrongSessionApplied);
        Assert.Equal(0, viewState.GetCell(7, 8));
        Assert.Equal(1, viewState.MoveCount);
    }

    [Fact]
    public void ApplyEvent_TracksFullMatchLifecycleAndUndoPolicy()
    {
        var viewState = new GameViewState();
        Assert.False(viewState.CanReset);
        Assert.False(viewState.CanUndo(GameMode.HumanVsAi));
        Assert.False(viewState.CanResign(GameMode.HumanVsAi));

        var started = new GameStartedEvent(
            seq: 1,
            sessionId: 1,
            timestampMs: 10,
            previousSessionId: 0,
            blackName: "Human",
            whiteName: "AI",
            blackType: ActorType.Human,
            whiteType: ActorType.Ai,
            rule: RuleKind.Freestyle,
            openingMoves: ImmutableArray<Coord>.Empty,
            moveTimeoutMs: null,
            isReset: false);
        Assert.True(viewState.ApplyEvent(started));
        Assert.True(viewState.CanReset);
        Assert.True(viewState.CanResign(GameMode.HumanVsAi));
        Assert.False(viewState.CanResign(GameMode.AiVsAi));
        Assert.False(viewState.CanUndo(GameMode.HumanVsAi));

        // Black plays (7,7) -> now AI turn, 1 undoable move -> CanUndo is true.
        Assert.True(viewState.ApplyEvent(new MoveAppliedEvent(2, 1, 20, 1, new Coord(7, 7), 1, 3)));
        Assert.True(viewState.ApplyEvent(new TurnStartedEvent(3, 1, 21, 2, ActorType.Ai, 1)));
        Assert.True(viewState.CanUndo(GameMode.HumanVsAi));

        // AI plays (7,8) -> now Human turn, 2 undoable moves -> CanUndo is true.
        Assert.True(viewState.ApplyEvent(new MoveAppliedEvent(4, 1, 30, 2, new Coord(7, 8), 2, 4)));
        Assert.True(viewState.ApplyEvent(new TurnStartedEvent(5, 1, 31, 1, ActorType.Human, 2)));
        Assert.True(viewState.CanUndo(GameMode.HumanVsAi));

        // Undo back to empty board.
        var emptyBoard = new Board();
        Assert.True(viewState.ApplyEvent(new UndoPerformedEvent(6, 1, 40, 2, emptyBoard.CreateSnapshot())));
        Assert.Equal(0, viewState.MoveCount);
        Assert.Equal(0, viewState.GetCell(7, 7));
        Assert.Equal(0, viewState.GetCell(7, 8));
        Assert.False(viewState.CanUndo(GameMode.HumanVsAi));

        // Game ends with winning line.
        ImmutableArray<Coord> winLine =
        [
            new Coord(7, 3),
            new Coord(7, 4),
            new Coord(7, 5),
            new Coord(7, 6),
            new Coord(7, 7),
        ];
        Assert.True(viewState.ApplyEvent(new GameEndedEvent(7, 1, 50, 1, EndReason.FiveInARow, winLine, 9, null)));
        Assert.Equal(ControllerState.Finished, viewState.ControllerState);
        Assert.Equal(1, viewState.Winner);
        Assert.Equal(EndReason.FiveInARow, viewState.EndReason);
        Assert.Equal(5, viewState.WinningLine.Length);
        Assert.False(viewState.CanUndo(GameMode.HumanVsAi));
        Assert.False(viewState.CanResign(GameMode.HumanVsAi));
    }

    [Fact]
    public void ApplyEvent_IgnoresOldSessionGameStartedAndHandlesAbort()
    {
        var viewState = new GameViewState();
        Assert.True(viewState.ApplyEvent(new GameStartedEvent(
            5, 2, 10, 1, "B", "W", ActorType.Human, ActorType.Human, RuleKind.Freestyle, ImmutableArray<Coord>.Empty, null, false)));

        Assert.False(viewState.ApplyEvent(new GameStartedEvent(
            6, 2, 11, 1, "B", "W", ActorType.Human, ActorType.Human, RuleKind.Freestyle, ImmutableArray<Coord>.Empty, null, false)));

        Assert.True(viewState.ApplyEvent(new GameAbortedEvent(7, 2, 12, AbortReason.Cancelled, 0)));
        Assert.Equal(ControllerState.Idle, viewState.ControllerState);
        Assert.Contains("Cancelled", viewState.StatusNotice, StringComparison.Ordinal);
    }
}
