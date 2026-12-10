using Chess3D.Core.Enums;
using Chess3D.Core.Models;
using System.Text;

namespace Chess3D.App.Wpf.Helpers;

/// <summary>
/// Produit la notation algébrique abrégée (SAN) d'un coup, en notation figurine (♘f3, exd5, O-O…).
/// </summary>
public static class SanFormatter
{
    /// <summary>
    /// Notation du coup, sans suffixe d'échec. À appeler AVANT de jouer le coup sur <paramref name="before"/>.
    /// </summary>
    public static string FormatBeforeMove(BoardState before, Move move)
    {
        var piece = before.GetPiece(move.From);
        if (piece is null)
            return move.ToUci();

        if (piece.Type == PieceType.King && Math.Abs(move.To.File - move.From.File) == 2)
            return move.To.File > move.From.File ? "O-O" : "O-O-O";

        bool isCapture = before.GetPiece(move.To) is not null
            || (piece.Type == PieceType.Pawn && move.From.File != move.To.File);

        var sb = new StringBuilder();

        if (piece.Type == PieceType.Pawn)
        {
            if (isCapture)
                sb.Append(FileChar(move.From.File));
        }
        else
        {
            sb.Append(Figurine(piece.Type));
            sb.Append(Disambiguation(before, move, piece));
        }

        if (isCapture)
            sb.Append('x');

        sb.Append(move.To.ToString());

        if (move.Promotion != PieceType.None)
            sb.Append('=').Append(Figurine(move.Promotion));

        return sb.ToString();
    }

    /// <summary>
    /// Pièce capturée par le coup (prise en passant comprise), ou null. À appeler AVANT de jouer le coup.
    /// </summary>
    public static Piece? GetCapturedPiece(BoardState before, Move move)
    {
        var piece = before.GetPiece(move.From);
        if (piece is null)
            return null;

        if (before.GetPiece(move.To) is { } target)
            return target;

        // En passant : le pion change de colonne vers une case vide ; le pion pris est à côté.
        if (piece.Type == PieceType.Pawn && move.From.File != move.To.File)
            return before.GetPiece(new Square(move.To.File, move.From.Rank));

        return null;
    }

    /// <summary>
    /// Suffixe « + » ou « # », à calculer APRÈS que le coup a été joué.
    /// </summary>
    public static string CheckSuffix(BoardState after)
    {
        if (!after.IsKingInCheck(after.SideToMove))
            return string.Empty;

        return after.GenerateLegalMovesForSide(after.SideToMove).Count == 0 ? "#" : "+";
    }

    public static string Figurine(PieceType type) => type switch
    {
        PieceType.King => "♔",
        PieceType.Queen => "♕",
        PieceType.Rook => "♖",
        PieceType.Bishop => "♗",
        PieceType.Knight => "♘",
        _ => string.Empty
    };

    private static string Disambiguation(BoardState before, Move move, Piece piece)
    {
        var rivals = before.GenerateLegalMovesForSide(piece.Color)
            .Where(m => m.To == move.To && m.From != move.From)
            .Where(m => before.GetPiece(m.From) is { } other && other.Type == piece.Type)
            .Select(m => m.From)
            .Distinct()
            .ToList();

        if (rivals.Count == 0)
            return string.Empty;

        if (rivals.All(r => r.File != move.From.File))
            return FileChar(move.From.File).ToString();

        if (rivals.All(r => r.Rank != move.From.Rank))
            return (move.From.Rank + 1).ToString();

        return move.From.ToString();
    }

    private static char FileChar(int file) => (char)('a' + file);
}
