using SpamDrafter.Core.Overlay;

namespace SpamDrafter.App.Services;

/// <summary>
/// Suit le journal du jeu (<c>Player.log</c>, en lecture seule) pour savoir si un duel est en cours. Ne lit que ce qui a été ajouté depuis
/// la dernière fois ; un journal qui redevient plus court (le jeu a été relancé) repart de zéro. Il ne garde que le pseudo, les étoiles
/// et le rang de l'adversaire : jamais le ticket de connexion ni la liste d'amis qui sont dans le même fichier.
/// </summary>
internal sealed class DuelWatcher(string? path = null)
{
    private readonly string _path = path ?? DefaultPath;
    private DuelLog _log = new();
    private long _position;
    private DateTime _next;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "Ticroco", "Spam", "Player.log");

    /// <summary>Le duel en cours ; null hors duel.</summary>
    public DuelInfo? Current => _log.Current;

    /// <summary>Chargement, plateau ou résumé de la partie.</summary>
    public DuelPhase Phase => _log.Phase;

    /// <summary>Regarde s'il y a du nouveau (au plus deux fois par seconde). Renvoie vrai si un duel commence ou finit.</summary>
    public bool Poll()
    {
        var now = DateTime.UtcNow;
        if (now < _next) return false;
        _next = now + TimeSpan.FromMilliseconds(500);
        var before = (_log.Current, _log.Phase);
        try
        {
            using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length < _position) { _position = 0; _log = new DuelLog(); before = default; }
            if (file.Length == _position) return false;
            file.Position = _position;
            var bytes = new byte[file.Length - _position];
            var read = file.Read(bytes, 0, bytes.Length);
            var end = Array.LastIndexOf(bytes, (byte)'\n', read - 1);
            if (end < 0) return false;   // ligne pas encore finie
            _position += end + 1;
            foreach (var line in System.Text.Encoding.UTF8.GetString(bytes, 0, end).Split('\n')) _log.Feed(line.TrimEnd('\r'));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        return before != (_log.Current, _log.Phase);
    }
}
