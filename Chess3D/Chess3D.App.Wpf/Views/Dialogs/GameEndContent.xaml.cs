using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Controls;

namespace Chess3D.App.Wpf.Views.Dialogs;

/// <summary>Issue de la partie, du point de vue du joueur humain (ou neutre en mode 2 joueurs).</summary>
public enum GameResultKind
{
    Win,
    Loss,
    Draw
}

/// <summary>
/// Contenu du dialogue de fin de partie : victoire (trophée doré), défaite (drapeau, ton neutre) ou nulle.
/// </summary>
public partial class GameEndContent : UserControl
{
    public GameEndContent(string headline, string message, GameResultKind result)
    {
        InitializeComponent();

        HeadlineText.Text = headline;
        MessageText.Text = message;

        var symbol = result switch
        {
            GameResultKind.Win => SymbolRegular.Trophy24,
            GameResultKind.Loss => SymbolRegular.Flag24,
            _ => SymbolRegular.Handshake24
        };

        ResultIconHost.Content = new SymbolIcon(symbol) { FontSize = 34 };

        if (result == GameResultKind.Loss)
        {
            // Pas de doré « célébration » pour une défaite.
            var neutral = new SolidColorBrush(Color.FromRgb(0x9A, 0x9C, 0xA4));
            ResultBadge.Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
            ResultBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
            ResultIconHost.Foreground = neutral;
        }
    }
}
