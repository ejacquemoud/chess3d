using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Chess3D.App.Wpf.Views.Controls;

/// <summary>
/// Carte joueur flottante affichée au-dessus du plateau 3D :
/// couleur jouée, nom, pièces capturées, avantage matériel et indicateur de trait.
/// </summary>
public partial class PlayerCard : UserControl
{
    public static readonly DependencyProperty PlayerNameProperty =
        DependencyProperty.Register(nameof(PlayerName), typeof(string), typeof(PlayerCard), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty DetailProperty =
        DependencyProperty.Register(nameof(Detail), typeof(string), typeof(PlayerCard), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty CapturedProperty =
        DependencyProperty.Register(nameof(Captured), typeof(string), typeof(PlayerCard), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty AdvantageProperty =
        DependencyProperty.Register(nameof(Advantage), typeof(string), typeof(PlayerCard), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty IsWhiteProperty =
        DependencyProperty.Register(nameof(IsWhite), typeof(bool), typeof(PlayerCard), new PropertyMetadata(true, OnVisualStateChanged));

    public static readonly DependencyProperty IsActiveProperty =
        DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(PlayerCard), new PropertyMetadata(false, OnVisualStateChanged));

    public static readonly DependencyProperty IsThinkingProperty =
        DependencyProperty.Register(nameof(IsThinking), typeof(bool), typeof(PlayerCard), new PropertyMetadata(false, OnVisualStateChanged));

    private readonly Storyboard _pulse;
    private bool _isPulsing;

    public PlayerCard()
    {
        InitializeComponent();
        _pulse = (Storyboard)Resources["PulseStoryboard"];
        Loaded += (_, _) => UpdateVisualState();
    }

    public string PlayerName
    {
        get => (string)GetValue(PlayerNameProperty);
        set => SetValue(PlayerNameProperty, value);
    }

    public string Detail
    {
        get => (string)GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    public string Captured
    {
        get => (string)GetValue(CapturedProperty);
        set => SetValue(CapturedProperty, value);
    }

    public string Advantage
    {
        get => (string)GetValue(AdvantageProperty);
        set => SetValue(AdvantageProperty, value);
    }

    public bool IsWhite
    {
        get => (bool)GetValue(IsWhiteProperty);
        set => SetValue(IsWhiteProperty, value);
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public bool IsThinking
    {
        get => (bool)GetValue(IsThinkingProperty);
        set => SetValue(IsThinkingProperty, value);
    }

    private static void OnVisualStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((PlayerCard)d).UpdateVisualState();

    private void UpdateVisualState()
    {
        var whiteBrush = (Brush)FindResource("WhitePieceBrush");
        var blackBrush = (Brush)FindResource("BlackPieceBrush");
        var accentBrush = (Brush)FindResource("ChessAccentBrush");
        var hudBorderBrush = (Brush)FindResource("HudBorderBrush");

        Avatar.Background = IsWhite ? whiteBrush : blackBrush;
        Avatar.BorderBrush = IsWhite ? Brushes.Transparent : new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
        AvatarGlyph.Foreground = IsWhite ? blackBrush : whiteBrush;

        CardBorder.BorderBrush = IsActive ? accentBrush : hudBorderBrush;

        ThinkingRing.Visibility = IsActive && IsThinking ? Visibility.Visible : Visibility.Collapsed;

        bool showDot = IsActive && !IsThinking;
        TurnDot.Visibility = showDot ? Visibility.Visible : Visibility.Collapsed;

        if (showDot && !_isPulsing)
        {
            _pulse.Begin(this, true);
            _isPulsing = true;
        }
        else if (!showDot && _isPulsing)
        {
            _pulse.Stop(this);
            _isPulsing = false;
        }
    }
}
