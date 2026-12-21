using System.Collections.Immutable;
using Gomoku.Core.Application.Actors;
using Gomoku.Core.Application.Controller;
using Gomoku.Core.Application.Events;
using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Tests.Controller;

public sealed class ControllerContractsTests
{
    [Fact]
    public void MatchConfig_DefaultConstruction_SetsExpectedDefaults()
    {
        var config = new MatchConfig();

        Assert.Equal(RuleKind.Freestyle, config.Rule);
        Assert.False(config.OpeningMoves.IsDefault);
        Assert.Empty(config.OpeningMoves);
        Assert.Null(config.MoveTimeoutMs);
        Assert.Equal(0, config.MaxAiInvalidRetries);
        Assert.Equal(HookErrorPolicy.FailOpen, config.HookErrorPolicy);
        Assert.Equal(2000, config.LoopExitGraceMs);
    }

    [Fact]
    public void MatchConfig_WithExpression_UpdatesAllPropertiesWithoutMutatingOriginal()
    {
        var original = new MatchConfig();
        ImmutableArray<Coord> openingMoves = ImmutableArray.Create(new Coord(7, 7), new Coord(7, 8));

        MatchConfig updated = original with
        {
            Rule = RuleKind.Renju,
            OpeningMoves = openingMoves,
            MoveTimeoutMs = 5000,
            MaxAiInvalidRetries = 2,
            HookErrorPolicy = HookErrorPolicy.FailClosed,
            LoopExitGraceMs = 3500,
        };

        Assert.Equal(RuleKind.Freestyle, original.Rule);
        Assert.Empty(original.OpeningMoves);
        Assert.Null(original.MoveTimeoutMs);
        Assert.Equal(0, original.MaxAiInvalidRetries);
        Assert.Equal(HookErrorPolicy.FailOpen, original.HookErrorPolicy);
        Assert.Equal(2000, original.LoopExitGraceMs);

        Assert.Equal(RuleKind.Renju, updated.Rule);
        Assert.Equal(openingMoves, updated.OpeningMoves);
        Assert.Equal(5000, updated.MoveTimeoutMs);
        Assert.Equal(2, updated.MaxAiInvalidRetries);
        Assert.Equal(HookErrorPolicy.FailClosed, updated.HookErrorPolicy);
        Assert.Equal(3500, updated.LoopExitGraceMs);

        MatchConfig withDefaultOpening = updated with { OpeningMoves = default };
        Assert.False(withDefaultOpening.OpeningMoves.IsDefault);
        Assert.Empty(withDefaultOpening.OpeningMoves);
    }

    [Fact]
    public void MatchConfig_Equality_ComparesOpeningMovesBySequenceValue()
    {
        var first = new MatchConfig
        {
            Rule = RuleKind.Renju,
            OpeningMoves = ImmutableArray.Create(new Coord(7, 7), new Coord(7, 8)),
            MoveTimeoutMs = 5000,
            MaxAiInvalidRetries = 1,
            HookErrorPolicy = HookErrorPolicy.FailClosed,
            LoopExitGraceMs = 3000,
        };

        var second = new MatchConfig
        {
            Rule = RuleKind.Renju,
            OpeningMoves = ImmutableArray.Create(new Coord(7, 7), new Coord(7, 8)),
            MoveTimeoutMs = 5000,
            MaxAiInvalidRetries = 1,
            HookErrorPolicy = HookErrorPolicy.FailClosed,
            LoopExitGraceMs = 3000,
        };

        Assert.True(first.Equals(second));
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.False(first.Equals(null));

        Assert.NotEqual(first, first with { Rule = RuleKind.Standard });
        Assert.NotEqual(first, first with { OpeningMoves = ImmutableArray.Create(new Coord(7, 7)) });
        Assert.NotEqual(first, first with { MoveTimeoutMs = 6000 });
        Assert.NotEqual(first, first with { MaxAiInvalidRetries = 2 });
        Assert.NotEqual(first, first with { HookErrorPolicy = HookErrorPolicy.FailOpen });
        Assert.NotEqual(first, first with { LoopExitGraceMs = 4000 });
    }

