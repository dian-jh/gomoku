using Gomoku.Core.Application.Actors;
using Gomoku.Core.Application.Controller;
using Gomoku.Core.Application.Events;
using Gomoku.Core.Domain.Board;
using Gomoku.Core.Domain.Primitives;
using Gomoku.Web.State;
using Microsoft.AspNetCore.Components;

namespace Gomoku.Web.Components.Pages;

public sealed partial class Home : ComponentBase, IAsyncDisposable
{
    private const int BoardSize = BoardSnapshot.BoardSize;
    private const int CellUnit = 40;
    private const int Margin = 40;
    private const int GridEnd = Margin + ((BoardSize - 1) * CellUnit);

    private static readonly (int Row, int Col)[] StarPoints =
    [
        (3, 3),
        (3, 11),
        (7, 7),
        (11, 3),
        (11, 11),
    ];

    private readonly GameViewState _viewState = new();
    private readonly Lock _eventLock = new();
    private readonly Queue<GameEvent> _pendingEvents = new();
    private readonly List<IAsyncDisposable> _ownedActors = [];

    private IGameController? _controller;
    private IDisposable? _subscription;
    private IHumanActor? _blackHuman;
    private IHumanActor? _whiteHuman;
    private GameMode _selectedMode = GameMode.HumanVsAi;
    private GameMode _activeMode = GameMode.HumanVsAi;
    private bool _snapshotInitialized;
    private bool _dispatchScheduled;
    private bool _isBusy;
    private int _disposed;

    [Inject]
    public Func<IGameController> ControllerFactory { get; set; } = default!;

    [Inject]
    public Func<ISearchEngine> SearchEngineFactory { get; set; } = default!;

    protected override void OnInitialized()
    {
        _controller = ControllerFactory();
        _subscription = _controller.Subscribe(OnGameEvent);

        ControllerStateSnapshot snapshot = _controller.GetStateSnapshot();
        lock (_eventLock)
        {
            _viewState.InitializeFromSnapshot(snapshot);
            while (_pendingEvents.TryDequeue(out GameEvent? buffered))
            {
                _viewState.ApplyEvent(buffered);
            }

            _snapshotInitialized = true;
        }
    }

    private static int ToPx(int index) => Margin + (index * CellUnit);

    private string GetHitTargetClass(int row, int col)
    {
        if (_viewState.ControllerState != ControllerState.Playing
            || _viewState.CurrentActorType != ActorType.Human
            || _viewState.GetCell(row, col) != 0)
        {
            return "hit-disabled";
        }

        return "hit-playable";
    }

    private void OnCellClicked(int row, int col)
    {
        if (_viewState.ControllerState != ControllerState.Playing)
        {
            return;
        }

        IHumanActor? targetActor = (_blackHuman, _whiteHuman) switch
        {
            (not null, not null) => _viewState.CurrentPlayer == 1 ? _blackHuman : _whiteHuman,
            (not null, null) => _blackHuman,
            (null, not null) => _whiteHuman,
            _ => null,
        };

        targetActor?.TrySubmitMove(new Coord(row, col));
    }

    private async Task StartNewGameAsync()
    {
        if (_controller is null || _isBusy || IsDisposed)
        {
            return;
        }

        _isBusy = true;
        List<IAsyncDisposable> previousActors = [.. _ownedActors];
        IHumanActor? previousBlackHuman = _blackHuman;
        IHumanActor? previousWhiteHuman = _whiteHuman;
        GameMode previousActiveMode = _activeMode;
        _ownedActors.Clear();

        List<IAsyncDisposable> newOwnedActors = [];
        try
        {
            (IActor black, IActor white, IHumanActor? blackHuman, IHumanActor? whiteHuman) =
                CreateActorsForMode(_selectedMode, newOwnedActors);

            _blackHuman = blackHuman;
            _whiteHuman = whiteHuman;
            _activeMode = _selectedMode;
            _ownedActors.AddRange(newOwnedActors);

            await _controller.StartNewGameAsync(black, white, new MatchConfig());
        }
        catch (Exception)
        {
            foreach (IAsyncDisposable actor in newOwnedActors)
            {
                await actor.DisposeAsync();
            }

            _ownedActors.Clear();
            _ownedActors.AddRange(previousActors);
            _blackHuman = previousBlackHuman;
            _whiteHuman = previousWhiteHuman;
            _activeMode = previousActiveMode;
            previousActors.Clear();
            throw;
        }
        finally
        {
            foreach (IAsyncDisposable previous in previousActors)
            {
                await previous.DisposeAsync();
            }

            _isBusy = false;
        }
    }

    private async Task ResetAsync()
    {
        if (_controller is null || _isBusy || !_viewState.CanReset || IsDisposed)
        {
            return;
        }

        _isBusy = true;
        try
        {
            await _controller.ResetAsync();
        }
        finally
        {
            _isBusy = false;
        }
    }

