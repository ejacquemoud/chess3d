using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Appearance;

namespace Chess3D.App.Wpf
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Filet de sécurité : une exception oubliée dans un gestionnaire d'événement ne doit pas
            // fermer l'application en pleine partie. Les cas connus sont gérés plus finement dans les vues.
            DispatcherUnhandledException += OnDispatcherUnhandledException;

            // Accent doré de Chess 3D à la place de l'accent système Windows.
            // Les quatre nuances sont fixées explicitement : en thème sombre, WPF-UI dérive
            // sinon des variantes très claires (crème) qui délavent les boutons principaux.
            var accent = (Color)Resources["ChessAccentColor"];
            ApplicationAccentColorManager.Apply(
                accent,
                Color.FromRgb(0xD1, 0xB2, 0x5C),
                Color.FromRgb(0xD9, 0xBC, 0x6C),
                Color.FromRgb(0xE1, 0xC7, 0x7E));
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;

            MessageBox.Show(
                MainWindow,
                $"Une erreur inattendue s'est produite :\n\n{e.Exception.Message}",
                "Chess 3D",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}