    [Fact]
    public void MatchConfig_Validate_ChecksNumericInvariants()
    {
        new MatchConfig { MoveTimeoutMs = 1000, MaxAiInvalidRetries = 0, LoopExitGraceMs = 500 }.Validate();

        var timeoutEx = Assert.Throws<ArgumentOutOfRangeException>(() => new MatchConfig { MoveTimeoutMs = 0 }.Validate());
        Assert.Equal(nameof(MatchConfig.MoveTimeoutMs), timeoutEx.ParamName);

        var retryEx = Assert.Throws<ArgumentOutOfRangeException>(() => new MatchConfig { MaxAiInvalidRetries = -1 }.Validate());
        Assert.Equal(nameof(MatchConfig.MaxAiInvalidRetries), retryEx.ParamName);

        var graceEx = Assert.Throws<ArgumentOutOfRangeException>(() => new MatchConfig { LoopExitGraceMs = 0 }.Validate());
        Assert.Equal(nameof(MatchConfig.LoopExitGraceMs), graceEx.ParamName);
    }

    [Fact]
    public void GameEndInfo_ConstructionNormalizationAndEquality_WorkAsExpected()
    {
        ImmutableArray<Coord> lineA = ImmutableArray.Create(
            new Coord(7, 5),
            new Coord(7, 6),
            new Coord(7, 7),
            new Coord(7, 8),
            new Coord(7, 9));
        ImmutableArray<Coord> lineB = ImmutableArray.Create(
            new Coord(7, 5),
            new Coord(7, 6),
            new Coord(7, 7),
            new Coord(7, 8),
            new Coord(7, 9));

        var winInfo = new GameEndInfo(1, EndReason.FiveInARow, lineA, 9);
        var winInfoDuplicate = new GameEndInfo(1, EndReason.FiveInARow, lineB, 9);

        Assert.Equal(1, winInfo.Winner);
        Assert.Equal(EndReason.FiveInARow, winInfo.Reason);
        Assert.Equal(lineA, winInfo.WinningLine);
        Assert.Equal(9, winInfo.TotalMoves);
        Assert.Null(winInfo.Detail);

        Assert.True(winInfo.Equals(winInfoDuplicate));
        Assert.Equal(winInfo, winInfoDuplicate);
        Assert.Equal(winInfo.GetHashCode(), winInfoDuplicate.GetHashCode());
        Assert.False(winInfo.Equals(null));

        Assert.NotEqual(winInfo, winInfo with { Winner = 2 });
        Assert.NotEqual(winInfo, winInfo with { Reason = EndReason.Resign });
        Assert.NotEqual(winInfo, winInfo with { WinningLine = ImmutableArray<Coord>.Empty });
        Assert.NotEqual(winInfo, winInfo with { TotalMoves = 10 });
        Assert.NotEqual(winInfo, winInfo with { Detail = "exact_five" });

        var fromDefaultLine = new GameEndInfo(0, EndReason.Error, default, 12, "Engine failure");
        Assert.False(fromDefaultLine.WinningLine.IsDefault);
        Assert.Empty(fromDefaultLine.WinningLine);
        Assert.Equal("Engine failure", fromDefaultLine.Detail);

        GameEndInfo normalizedViaWith = winInfo with { WinningLine = default };
        Assert.False(normalizedViaWith.WinningLine.IsDefault);
        Assert.Empty(normalizedViaWith.WinningLine);
    }

    [Fact]
    public void ControllerStateSnapshot_Construction_PreservesAllFields()
    {
        var config = new MatchConfig();
        var board = new BoardSnapshot(
            new byte[BoardSnapshot.CellCount],
            currentPlayer: 1,
            moveCount: 0,
            lastMove: null,
            rule: RuleKind.Freestyle);

        var idleSnapshot = new ControllerStateSnapshot(
            Seq: 0,
            SessionId: 0,
            State: ControllerState.Idle,
            Config: config,
            BlackInfo: null,
            WhiteInfo: null,
            Board: board,
            End: null);

        Assert.Equal(0, idleSnapshot.Seq);
        Assert.Equal(0, idleSnapshot.SessionId);
        Assert.Equal(ControllerState.Idle, idleSnapshot.State);
        Assert.Equal(config, idleSnapshot.Config);
        Assert.Null(idleSnapshot.BlackInfo);
        Assert.Null(idleSnapshot.WhiteInfo);
        Assert.Same(board, idleSnapshot.Board);
        Assert.Null(idleSnapshot.End);

        var black = new ActorDescriptor("Player 1", ActorType.Human);
        var white = new ActorDescriptor("Engine", ActorType.Ai);
        var end = new GameEndInfo(2, EndReason.Resign, ImmutableArray<Coord>.Empty, 14, "Black resigned");

        var finishedSnapshot = new ControllerStateSnapshot(
            Seq: 42,
            SessionId: 3,
            State: ControllerState.Finished,
            Config: config,
            BlackInfo: black,
            WhiteInfo: white,
            Board: board,
            End: end);

        Assert.Equal(42, finishedSnapshot.Seq);
        Assert.Equal(3, finishedSnapshot.SessionId);
        Assert.Equal(ControllerState.Finished, finishedSnapshot.State);
        Assert.Equal(config, finishedSnapshot.Config);
        Assert.Equal(black, finishedSnapshot.BlackInfo);
        Assert.Equal(white, finishedSnapshot.WhiteInfo);
        Assert.Same(board, finishedSnapshot.Board);
        Assert.Equal(end, finishedSnapshot.End);
    }

