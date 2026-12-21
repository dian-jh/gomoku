using System.Collections.Immutable;
using Gomoku.Core.Application.Actors;
using Gomoku.Core.Application.Controller;
using Gomoku.Core.Application.Events;
using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;

namespace Gomoku.Web.State;

public enum GameMode
{
    HumanVsHuman,
    HumanVsAi,
    AiVsHuman,
    AiVsAi,
}

public sealed class GameViewState
{
    private readonly byte[] _cells = new byte[BoardSnapshot.CellCount];

    public long ActiveSessionId { get; private set; }

    public long LastAppliedSeq { get; private set; }

    public ControllerState ControllerState { get; private set; } = ControllerState.Idle;

    public int CurrentPlayer { get; private set; } = 1;

    public ActorType? CurrentActorType { get; private set; }

    public int MoveCount { get; private set; }

    public int OpeningMoveCount { get; private set; }

    public Coord? LastMove { get; private set; }

    public ImmutableArray<Coord> WinningLine { get; private set; } = ImmutableArray<Coord>.Empty;

    public string BlackName { get; private set; } = "-";

    public string WhiteName { get; private set; } = "-";

    public ActorType? BlackType { get; private set; }

    public ActorType? WhiteType { get; private set; }

    public RuleKind Rule { get; private set; } = RuleKind.Freestyle;

    public int? Winner { get; private set; }

    public EndReason? EndReason { get; private set; }

    public string? EndDetail { get; private set; }

    public string? StatusNotice { get; private set; }

    public byte GetCell(int row, int col) => _cells[(row * BoardSnapshot.BoardSize) + col];

    public bool CanReset => ControllerState != ControllerState.Idle;

    public bool CanUndo(GameMode mode)
    {
        if (ControllerState != ControllerState.Playing)
        {
            return false;
        }

        (ActorType blackType, ActorType whiteType) = (BlackType, WhiteType) switch
        {
            ({ } b, { } w) => (b, w),
            _ => mode switch
            {
                GameMode.HumanVsHuman => (ActorType.Human, ActorType.Human),
                GameMode.HumanVsAi => (ActorType.Human, ActorType.Ai),
                GameMode.AiVsHuman => (ActorType.Ai, ActorType.Human),
                GameMode.AiVsAi => (ActorType.Ai, ActorType.Ai),
                _ => (ActorType.Ai, ActorType.Ai),
            },
        };

        return UndoPolicy.CanUndo(blackType, whiteType, MoveCount, OpeningMoveCount, CurrentPlayer);
    }

    public bool CanResign(GameMode mode) =>
        ControllerState == ControllerState.Playing && mode != GameMode.AiVsAi;

    public void InitializeFromSnapshot(ControllerStateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        ActiveSessionId = snapshot.SessionId;
        LastAppliedSeq = snapshot.Seq;
        ControllerState = snapshot.State;
        Rule = snapshot.Config.Rule;
        OpeningMoveCount = snapshot.Config.OpeningMoves.Length;

        BlackName = snapshot.BlackInfo?.Name ?? "-";
        WhiteName = snapshot.WhiteInfo?.Name ?? "-";
        BlackType = snapshot.BlackInfo?.Type;
        WhiteType = snapshot.WhiteInfo?.Type;

        CopyBoard(snapshot.Board);

        CurrentActorType = ControllerState == ControllerState.Playing
            ? (CurrentPlayer == 1 ? BlackType : WhiteType)
            : null;

        if (snapshot.End is { } end)
        {
            Winner = end.Winner;
            EndReason = end.Reason;
            WinningLine = end.WinningLine;
            EndDetail = end.Detail;
        }
        else
        {
            ClearEndState();
        }

        StatusNotice = null;
    }

    public bool ApplyEvent(GameEvent gameEvent)
    {
        ArgumentNullException.ThrowIfNull(gameEvent);

        if (gameEvent.Seq <= LastAppliedSeq)
        {
            return false;
        }

        if (gameEvent is GameStartedEvent started)
        {
            if (started.SessionId <= ActiveSessionId)
            {
                return false;
            }

            ActiveSessionId = started.SessionId;
            LastAppliedSeq = started.Seq;
            ControllerState = ControllerState.Playing;
            BlackName = started.BlackName;
            WhiteName = started.WhiteName;
            BlackType = started.BlackType;
            WhiteType = started.WhiteType;
            Rule = started.Rule;
            OpeningMoveCount = started.OpeningMoves.Length;

            Array.Clear(_cells);
            ClearEndState();
            StatusNotice = null;

            Coord? last = null;
            int player = 1;
            for (int i = 0; i < started.OpeningMoves.Length; i++)
            {
                Coord move = started.OpeningMoves[i];
                _cells[(move.Row * BoardSnapshot.BoardSize) + move.Col] = (byte)player;
                last = move;
                player = player == 1 ? 2 : 1;
            }

            MoveCount = started.OpeningMoves.Length;
            LastMove = last;
            CurrentPlayer = player;
            CurrentActorType = CurrentPlayer == 1 ? BlackType : WhiteType;
            return true;
        }

        if (gameEvent.SessionId != ActiveSessionId)
        {
            return false;
        }

        LastAppliedSeq = gameEvent.Seq;

        switch (gameEvent)
        {
            case TurnStartedEvent turnStarted:
                CurrentPlayer = turnStarted.Player;
                CurrentActorType = turnStarted.ActorType;
                MoveCount = turnStarted.MoveCount;
                StatusNotice = null;
                return true;

            case MoveAppliedEvent moveApplied:
                _cells[(moveApplied.Move.Row * BoardSnapshot.BoardSize) + moveApplied.Move.Col] = (byte)moveApplied.Player;
                LastMove = moveApplied.Move;
                MoveCount = moveApplied.MoveCount;
                StatusNotice = null;
                return true;

            case InvalidMoveEvent invalidMove:
                StatusNotice = $"Invalid move ({invalidMove.Move.Row}, {invalidMove.Move.Col}): {invalidMove.Reason}";
                return true;

            case UndoPerformedEvent undoPerformed:
                CopyBoard(undoPerformed.Snapshot);
                WinningLine = ImmutableArray<Coord>.Empty;
                CurrentActorType = CurrentPlayer == 1 ? BlackType : WhiteType;
                StatusNotice = $"Undid {undoPerformed.Steps} move(s).";
                return true;

            case GameEndedEvent ended:
                ControllerState = ControllerState.Finished;
                CurrentActorType = null;
                Winner = ended.Winner;
                EndReason = ended.Reason;
                WinningLine = ended.WinningLine;
                MoveCount = ended.TotalMoves;
                EndDetail = ended.Detail;
                StatusNotice = null;
                return true;

            case GameAbortedEvent aborted:
                ControllerState = ControllerState.Idle;
                CurrentActorType = null;
                StatusNotice = $"Match aborted: {aborted.AbortReason}";
                return true;

            default:
                return false;
        }
    }

    private void CopyBoard(BoardSnapshot board)
    {
        board.Cells.Span.CopyTo(_cells);
        CurrentPlayer = board.CurrentPlayer;
        MoveCount = board.MoveCount;
        LastMove = board.LastMove;
        Rule = board.Rule;
    }

    private void ClearEndState()
    {
        Winner = null;
        EndReason = null;
        EndDetail = null;
        WinningLine = ImmutableArray<Coord>.Empty;
    }
}
