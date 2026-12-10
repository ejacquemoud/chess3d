using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Chess3D.App.Wpf.Views.Dialogs;

/// <summary>
/// Contenu du dialogue « À propos ».
/// </summary>
public partial class AboutContent : UserControl
{
    public AboutContent()
    {
        InitializeComponent();

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = version is null
            ? "Version inconnue"
            : $"Version {version.Major}.{version.Minor}.{version.Build}.{version.Revision}";

        RuntimeText.Text = $".NET {Environment.Version.Major}";

        AppIconImage.Source = LoadLargestIconFrame();
    }

    private static BitmapFrame? LoadLargestIconFrame()
    {
        // L'icône est embarquée comme ressource WPF (voir le .csproj : surtout pas aussi en Content,
        // sinon l'URI pack désigne le fichier sur disque et GetResourceStream renvoie null).
        var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Chess.ico"));
        if (resource is null)
            return null;

        using var stream = resource.Stream;
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);

        // La plus grande image : WPF la réduit proprement, sans flou d'agrandissement.
        var frame = decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
        frame?.Freeze();
        return frame;
    }

    private void LinkRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string url })
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });

            LinkErrorText.Visibility = Visibility.Collapsed;
        }
        catch (Exception)
        {
            // Pas de navigateur par défaut, association cassée… : on donne le lien autrement.
            bool copied = TryCopyToClipboard(url);
            LinkErrorText.Text = copied
                ? "Impossible d'ouvrir le navigateur. Le lien a été copié dans le presse-papiers."
                : $"Impossible d'ouvrir le navigateur. Lien : {url}";
            LinkErrorText.Visibility = Visibility.Visible;
        }
    }

    private static bool TryCopyToClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (Exception)
        {
            // Presse-papiers verrouillé par une autre application.
            return false;
        }
    }
}
