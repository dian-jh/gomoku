using System.Collections.Immutable;
using Gomoku.Core.Domain.Primitives;
using Gomoku.Core.Domain.Rules;

namespace Gomoku.Core.Domain.Board;

/// <summary>
/// Thread-safe Gomoku board backed by a private 17x17 sentinel array (<c>-1</c> border sentinel,
/// <c>0</c> empty, <c>1</c> black, <c>2</c> white). Internal storage layout and indices never leak
/// across layers; external reads expose only <c>0..14</c> coordinates and defensive 225-byte snapshots.
/// </summary>
public sealed class Board : IBoard
{
    private const int BoardSize = Coord.StandardBoardSize;
    private const int Stride = BoardSize + 2;
    private const int GridLength = Stride * Stride;
    private const int MaxMoves = BoardSize * BoardSize;

    private const sbyte Sentinel = -1;
    private const sbyte Empty = 0;
    private const sbyte Black = 1;
    private const sbyte White = 2;

    private readonly Lock _syncRoot = new();
    private readonly sbyte[] _grid = new sbyte[GridLength];
    private readonly int[] _history = new int[MaxMoves];
    private readonly Func<RuleKind, IRuleEngine> _ruleEngineFactory;

    private IRuleEngine _ruleEngine;
    private RuleKind _rule;
    private int _moveCount;
    private BoardStatus _status;
    private ImmutableArray<Coord> _winningLine = ImmutableArray<Coord>.Empty;

    /// <summary>
    /// Initializes a new board configured with <paramref name="rule"/>.
    /// </summary>
    public Board(RuleKind rule = RuleKind.Freestyle)
        : this(DefaultRuleEngineFactory, rule)
    {
    }

    internal Board(Func<RuleKind, IRuleEngine> ruleEngineFactory, RuleKind rule = RuleKind.Freestyle)
    {
        ArgumentNullException.ThrowIfNull(ruleEngineFactory);

        _ruleEngineFactory = ruleEngineFactory;
        _ruleEngine = ruleEngineFactory(rule);
        _rule = rule;
        Array.Fill(_grid, Sentinel);
        ClearPlayableInterior();
        _status = BoardStatus.Playing;
    }

    /// <inheritdoc />
    public int MoveCount => Volatile.Read(ref _moveCount);

    /// <inheritdoc />
    public BoardStatus Status
    {
        get
        {
            lock (_syncRoot)
            {
                return _status;
            }
        }
    }

    /// <inheritdoc />
    public RuleKind Rule
    {
        get
        {
            lock (_syncRoot)
            {
                return _rule;
            }
        }
    }

    /// <inheritdoc />
    public int CurrentPlayer => (Volatile.Read(ref _moveCount) & 1) == 0 ? Black : White;

    /// <inheritdoc />
    public Coord? LastMove
    {
        get
        {
            lock (_syncRoot)
            {
                return _moveCount == 0 ? null : ToCoord(_history[_moveCount - 1]);
            }
        }
    }

    /// <inheritdoc />
    public bool CanPlaceMove(Coord coord)
    {
        lock (_syncRoot)
        {
            return _status == BoardStatus.Playing
                && coord.IsInBounds(BoardSize)
                && _grid[ToInternalIndex(coord)] == Empty;
        }
    }

    /// <inheritdoc />
    public MoveResult PlaceMove(Coord coord)
    {
        lock (_syncRoot)
        {
            if (_status != BoardStatus.Playing || !coord.IsInBounds(BoardSize))
            {
                return MoveResult.Invalid;
            }

            int index = ToInternalIndex(coord);
            if (_grid[index] != Empty)
            {
                return MoveResult.Invalid;
            }

            sbyte player = (_moveCount & 1) == 0 ? Black : White;
            _grid[index] = player;
            _history[_moveCount] = index;

            int nextMoveCount = _moveCount + 1;
            Volatile.Write(ref _moveCount, nextMoveCount);

            RuleEvalResult eval = _ruleEngine.Evaluate(_grid, index, player, nextMoveCount);
            switch (eval.Result)
            {
                case MoveResult.BlackWin:
                    _status = BoardStatus.BlackWin;
                    _winningLine = eval.WinningLine;
                    break;
                case MoveResult.WhiteWin:
                    _status = BoardStatus.WhiteWin;
                    _winningLine = eval.WinningLine;
                    break;
                case MoveResult.Draw:
                    _status = BoardStatus.Draw;
                    _winningLine = ImmutableArray<Coord>.Empty;
                    break;
                case MoveResult.Forbidden:
                    _status = BoardStatus.WhiteWin;
                    _winningLine = ImmutableArray<Coord>.Empty;
                    break;
                case MoveResult.Continue:
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected rule evaluation result: {eval.Result}.");
            }

            return eval.Result;
        }
    }

