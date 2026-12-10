using System.Diagnostics;
using Chess3D.Core.Interfaces;
using Chess3D.Core.Models;

namespace Chess3D.Engine.Stockfish.Services
{
    /// <summary>
    /// Client UCI minimal pour Stockfish.
    /// </summary>
    /// <remarks>
    /// Les commandes sont sérialisées : une seule conversation avec le moteur à la fois, sinon deux
    /// lectures concurrentes de stdout lèveraient « The stream is currently in use ».
    /// Une recherche annulée n'abandonne pas sa lecture : elle envoie « stop » et lit jusqu'au
    /// « bestmove » pour laisser le flux propre à la commande suivante.
    /// </remarks>
    public sealed class StockfishUciClient : IChessEngine, IAsyncDisposable, IDisposable
    {
        private readonly string _enginePath;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly object _writeLock = new();

        private Process? _process;
        private StreamWriter? _input;
        private StreamReader? _output;
        private bool _disposed;

        public StockfishUciClient(string enginePath)
        {
            _enginePath = enginePath;
        }

        public async Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            if (!File.Exists(_enginePath))
                throw new FileNotFoundException("Exécutable Stockfish introuvable.", _enginePath);

            await _gate.WaitAsync(cancellationToken);
            try
            {
                _process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = _enginePath,
                        UseShellExecute = false,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    }
                };

                _process.Start();

                _input = _process.StandardInput;
                _output = _process.StandardOutput;

                Send("uci");
                await WaitForAsync("uciok");

                Send("isready");
                await WaitForAsync("readyok");
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task NewGameAsync(CancellationToken cancellationToken = default)
        {
            // Attend qu'une éventuelle recherche (arrêtée par « stop ») ait rendu la main.
            await _gate.WaitAsync(cancellationToken);
            try
            {
                Send("ucinewgame");
                Send("isready");
                await WaitForAsync("readyok");
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<Move> GetBestMoveAsync(string fen, int level, CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                Send($"position fen {fen}");
                Send($"go movetime {MapLevel(level)}");

                // Annulation : on demande au moteur de conclure, sans abandonner la lecture en cours.
                using var registration = cancellationToken.Register(TrySendStop);

                while (true)
                {
                    var line = await ReadLineAsync();
                    if (!line.StartsWith("bestmove ", StringComparison.OrdinalIgnoreCase))
                        continue;

                    cancellationToken.ThrowIfCancellationRequested();

                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2 || parts[1] == "(none)")
                        throw new InvalidOperationException("Stockfish n'a trouvé aucun coup légal.");

                    return Move.FromUci(parts[1]);
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        private void TrySendStop()
        {
            try { Send("stop"); }
            catch { /* moteur déjà arrêté : la lecture en cours le signalera */ }
        }

        private void Send(string command)
        {
            var input = _input ?? throw new InvalidOperationException("Le moteur n'est pas initialisé.");

            // « stop » peut être envoyé depuis le thread qui annule, pendant une recherche.
            lock (_writeLock)
            {
                input.WriteLine(command);
                input.Flush();
            }
        }

        private async Task<string> ReadLineAsync()
        {
            var output = _output ?? throw new InvalidOperationException("Le moteur n'est pas initialisé.");

            // Pas de jeton d'annulation ici : une lecture abandonnée laisserait le flux inutilisable.
            return await output.ReadLineAsync()
                ?? throw new EndOfStreamException("Stockfish s'est terminé de façon inattendue.");
        }

        private async Task WaitForAsync(string token)
        {
            while (true)
            {
                var line = await ReadLineAsync();
                if (line.Contains(token, StringComparison.OrdinalIgnoreCase))
                    return;
            }
        }

        private static int MapLevel(int level) => level switch
        {
            1 => 75,
            2 => 125,
            3 => 200,
            4 => 350,
            5 => 500,
            6 => 800,
            7 => 1200,
            8 => 1800,
            9 => 2500,
            10 => 3500,
            _ => 500
        };

        /// <summary>
        /// Arrêt synchrone : utilisable à la fermeture de l'application, quand plus aucune
        /// continuation asynchrone n'est garantie de s'exécuter.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;

            var process = _process;
            if (process is null)
                return;

            try
            {
                if (!process.HasExited)
                {
                    try { Send("quit"); }
                    catch { /* flux déjà fermé */ }

                    if (!process.WaitForExit(500))
                        process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                try
                {
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                }
                catch { /* rien de plus à tenter */ }
            }
            finally
            {
                process.Dispose();
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
