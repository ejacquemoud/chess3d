using Chess3D.App.Wpf.Helpers;
using Chess3D.App.Wpf.Services;
using Chess3D.App.Wpf.ViewModels;
using Chess3D.App.Wpf.Views.Dialogs;
using Chess3D.Core.Enums;
using Chess3D.Core.Interfaces;
using Chess3D.Core.Models;
using Chess3D.Engine.Stockfish.Services;
using Chess3D.Rendering.Wpf.ViewModels;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Wpf.Ui.Controls;

namespace Chess3D.App.Wpf.Views;

public partial class MainWindow : Controls.AppWindow
{
    private static readonly Point3D DefaultCameraTarget = new(0, 0.5, 0);
    private const double DefaultCameraDistance = 15.0;
    private const double DefaultCameraPitch = -35.0;
    private const double WhiteYaw = 180.0;
    private const double BlackYaw = 0.0;
    private const double DefaultCameraFov = 60.0;
    private const double SidePanelWidth = 340.0;

    private static readonly (PieceType Type, int Value)[] PieceValues =
    [
        (PieceType.Queen, 9),
        (PieceType.Rook, 5),
        (PieceType.Bishop, 3),
        (PieceType.Knight, 3),
        (PieceType.Pawn, 1),
    ];

    /// <summary>
    /// Coup préparé avant son animation : notation, pièce prise, et partie à laquelle il appartient.
    /// </summary>
    private sealed record PendingMove(string San, Piece? Captured, int Generation);

    private readonly OrbitCameraController _cameraController;
    private BoardState _boardState;
    private readonly Board3DViewModel _boardViewModel;

    private readonly ObservableCollection<MoveRow> _moveRows = new();
    private readonly List<Piece> _capturedPieces = new();
    private int _plyCount;

    // Incrémenté à chaque nouvelle partie : tout ce qui se termine après coup (animation,
    // réponse de Stockfish, dialogue en file d'attente) vérifie qu'il concerne encore la partie en cours.
    private int _gameGeneration;

    private IChessEngine? _chessEngine;
    private Task? _engineInitTask;
    private IChessEngine? _startingEngine;   // moteur en cours de démarrage (à arrêter si la fenêtre se ferme)
    private bool _isEngineStarting;          // démarrage demandé par le passage en mode Ordinateur
    private CancellationTokenSource? _cpuCts;
    private bool _isCpuThinking;
    private bool _isGameOver;
    private bool _isClosed;

    private bool _playVsCpu = true;
    private int _cpuLevel = 3;
    private PieceColor _humanColor = PieceColor.White;

    private bool _isCpuAvailable = true;
    private bool _isLoading;

    // Un seul ContentDialog à la fois : les suivants attendent leur tour (WPF-UI remplacerait sinon le dialogue affiché).
    private readonly SemaphoreSlim _dialogGate = new(1, 1);
    private int _dialogCount;

    // Vrai jusqu'au premier SyncSettingsPanel : InitializeComponent déclenche déjà des événements (Slider, RadioButton).
    private bool _suppressSettingsEvents = true;

    public MainWindow()
    {
        InitializeComponent();

        _boardState = BoardState.CreateInitial();
        _boardViewModel = new Board3DViewModel(_boardState);

        Viewport.Children.Add(new ModelVisual3D
        {
            Content = _boardViewModel.Scene
        });

        _cameraController = new OrbitCameraController(Viewport, Camera);
        _cameraController.SetView(DefaultCameraTarget, DefaultCameraDistance, WhiteYaw, DefaultCameraPitch, DefaultCameraFov);

        MoveHistoryList.ItemsSource = _moveRows;
        SetSidePanelToggleIcon(SymbolRegular.PanelRightContract24);

        InputBindings.Add(new KeyBinding(new RelayCommand(() => RunSafe(NewGameAsync)), Key.N, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new RelayCommand(ToggleSidePanel), Key.B, ModifierKeys.Control));
        KeyDown += (_, e) =>
        {
            // KeyGesture refuse une lettre sans modificateur : on traite « C » à la main.
            if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.None)
                ResetCamera_Click(this, new RoutedEventArgs());
        };

        Loaded += (_, _) => RunSafe(OnLoadedAsync);
        Closed += (_, _) => OnClosed();