    /// <inheritdoc />
    public bool Undo()
    {
        lock (_syncRoot)
        {
            if (_status != BoardStatus.Playing || _moveCount == 0)
            {
                return false;
            }

            int nextMoveCount = _moveCount - 1;
            int lastIndex = _history[nextMoveCount];
            _grid[lastIndex] = Empty;
            Volatile.Write(ref _moveCount, nextMoveCount);
            return true;
        }
    }

    /// <inheritdoc />
    public void Reset(RuleKind rule = RuleKind.Freestyle)
    {
        lock (_syncRoot)
        {
            IRuleEngine nextEngine = _ruleEngineFactory(rule);
            _rule = rule;
            _ruleEngine = nextEngine;
            ClearPlayableInterior();
            Volatile.Write(ref _moveCount, 0);
            _status = BoardStatus.Playing;
            _winningLine = ImmutableArray<Coord>.Empty;
        }
    }

    /// <inheritdoc />
    public byte GetCell(int row, int col)
    {
        if ((uint)row >= BoardSize)
        {
            throw new ArgumentOutOfRangeException(nameof(row));
        }

        if ((uint)col >= BoardSize)
        {
            throw new ArgumentOutOfRangeException(nameof(col));
        }

        lock (_syncRoot)
        {
            return (byte)_grid[((row + 1) * Stride) + (col + 1)];
        }
    }

    /// <inheritdoc />
    public ImmutableArray<Coord> GetMoveHistory()
    {
        lock (_syncRoot)
        {
            if (_moveCount == 0)
            {
                return ImmutableArray<Coord>.Empty;
            }

            ImmutableArray<Coord>.Builder builder = ImmutableArray.CreateBuilder<Coord>(_moveCount);
            for (int i = 0; i < _moveCount; i++)
            {
                builder.Add(ToCoord(_history[i]));
            }

            return builder.MoveToImmutable();
        }
    }

    /// <inheritdoc />
    public ImmutableArray<Coord> GetWinningLine()
    {
        lock (_syncRoot)
        {
            return _winningLine;
        }
    }

    /// <inheritdoc />
    public BoardSnapshot CreateSnapshot()
    {
        lock (_syncRoot)
        {
            var cells = new byte[MaxMoves];
            for (int row = 0; row < BoardSize; row++)
            {
                int srcRowOffset = ((row + 1) * Stride) + 1;
                int dstRowOffset = row * BoardSize;
                for (int col = 0; col < BoardSize; col++)
                {
                    cells[dstRowOffset + col] = (byte)_grid[srcRowOffset + col];
                }
            }

            int currentPlayer = (_moveCount & 1) == 0 ? Black : White;
            Coord? lastMove = _moveCount == 0 ? null : ToCoord(_history[_moveCount - 1]);
            return BoardSnapshot.CreateOwned(cells, currentPlayer, _moveCount, lastMove, _rule);
        }
    }

    private static IRuleEngine DefaultRuleEngineFactory(RuleKind rule) =>
        rule switch
        {
            RuleKind.Freestyle => FreestyleRuleEngine.Instance,
            _ => throw new NotSupportedException($"Rule '{rule}' is not supported yet."),
        };

    private static int ToInternalIndex(Coord coord) =>
        ((coord.Row + 1) * Stride) + (coord.Col + 1);

    private static Coord ToCoord(int internalIndex) =>
        new((internalIndex / Stride) - 1, (internalIndex % Stride) - 1);

    private void ClearPlayableInterior()
    {
        for (int row = 0; row < BoardSize; row++)
        {
            Array.Clear(_grid, ((row + 1) * Stride) + 1, BoardSize);
        }
    }
}