    private async Task UndoAsync()
    {
        if (_controller is null || _isBusy || !_viewState.CanUndo(_activeMode) || IsDisposed)
        {
            return;
        }

        _isBusy = true;
        try
        {
            await _controller.UndoAsync();
        }
        finally
        {
            _isBusy = false;
        }
    }

    private async Task ResignAsync()
    {
        if (_controller is null || _isBusy || !_viewState.CanResign(_activeMode) || IsDisposed)
        {
            return;
        }

        int resigningPlayer = _activeMode switch
        {
            GameMode.HumanVsHuman => _viewState.CurrentPlayer,
            GameMode.HumanVsAi => 1,
            GameMode.AiVsHuman => 2,
            _ => 0,
        };

        if (resigningPlayer == 0)
        {
            return;
        }

        _isBusy = true;
        try
        {
            await _controller.ResignAsync(resigningPlayer);
        }
        finally
        {
            _isBusy = false;
        }
    }

    private (IActor Black, IActor White, IHumanActor? BlackHuman, IHumanActor? WhiteHuman) CreateActorsForMode(
        GameMode mode,
        List<IAsyncDisposable> ownedActors)
    {
        switch (mode)
        {
            case GameMode.HumanVsHuman:
                {
                    HumanActor black = new("Human (Black)");
                    HumanActor white = new("Human (White)");
                    return (black, white, black, white);
                }

            case GameMode.HumanVsAi:
                {
                    HumanActor black = new("Human");
                    AIActor white = new(SearchEngineFactory(), "AI", ownsEngine: true);
                    ownedActors.Add(white);
                    return (black, white, black, null);
                }

            case GameMode.AiVsHuman:
                {
                    AIActor black = new(SearchEngineFactory(), "AI", ownsEngine: true);
                    ownedActors.Add(black);
                    HumanActor white = new("Human");
                    return (black, white, null, white);
                }

            case GameMode.AiVsAi:
                {
                    AIActor black = new(SearchEngineFactory(), "AI (Black)", ownsEngine: true);
                    ownedActors.Add(black);
                    AIActor white = new(SearchEngineFactory(), "AI (White)", ownsEngine: true);
                    ownedActors.Add(white);
                    return (black, white, null, null);
                }

            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported game mode.");
        }
    }

    private void OnGameEvent(GameEvent gameEvent)
    {
        if (IsDisposed)
        {
            return;
        }

        bool shouldDispatch = false;
        lock (_eventLock)
        {
            _pendingEvents.Enqueue(gameEvent);
            if (_snapshotInitialized && !_dispatchScheduled)
            {
                _dispatchScheduled = true;
                shouldDispatch = true;
            }
        }

        if (shouldDispatch)
        {
            _ = DispatchEventsAsync();
        }
    }

    private async Task DispatchEventsAsync()
    {
        try
        {
            while (!IsDisposed)
            {
                await InvokeAsync(() =>
                {
                    if (IsDisposed)
                    {
                        return;
                    }

                    bool changed = false;
                    lock (_eventLock)
                    {
                        while (_pendingEvents.TryDequeue(out GameEvent? gameEvent))
                        {
                            changed |= _viewState.ApplyEvent(gameEvent);
                        }
                    }

                    if (changed && !IsDisposed)
                    {
                        StateHasChanged();
                    }
                });

                lock (_eventLock)
                {
                    if (_pendingEvents.Count == 0 || IsDisposed)
                    {
                        _dispatchScheduled = false;
                        return;
                    }
                }
            }
        }
        catch (ObjectDisposedException)
        {
            // Circuit already disposed.
        }
        catch (TaskCanceledException)
        {
            // Circuit disconnected during render dispatch.
        }
        finally
        {
            lock (_eventLock)
            {
                _dispatchScheduled = false;
            }
        }
    }

    private string FormatCurrentTurn()
    {
        if (_viewState.ControllerState != ControllerState.Playing)
        {
            return "-";
        }

        string playerText = _viewState.CurrentPlayer == 1 ? "Black" : "White";
        return _viewState.CurrentActorType == ActorType.Ai
            ? $"{playerText} (AI thinking...)"
            : playerText;
    }

    private string FormatOutcome() =>
        _viewState.Winner switch
        {
            1 => "Black Wins",
            2 => "White Wins",
            0 => "Draw",
            _ => "Finished",
        };

    private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _subscription?.Dispose();
        _subscription = null;

        if (_controller is not null)
        {
            await _controller.DisposeAsync();
            _controller = null;
        }

        foreach (IAsyncDisposable actor in _ownedActors)
        {
            await actor.DisposeAsync();
        }

        _ownedActors.Clear();
    }
}
