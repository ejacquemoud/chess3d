using Chess3D.Core.Enums;
using System.Windows;
using System.Windows.Controls;

namespace Chess3D.App.Wpf.Views.Dialogs;

/// <summary>
/// Contenu du dialogue de promotion : quatre tuiles (Dame, Tour, Fou, Cavalier).
/// </summary>
public partial class PromotionPicker : UserControl
{
    public PromotionPicker()
    {
        InitializeComponent();
    }

    /// <summary>Déclenché lorsqu'une pièce est choisie.</summary>
    public event EventHandler<PieceType>? PieceSelected;

    private void PieceButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag })
            return;

        PieceType? piece = tag switch
        {
            "Queen" => PieceType.Queen,
            "Rook" => PieceType.Rook,
            "Bishop" => PieceType.Bishop,
            "Knight" => PieceType.Knight,
            _ => null
        };

        if (piece.HasValue)
            PieceSelected?.Invoke(this, piece.Value);
    }
}