        SyncSettingsPanel();
        RefreshHud();
        RefreshMoveHistoryState();
    }

    private bool IsDialogOpen => _dialogCount > 0;

    // ───────────────────────── Cycle de vie ─────────────────────────

    private async Task OnLoadedAsync()
    {
        if (_playVsCpu && !await TryEnsureEngineAsync())
            return;

        RefreshHud();
        await TryPlayCpuMoveAsync();
    }

    private void OnClosed()
    {
        _isClosed = true;
        _cpuCts?.Cancel();
        _cpuCts?.Dispose();
        _cpuCts = null;

        // Arrêt synchrone : juste après Closed, le dispatcher s'arrête et une continuation
        // asynchrone (envoi de « quit », attente, Kill) risquerait de ne jamais s'exécuter.
        DisposeEngine(_chessEngine);
        DisposeEngine(_startingEngine);
        _chessEngine = null;
        _startingEngine = null;
    }

    private static void DisposeEngine(IChessEngine? engine)
    {
        try { (engine as IDisposable)?.Dispose(); }
        catch { /* moteur déjà mort : rien d'utile à signaler */ }
    }

    /// <summary>
    /// Démarre Stockfish si besoin. Retourne false (et bascule en mode local) si le moteur est indisponible ;
    /// l'utilisateur a alors déjà été prévenu, une seule fois même si plusieurs appels attendaient ce démarrage.
    /// </summary>
    private async Task<bool> TryEnsureEngineAsync()
    {
        // Un seul démarrage à la fois : les appels concurrents attendent la même tâche.
        if (_chessEngine is null)
            await (_engineInitTask ??= InitializeEngineCoreAsync());

        return _chessEngine is not null;
    }

    private async Task InitializeEngineCoreAsync()
    {
        // Garantit que _engineInitTask est affecté avant toute exception ou fin de méthode.
        await Task.Yield();

        try
        {
            string enginePath = Path.Combine(AppContext.BaseDirectory, "engines", "stockfish.exe");
            if (!File.Exists(enginePath))
            {
                _isCpuAvailable = false;
                FallBackToLocalMode();

                await ShowMessageAsync(
                    "Stockfish introuvable",
                    $"Le moteur n'a pas été trouvé :\n{enginePath}\n\nLa partie se joue en mode 2 joueurs locaux.");
                return;
            }

            var engine = new StockfishUciClient(enginePath);
            _startingEngine = engine;
            try
            {
                await engine.InitializeAsync();
                await engine.NewGameAsync();
            }
            catch (Exception ex)
            {
                DisposeEngine(engine);
                if (_isClosed)
                    return;

                // Message affiché ici, et non par chaque appelant : il n'apparaît qu'une fois.
                FallBackToLocalMode();
                await ShowMessageAsync(
                    "Stockfish n'a pas pu démarrer",
                    $"{ex.Message}\n\nLa partie se joue en mode 2 joueurs locaux.");
                return;
            }
            finally
            {
                _startingEngine = null;
            }

            if (_isClosed)
            {
                DisposeEngine(engine);
                return;
            }

            // Le moteur n'est exposé qu'une fois prêt : personne ne peut l'utiliser à moitié initialisé.
            _chessEngine = engine;
        }
        finally
        {
            _engineInitTask = null;
        }
    }

    /// <summary>
    /// Stockfish a échoué en cours de partie : on l'arrête et on propose de le relancer
    /// (la partie reprend à la position actuelle) ou de continuer à deux joueurs.
    /// </summary>
    private async Task HandleEngineFailureAsync(Exception error)
    {
        var deadEngine = _chessEngine;
        _chessEngine = null;
        _isCpuThinking = false;
        DisposeEngine(deadEngine);
        RefreshHud();

        if (_isClosed)
            return;

        var dialog = new ContentDialog(DialogHost)
        {
            Title = "Stockfish s'est arrêté",
            Content = $"{error.Message}\n\nVous pouvez relancer le moteur et reprendre la partie, ou la continuer à deux joueurs.",
            PrimaryButtonText = "Relancer Stockfish",
            CloseButtonText = "Continuer à 2 joueurs",
            DefaultButton = ContentDialogButton.Primary,
            DialogMaxWidth = 460,
        };

        var result = await ShowDialogAsync(dialog);

        if (result == ContentDialogResult.Primary)
        {
            _isEngineStarting = true;
            RefreshHud();

            bool engineReady;
            try
            {
                engineReady = await TryEnsureEngineAsync();
            }
            finally
            {
                _isEngineStarting = false;
                RefreshHud();
            }

            if (engineReady)
            {
                await TryPlayCpuMoveAsync();
                return;
            }
        }

        // Refus, ou relance impossible (déjà signalée) : la position reste jouable à deux.
        if (_chessEngine is null)
            FallBackToLocalMode();
    }

    private void FallBackToLocalMode()
    {
        _playVsCpu = false;
        _isCpuThinking = false;
        SyncSettingsPanel();
        RefreshHud();
    }

    // ───────────────────────── Interaction plateau ─────────────────────────

    private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Un Border arrondi ne découpe pas ses enfants : on découpe le plateau explicitement.
        Root.Clip = new RectangleGeometry(new Rect(e.NewSize), 11, 11);
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Position lue tout de suite : l'argument d'événement n'est plus fiable après un await.
        Point mousePosition = e.GetPosition(Viewport);
        RunSafe(() => HandleBoardClickAsync(mousePosition));
    }

    private async Task HandleBoardClickAsync(Point mousePosition)
    {
        // Pendant une animation, la pièce est encore « sélectionnée » : un clic passerait pour un coup invalide.
        if (IsDialogOpen || _isLoading || _boardViewModel.IsAnimatingMove)
            return;

        if (_isEngineStarting)
        {
            ShowToast("Un instant…", "Stockfish démarre.", ControlAppearance.Secondary, SymbolRegular.Bot24);
            return;
        }

        if (_isGameOver)
        {
            ShowToast("Partie terminée", "Lancez une nouvelle partie pour rejouer.", ControlAppearance.Secondary, SymbolRegular.Info24);
            return;
        }

        if (_isCpuThinking)
        {
            ShowToast("Patience…", "L'ordinateur réfléchit.", ControlAppearance.Secondary, SymbolRegular.Bot24);
            return;
        }

        if (_playVsCpu && _boardState.SideToMove != _humanColor)
        {
            ShowToast("Pas encore", "Ce n'est pas à vous de jouer.", ControlAppearance.Secondary, SymbolRegular.Info24);
            return;
        }

        HitTestResult result = VisualTreeHelper.HitTest(Viewport, mousePosition);
        if (result is not RayHitTestResult rayResult)
            return;

        if (rayResult.ModelHit is GeometryModel3D geometryModel && _boardViewModel.TrySelectPiece(geometryModel))
        {
            RefreshHud();
            return;
        }

        if (!_boardViewModel.TryGetSquareFromHit(rayResult.PointHit, out int file, out int rank))
            return;

        var selected = _boardViewModel.SelectedPiece;
        if (selected is null)
            return;

        var from = new Square(selected.File, selected.Rank);
        var to = new Square(file, rank);

        if (_boardViewModel.RequiresPromotion(file, rank))
        {
            int generation = _gameGeneration;
            PieceType? promotion = await PickPromotionAsync();

            // La partie a pu changer pendant que le dialogue était ouvert.
            if (generation != _gameGeneration || _boardViewModel.SelectedPiece != selected)
                return;

            if (promotion is null)
            {
                ShowToast("Promotion annulée", null, ControlAppearance.Secondary, SymbolRegular.Dismiss24);
                return;
            }

            var promotionPending = PrepareMove(new Move { From = from, To = to, Promotion = promotion.Value });

            bool promoted = _boardViewModel.TryAnimateMoveSelectedPieceTo(
                file, rank, promotion.Value,
                () => RunSafe(() => AfterHumanMoveAsync(promotionPending)));

            if (promoted)
                RefreshHud();   // la pastille ne doit plus demander de choisir une case
            else
                ShowInvalidMove(to);

            return;
        }

        var pending = PrepareMove(new Move { From = from, To = to });

        bool played = _boardViewModel.TryAnimateMoveSelectedPieceTo(
            file, rank,
            () => RunSafe(() => AfterHumanMoveAsync(pending)));

        if (played)
            RefreshHud();
        else
            ShowInvalidMove(to);
    }

    private PendingMove PrepareMove(Move move) => new(
        SanFormatter.FormatBeforeMove(_boardState, move),
        SanFormatter.GetCapturedPiece(_boardState, move),
        _gameGeneration);

    private void ShowInvalidMove(Square target)
        => ShowToast("Coup invalide", $"Impossible de jouer en {target}.", ControlAppearance.Caution, SymbolRegular.Warning24);

    private async Task AfterHumanMoveAsync(PendingMove pending)
    {
        if (pending.Generation != _gameGeneration)
            return;

        if (await CompleteMoveAsync(pending))
            await TryPlayCpuMoveAsync();
    }

    /// <summary>
    /// Enregistre un coup joué, met l'interface à jour et gère la fin de partie.
    /// Retourne false si la partie est terminée (ou a été remplacée).
    /// </summary>
    private async Task<bool> CompleteMoveAsync(PendingMove pending)
    {
        _boardState.RecordCurrentPosition();
        RecordMove(pending);

        if (await ShowGameStateIfNeededAsync())
            return false;

        if (pending.Generation != _gameGeneration)
            return false;

        RefreshHud();

        _ = Dispatcher.BeginInvoke(() =>
        {
            if (!_isGameOver && pending.Generation == _gameGeneration)
                UpdateCameraAfterMove();
        }, DispatcherPriority.Background);

        return true;
    }

    // ───────────────────────── CPU ─────────────────────────

    private async Task TryPlayCpuMoveAsync()
    {
        if (!_playVsCpu || _chessEngine is null)
            return;

        if (_isGameOver || _isCpuThinking || _isLoading)
            return;

        if (_boardState.SideToMove == _humanColor)
            return;

        int generation = _gameGeneration;
        _isCpuThinking = true;
        RefreshHud();

        _cpuCts?.Cancel();
        _cpuCts?.Dispose();
        _cpuCts = new CancellationTokenSource();

        var engine = _chessEngine;
        Move cpuMove;

        try
        {
            cpuMove = await engine.GetBestMoveAsync(_boardState.ToFen(), _cpuLevel, _cpuCts.Token);
        }
        catch (OperationCanceledException)
        {
            // Nouvelle partie ou changement de mode : rien à signaler.
            StopThinkingIfCurrent(generation);
            return;
        }
        catch (Exception ex)
        {
            // Erreur sur un moteur déjà remplacé, ou d'une partie déjà quittée : sans objet.
            if (generation != _gameGeneration || engine != _chessEngine)
            {
                StopThinkingIfCurrent(generation);
                return;
            }

            await HandleEngineFailureAsync(ex);
            return;
        }

        // Nouvelle partie ou changement de mode pendant la réflexion : ce coup est périmé.
        if (generation != _gameGeneration || !_playVsCpu)
        {
            StopThinkingIfCurrent(generation);
            return;
        }

        var pending = PrepareMove(cpuMove);

        if (_boardViewModel.TrySelectPieceAt(cpuMove.From.File, cpuMove.From.Rank))
        {
            bool movePlayed = cpuMove.Promotion != PieceType.None
                ? _boardViewModel.TryAnimateMoveSelectedPieceTo(cpuMove.To.File, cpuMove.To.Rank, cpuMove.Promotion, () => RunSafe(() => AfterCpuMoveAsync(pending)))
                : _boardViewModel.TryAnimateMoveSelectedPieceTo(cpuMove.To.File, cpuMove.To.Rank, () => RunSafe(() => AfterCpuMoveAsync(pending)));

            if (movePlayed)
                return;
        }

        // Repli : coup appliqué sans animation.
        _boardState.MakeMove(cpuMove);
        _boardViewModel.RefreshPiecesFromBoardState();
        await AfterCpuMoveAsync(pending);
    }

    /// <summary>Fin de réflexion, sans toucher à une partie plus récente (qui a peut-être relancé le CPU).</summary>
    private void StopThinkingIfCurrent(int generation)
    {
        if (generation != _gameGeneration)
            return;

        _isCpuThinking = false;
        RefreshHud();
    }

    private async Task AfterCpuMoveAsync(PendingMove pending)
    {
        if (pending.Generation != _gameGeneration)
            return;

        _isCpuThinking = false;
        await CompleteMoveAsync(pending);
    }

    // ───────────────────────── Fin de partie ─────────────────────────

    private async Task<bool> ShowGameStateIfNeededAsync()
    {
        var gameState = _boardState.GetGameEndState();

        string headline;
        string message;
        var resultKind = GameResultKind.Draw;

        switch (gameState)
        {
            case GameEndState.Check:
                {
                    string side = _boardState.SideToMove == PieceColor.White ? "blancs" : "noirs";
                    ShowToast("Échec !", $"Le roi {side} est menacé.", ControlAppearance.Caution, SymbolRegular.Warning24);
                    return false;
                }

            case GameEndState.Checkmate:
                {
                    var winner = Opponent(_boardState.SideToMove);
                    string winnerText = winner == PieceColor.White ? "Blancs" : "Noirs";
                    headline = _playVsCpu
                        ? (winner == _humanColor ? "Victoire !" : "Défaite")
                        : $"Victoire des {winnerText}";
                    message = $"Échec et mat — les {winnerText.ToLowerInvariant()} l'emportent.";
                    // En mode 2 joueurs, l'un des deux gagne : trophée. Contre l'ordinateur, défaite si c'est lui.
                    resultKind = _playVsCpu && winner != _humanColor ? GameResultKind.Loss : GameResultKind.Win;
                    break;
                }

            case GameEndState.Stalemate:
                headline = "Partie nulle";
                message = "Pat : le camp au trait n'a plus aucun coup légal.";
                break;

            case GameEndState.FiftyMoveRule:
                headline = "Partie nulle";
                message = "Règle des 50 coups : ni prise ni mouvement de pion.";
                break;

            case GameEndState.Threefold:
                headline = "Partie nulle";
                message = "Triple répétition de la même position.";
                break;

            default:
                return false;
        }

        _isGameOver = true;
        RefreshHud();

        int generation = _gameGeneration;
        var dialog = new ContentDialog(DialogHost)
        {
            Title = "Fin de partie",
            Content = new GameEndContent(headline, message, resultKind),
            PrimaryButtonText = "Nouvelle partie",
            CloseButtonText = "Voir le plateau",
            DefaultButton = ContentDialogButton.Primary,
            DialogMaxWidth = 440,
        };

        // Si un autre dialogue est ouvert, celui-ci attend son tour ; il est abandonné
        // si une nouvelle partie a été lancée entre-temps.
        var result = await ShowDialogAsync(dialog, () => generation == _gameGeneration);
        if (result == ContentDialogResult.Primary)
            await StartNewGameAsync();

        return true;
    }

    // ───────────────────────── Nouvelle partie ─────────────────────────

    private void SettingsCard_Click(object sender, RoutedEventArgs e)
    {
        // Le bouton WPF-UI ne peut pas porter de handler XAML (voir AppWindow) : on l'écoute via son parent.
        if (e.OriginalSource is FrameworkElement { Tag: "NewGame" })
            RunSafe(NewGameAsync);
    }

    private void NewGame_Click(object sender, RoutedEventArgs e) => RunSafe(NewGameAsync);

    private async Task NewGameAsync()
    {
        if (_isLoading || _isEngineStarting || IsDialogOpen)
            return;

        if (!await ConfirmAbandonAsync())
            return;

        await StartNewGameAsync();
    }

    private async Task StartNewGameAsync()
    {
        if (_isLoading)
            return;

        _isLoading = true;
        Exception? engineFailure = null;

        try
        {
            _gameGeneration++;

            _cpuCts?.Cancel();
            _cpuCts?.Dispose();
            _cpuCts = null;

            _isCpuThinking = false;
            _isGameOver = false;

            _boardState = BoardState.CreateInitial();
            _boardViewModel.ResetBoard(_boardState);

            _moveRows.Clear();
            _capturedPieces.Clear();
            _plyCount = 0;
            RefreshMoveHistoryState();

            ResetCameraForCurrentMode();
            SyncSettingsPanel();
            RefreshHud();

            // Attend la fin de la recherche annulée (le client envoie « stop ») avant « ucinewgame ».
            if (_chessEngine is not null)
                await _chessEngine.NewGameAsync();
        }
        catch (Exception ex) when (_chessEngine is not null && ex is not OperationCanceledException)
        {
            engineFailure = ex;
        }
        finally
        {
            _isLoading = false;
        }

        if (engineFailure is not null)
        {
            // Le plateau est déjà prêt : relancer Stockfish suffira à faire jouer le CPU.
            await HandleEngineFailureAsync(engineFailure);
            return;
        }

        await TryPlayCpuMoveAsync();
    }

    /// <summary>Demande confirmation si une partie est en cours.</summary>
    private async Task<bool> ConfirmAbandonAsync()
    {
        if (_plyCount == 0 || _isGameOver)
            return true;

        var dialog = new ContentDialog(DialogHost)
        {
            Title = "Abandonner la partie en cours ?",
            Content = "La partie actuelle sera perdue.",
            PrimaryButtonText = "Nouvelle partie",
            CloseButtonText = "Annuler",
            DefaultButton = ContentDialogButton.Primary,
            DialogMaxWidth = 420,
        };

        return await ShowDialogAsync(dialog) == ContentDialogResult.Primary;
    }

    // ───────────────────────── Panneau de réglages ─────────────────────────

    private void ModeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!_suppressSettingsEvents)
            RunSafe(ChangeModeAsync);
    }

    private async Task ChangeModeAsync()
    {
        bool wantsCpu = ModeCpuRadio.IsChecked == true;
        if (wantsCpu == _playVsCpu)
            return;

        if (_isLoading || _isEngineStarting || IsDialogOpen || !await ConfirmAbandonAsync())
        {
            SyncSettingsPanel();
            return;
        }

        if (wantsCpu)
        {
            // Le mode ne change qu'une fois le moteur prêt : pendant le démarrage, l'ancienne
            // partie ne doit pas se comporter comme une partie contre l'ordinateur.
            _isEngineStarting = true;
            RefreshHud();

            bool engineReady;
            try
            {
                engineReady = await TryEnsureEngineAsync();
            }
            finally
            {
                _isEngineStarting = false;
            }

            _playVsCpu = engineReady;
            SyncSettingsPanel();
        }
        else
        {
            _playVsCpu = false;
        }

        // L'abandon a été confirmé : nouvelle partie même si le moteur n'a pas pu démarrer (mode local).
        await StartNewGameAsync();
    }

    private void ColorRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!_suppressSettingsEvents)
            RunSafe(ChangeColorAsync);
    }

    private async Task ChangeColorAsync()
    {
        var wanted = ColorWhiteRadio.IsChecked == true ? PieceColor.White : PieceColor.Black;
        if (wanted == _humanColor)
            return;

        if (_isLoading || _isEngineStarting || IsDialogOpen || !_playVsCpu || !await ConfirmAbandonAsync())
        {
            SyncSettingsPanel();
            return;
        }

        _humanColor = wanted;
        await StartNewGameAsync();
    }

    private void LevelSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int level = (int)Math.Round(e.NewValue);

        if (LevelValueText is not null)
            LevelValueText.Text = $"{level} / 10";

        if (_suppressSettingsEvents || level == _cpuLevel)
            return;

        // Le niveau est transmis à Stockfish à chaque coup : inutile de relancer la partie.
        _cpuLevel = level;
        RefreshHud();
    }

    private void SyncSettingsPanel()
    {
        _suppressSettingsEvents = true;
        try
        {
            ModeCpuRadio.IsChecked = _playVsCpu;
            ModeLocalRadio.IsChecked = !_playVsCpu;
            ModeCpuRadio.IsEnabled = _isCpuAvailable;

            ColorWhiteRadio.IsChecked = _humanColor == PieceColor.White;
            ColorBlackRadio.IsChecked = _humanColor == PieceColor.Black;

            LevelSlider.Value = _cpuLevel;
            LevelValueText.Text = $"{_cpuLevel} / 10";

            CpuOptionsPanel.IsEnabled = _playVsCpu && _isCpuAvailable;
            CpuOptionsPanel.Opacity = CpuOptionsPanel.IsEnabled ? 1.0 : 0.45;
        }
        finally
        {
            _suppressSettingsEvents = false;
        }
    }

    private ContentDialogHost DialogHost => (ContentDialogHost)DialogHostContainer.Child;

    private void SetSidePanelToggleIcon(SymbolRegular symbol)
        => SidePanelToggleIconHost.Content = new SymbolIcon(symbol) { FontSize = 17 };

    private void ToggleSidePanel_Click(object sender, RoutedEventArgs e) => ToggleSidePanel();

    private void ToggleSidePanel()
    {
        bool isVisible = SidePanel.Visibility == Visibility.Visible;

        SidePanel.Visibility = isVisible ? Visibility.Collapsed : Visibility.Visible;
        SidePanelColumn.Width = isVisible ? new GridLength(0) : new GridLength(SidePanelWidth);
        SetSidePanelToggleIcon(isVisible ? SymbolRegular.PanelRight24 : SymbolRegular.PanelRightContract24);
    }

    // ───────────────────────── Caméra ─────────────────────────

    private void ResetCamera_Click(object sender, RoutedEventArgs e)
    {
        if (IsDialogOpen)
            return;

        ResetCameraForCurrentMode();
    }

    private void ResetCameraForCurrentMode()
    {
        AnimateCameraToSide(_playVsCpu ? _humanColor : _boardState.SideToMove, true);
    }

    private void UpdateCameraAfterMove()
    {
        if (_playVsCpu)
        {
            if (_boardState.SideToMove == _humanColor)
                AnimateCameraToSide(_humanColor, false);

            return;
        }

        AnimateCameraToSide(_boardState.SideToMove, false);
    }

    private void AnimateCameraToSide(PieceColor side, bool resetView)
    {
        double yaw = side == PieceColor.White ? WhiteYaw : BlackYaw;
        int durationMs = resetView ? 1400 : 1100;

        _cameraController.AnimateToView(DefaultCameraTarget, DefaultCameraDistance, yaw, DefaultCameraPitch, DefaultCameraFov, durationMs);
    }

    // ───────────────────────── Historique ─────────────────────────

    private void RecordMove(PendingMove pending)
    {
        string san = pending.San + SanFormatter.CheckSuffix(_boardState);
        bool isWhiteMove = _plyCount % 2 == 0;

        if (pending.Captured is not null)
            _capturedPieces.Add(pending.Captured);

        foreach (var row in _moveRows)
        {
            row.IsWhiteLatest = false;
            row.IsBlackLatest = false;
        }

        if (isWhiteMove)
        {
            _moveRows.Add(new MoveRow(_plyCount / 2 + 1, san) { IsWhiteLatest = true });
        }
        else if (_moveRows.Count > 0)
        {
            var last = _moveRows[^1];
            last.Black = san;
            last.IsBlackLatest = true;
        }

        _plyCount++;
        RefreshMoveHistoryState();
        MoveHistoryScroll.ScrollToEnd();
    }

    private void RefreshMoveHistoryState()
    {
        EmptyHistoryText.Visibility = _plyCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        MoveCountText.Text = _plyCount == 0 ? string.Empty : $"{_plyCount} demi-coup{(_plyCount > 1 ? "s" : "")}";
    }

    // ───────────────────────── HUD ─────────────────────────

    private void RefreshHud()
    {
        // En bas : le joueur humain (mode CPU) ou les Blancs (mode local).
        var bottomColor = _playVsCpu ? _humanColor : PieceColor.White;
        var topColor = Opponent(bottomColor);

        var (whiteMaterial, blackMaterial) = ComputeMaterial();

        ConfigurePlayerCard(BottomPlayerCard, bottomColor, whiteMaterial, blackMaterial);
        ConfigurePlayerCard(TopPlayerCard, topColor, whiteMaterial, blackMaterial);

        RefreshStatusChip();
    }

    private void ConfigurePlayerCard(Controls.PlayerCard card, PieceColor color, int whiteMaterial, int blackMaterial)
    {
        bool isCpu = _playVsCpu && color != _humanColor;
        string colorName = color == PieceColor.White ? "Blancs" : "Noirs";

        card.IsWhite = color == PieceColor.White;
        card.PlayerName = _playVsCpu ? (isCpu ? "Stockfish" : "Vous") : colorName;
        card.Detail = _playVsCpu ? (isCpu ? $"Niveau {_cpuLevel}" : colorName) : string.Empty;
        card.Captured = CapturedGlyphs(Opponent(color));

        // L'avantage se lit sur le matériel présent : une promotion compte donc aussi.
        int diff = color == PieceColor.White ? whiteMaterial - blackMaterial : blackMaterial - whiteMaterial;
        card.Advantage = diff > 0 ? $"+{diff}" : string.Empty;

        card.IsActive = !_isGameOver && _boardState.SideToMove == color;
        card.IsThinking = isCpu && _isCpuThinking;
    }

    private void RefreshStatusChip()
    {
        string text;
        SymbolRegular icon;

        var selected = _boardViewModel.SelectedPiece;

        if (_isGameOver)
        {
            text = "Partie terminée";
            icon = SymbolRegular.Trophy24;
        }
        else if (_isEngineStarting)
        {
            text = "Démarrage de Stockfish…";
            icon = SymbolRegular.Bot24;
        }
        else if (_isCpuThinking)
        {
            text = "Stockfish réfléchit…";
            icon = SymbolRegular.Bot24;
        }
        else if (_boardViewModel.IsAnimatingMove)
        {
            // La pièce reste « sélectionnée » jusqu'à la fin de l'animation : ne plus demander de case.
            text = "Coup en cours…";
            icon = SymbolRegular.Games24;
        }
        else if (selected is not null)
        {
            string pieceName = ChessDisplayText.ToFrench(selected.PieceType);
            text = $"{pieceName} en {(char)('a' + selected.File)}{selected.Rank + 1} — choisissez une case";
            icon = SymbolRegular.Games24;
        }
        else
        {
            bool isHumanTurn = !_playVsCpu || _boardState.SideToMove == _humanColor;
            string side = _boardState.SideToMove == PieceColor.White ? "Blancs" : "Noirs";
            text = _playVsCpu && isHumanTurn ? "À vous de jouer" : $"Trait aux {side}";
            icon = SymbolRegular.Info24;
        }

        StatusTextBlock.Text = text;
        StatusIconHost.Content = new SymbolIcon(icon) { FontSize = 14 };
    }

    private (int White, int Black) ComputeMaterial()
    {
        int white = 0, black = 0;

        foreach (var (_, piece) in _boardState.GetOccupiedSquares())
        {
            if (piece.Color == PieceColor.White) white += ValueOf(piece.Type);
            else black += ValueOf(piece.Type);
        }

        return (white, black);
    }

    private static int ValueOf(PieceType type) => PieceValues.FirstOrDefault(v => v.Type == type).Value;

    /// <summary>Pièces de <paramref name="capturedColor"/> réellement prises, de la plus forte à la plus faible.</summary>
    private string CapturedGlyphs(PieceColor capturedColor)
        => string.Concat(_capturedPieces
            .Where(p => p.Color == capturedColor)
            .OrderByDescending(p => ValueOf(p.Type))
            .Select(p => PieceGlyph(p.Type, p.Color)));

    private static string PieceGlyph(PieceType type, PieceColor color) => (type, color) switch
    {
        (PieceType.Queen, PieceColor.White) => "♕",
        (PieceType.Rook, PieceColor.White) => "♖",
        (PieceType.Bishop, PieceColor.White) => "♗",
        (PieceType.Knight, PieceColor.White) => "♘",
        (PieceType.Pawn, PieceColor.White) => "♙",
        (PieceType.Queen, _) => "♛",
        (PieceType.Rook, _) => "♜",
        (PieceType.Bishop, _) => "♝",
        (PieceType.Knight, _) => "♞",
        (PieceType.Pawn, _) => "♟",
        _ => string.Empty
    };

    private static PieceColor Opponent(PieceColor color)
        => color == PieceColor.White ? PieceColor.Black : PieceColor.White;

    // ───────────────────────── Dialogues & notifications ─────────────────────────

    private void About_Click(object sender, RoutedEventArgs e)
    {
        if (IsDialogOpen)
            return;

        // Pas de titre : l'en-tête de AboutContent en tient lieu.
        var dialog = new ContentDialog(DialogHost)
        {
            Content = new AboutContent(),
            CloseButtonText = "Fermer",
            // Sinon le focus initial tombe sur le premier lien, qui paraît survolé à l'ouverture.
            DefaultButton = ContentDialogButton.Close,
            DialogMaxWidth = 520,
        };

        RunSafe(() => ShowDialogAsync(dialog));
    }

    private async Task<PieceType?> PickPromotionAsync()
    {
        var picker = new PromotionPicker();
        var dialog = new ContentDialog(DialogHost)
        {
            Title = "Promotion",
            Content = picker,
            CloseButtonText = "Annuler",
            DialogMaxWidth = 520,
        };

        PieceType? chosen = null;
        picker.PieceSelected += (_, piece) =>
        {
            chosen = piece;
            dialog.Hide(ContentDialogResult.Primary);
        };

        await ShowDialogAsync(dialog);
        return chosen;
    }

    private Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog(DialogHost)
        {
            Title = title,
            Content = message,
            CloseButtonText = "OK",
            DialogMaxWidth = 460,
        };

        return ShowDialogAsync(dialog);
    }

    /// <summary>
    /// Affiche un dialogue après la fermeture du précédent.
    /// Retourne null si <paramref name="isStillRelevant"/> indique qu'il n'a plus lieu d'être une fois son tour venu.
    /// </summary>
    private async Task<ContentDialogResult?> ShowDialogAsync(ContentDialog dialog, Func<bool>? isStillRelevant = null)
    {
        _dialogCount++;
        try
        {
            await _dialogGate.WaitAsync();
            try
            {
                if (_isClosed || isStillRelevant?.Invoke() == false)
                    return null;

                return await dialog.ShowAsync();
            }
            finally
            {
                _dialogGate.Release();
            }
        }
        finally
        {
            _dialogCount--;
        }
    }

    private void ShowToast(string title, string? message, ControlAppearance appearance, SymbolRegular icon)
    {
        if (_isClosed)
            return;

        var snackbar = new Snackbar((SnackbarPresenter)SnackbarHost.Child)
        {
            Title = title,
            Content = message,
            Appearance = appearance,
            Icon = new SymbolIcon(icon) { FontSize = 20 },
            Timeout = TimeSpan.FromSeconds(2.5),
            IsCloseButtonEnabled = false,
        };

        snackbar.Show(true);
    }

    /// <summary>
    /// Lance une tâche depuis un gestionnaire d'événement ou un callback d'animation,
    /// sans jamais perdre ni laisser remonter une exception : elle est affichée à l'utilisateur.
    /// </summary>
    private async void RunSafe(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            ShowToast("Erreur inattendue", ex.Message, ControlAppearance.Danger, SymbolRegular.ErrorCircle24);
        }
    }

    /// <summary>Commande minimale pour les raccourcis clavier.</summary>
    private sealed class RelayCommand(Action execute) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => execute();
    }
}