    [Fact]
    public void MatchSummary_ConstructionNormalizationAndEquality_WorkAsExpected()
    {
        ImmutableArray<Coord> movesA = ImmutableArray.Create(
            new Coord(7, 7),
            new Coord(7, 8),
            new Coord(8, 7));
        ImmutableArray<Coord> movesB = ImmutableArray.Create(
            new Coord(7, 7),
            new Coord(7, 8),
            new Coord(8, 7));

        var summary = new MatchSummary(
            winner: 1,
            reason: EndReason.Timeout,
            detail: "White exceeded move timeout",
            totalMoves: 3,
            moves: movesA,
            blackAverageMoveMs: 12.5,
            blackMaxMoveMs: 18.0,
            whiteAverageMoveMs: 45.25,
            whiteMaxMoveMs: 45.25);

        var duplicate = new MatchSummary(
            winner: 1,
            reason: EndReason.Timeout,
            detail: "White exceeded move timeout",
            totalMoves: 3,
            moves: movesB,
            blackAverageMoveMs: 12.5,
            blackMaxMoveMs: 18.0,
            whiteAverageMoveMs: 45.25,
            whiteMaxMoveMs: 45.25);

        Assert.Equal(1, summary.Winner);
        Assert.Equal(EndReason.Timeout, summary.Reason);
        Assert.Equal("White exceeded move timeout", summary.Detail);
        Assert.Equal(3, summary.TotalMoves);
        Assert.Equal(movesA, summary.Moves);
        Assert.Equal(12.5, summary.BlackAverageMoveMs);
        Assert.Equal(18.0, summary.BlackMaxMoveMs);
        Assert.Equal(45.25, summary.WhiteAverageMoveMs);
        Assert.Equal(45.25, summary.WhiteMaxMoveMs);

        Assert.True(summary.Equals(duplicate));
        Assert.Equal(summary, duplicate);
        Assert.Equal(summary.GetHashCode(), duplicate.GetHashCode());
        Assert.False(summary.Equals(null));

        Assert.NotEqual(summary, summary with { Winner = 2 });
        Assert.NotEqual(summary, summary with { Reason = EndReason.Resign });
        Assert.NotEqual(summary, summary with { Detail = "other" });
        Assert.NotEqual(summary, summary with { TotalMoves = 4 });
        Assert.NotEqual(summary, summary with { Moves = ImmutableArray<Coord>.Empty });
        Assert.NotEqual(summary, summary with { BlackAverageMoveMs = 13.0 });
        Assert.NotEqual(summary, summary with { BlackMaxMoveMs = 19.0 });
        Assert.NotEqual(summary, summary with { WhiteAverageMoveMs = 46.0 });
        Assert.NotEqual(summary, summary with { WhiteMaxMoveMs = 47.0 });

        var fromDefaultMoves = new MatchSummary(0, EndReason.Draw, null, 0, default, 0, 0, 0, 0);
        Assert.False(fromDefaultMoves.Moves.IsDefault);
        Assert.Empty(fromDefaultMoves.Moves);

        MatchSummary normalizedViaWith = summary with { Moves = default };
        Assert.False(normalizedViaWith.Moves.IsDefault);
        Assert.Empty(normalizedViaWith.Moves);
    }
}
