using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Chess3D.App.Wpf.ViewModels;

/// <summary>
/// Ligne de l'historique des coups : numéro, coup des Blancs, coup des Noirs.
/// </summary>
public sealed class MoveRow : INotifyPropertyChanged
{
    private string _black = string.Empty;
    private bool _isWhiteLatest;
    private bool _isBlackLatest;

    public MoveRow(int number, string white)
    {
        Number = number;
        White = white;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Number { get; }

    public string NumberText => $"{Number}.";

    public string White { get; }

    public string Black
    {
        get => _black;
        set => SetField(ref _black, value);
    }

    public bool IsWhiteLatest
    {
        get => _isWhiteLatest;
        set => SetField(ref _isWhiteLatest, value);
    }

    public bool IsBlackLatest
    {
        get => _isBlackLatest;
        set => SetField(ref _isBlackLatest, value);
    }

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
