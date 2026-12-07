using System.Runtime.InteropServices;
using System.Text;
using SpamDrafter.Core.Settings;

namespace SpamDrafter.App;

/// <summary>
/// Rapport de plantage. Quand l'application se ferme sur une erreur imprévue, un rapport texte est écrit dans le dossier
/// « plantages » à côté des réglages (versions, système, détail de l'erreur ; le nom de l'utilisateur est masqué dans les chemins).
/// Au lancement suivant, la fenêtre <see cref="Views.CrashWindow"/> le montre et propose de le copier pour l'envoyer.
/// Rien n'est envoyé tout seul : le joueur décide.
/// </summary>
public static class CrashReport
{
    private const string Pending = ".txt";
    private const string Seen = ".vu.txt";
    private const int Keep = 10;
    private static int _written;

    /// <summary>Dossier des rapports (variable d'environnement SPAMDRAFTER_CRASH_DIR pour les essais).</summary>
    public static string Folder =>
        Environment.GetEnvironmentVariable("SPAMDRAFTER_CRASH_DIR") is { Length: > 0 } dir ? dir
            : Path.Combine(Path.GetDirectoryName(AppSettings.DefaultPath)!, "plantages");

    /// <summary>À appeler tout au début : toute erreur non rattrapée, sur n'importe quel fil, laisse un rapport.</summary>
    public static void Install()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => TryWrite(e.ExceptionObject as Exception);
        // Une tâche en arrière-plan qui échoue ne ferme pas l'application : pas de rapport de plantage (et pas de fermeture).
        TaskScheduler.UnobservedTaskException += (_, e) => e.SetObserved();
    }

    /// <summary>Écrit le rapport d'un plantage une seule fois (une même erreur peut remonter par deux chemins) ; ne lève jamais d'erreur.</summary>
    public static void TryWrite(Exception? error)
    {
        if (error is null || Interlocked.Exchange(ref _written, 1) == 1) return;
        try { Write(error, Folder, DateTime.Now); } catch { /* un rapport qui échoue ne doit rien empêcher */ }
    }

    /// <summary>
    /// Erreur imprévue dans l'interface, que l'application survit : rapport écrit (déjà marqué vu, puisqu'il est montré tout de suite)
    /// et renvoyé (chemin, texte) ; null s'il n'a pas pu être écrit.
    /// </summary>
    public static (string Path, string Text)? WriteShown(Exception error)
    {
        try
        {
            var path = Write(error, Folder, DateTime.Now, seen: true);
            return (path, File.ReadAllText(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Écrit le rapport dans <paramref name="folder"/> et renvoie son chemin ; ne garde que les 10 derniers rapports.</summary>
    public static string Write(Exception error, string folder, DateTime when, bool seen = false)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"plantage-{when:yyyy-MM-dd_HH-mm-ss}{(seen ? Seen : Pending)}");
        File.WriteAllText(path, Build(error, when), new UTF8Encoding(false));
        foreach (var old in Directory.GetFiles(folder, "plantage-*.txt").OrderByDescending(f => f).Skip(Keep))
            try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return path;
    }

    /// <summary>Texte du rapport : en-tête lisible puis détail technique.</summary>
    public static string Build(Exception error, DateTime when)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Rapport d'erreur de SpamDrafter");
        sb.AppendLine($"Date : {when:dd/MM/yyyy HH:mm:ss}");
        sb.AppendLine($"Version de SpamDrafter : {typeof(CrashReport).Assembly.GetName().Version?.ToString(3) ?? "?"}");
        sb.AppendLine($"Système : {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($".NET : {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"Langue : {System.Globalization.CultureInfo.CurrentUICulture.Name}");
        sb.AppendLine();
        sb.AppendLine("Erreur :");
        sb.AppendLine(error.ToString());
        return Anonymize(sb.ToString());
    }

    /// <summary>Masque le dossier personnel et le nom de l'utilisateur (chemins de fichiers dans le détail de l'erreur).</summary>
    public static string Anonymize(string text)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 3) text = text.Replace(home, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        var user = Environment.UserName;
        if (user.Length >= 3) text = text.Replace(user, "<utilisateur>", StringComparison.OrdinalIgnoreCase);
        return text;
    }

    /// <summary>Dernier rapport pas encore montré (chemin et texte), ou null ; les plus anciens non montrés sont marqués vus.</summary>
    public static (string Path, string Text)? TakePending(string? folder = null)
    {
        folder ??= Folder;
        try
        {
            if (!Directory.Exists(folder)) return null;
            var pending = Directory.GetFiles(folder, "plantage-*" + Pending).Where(f => !f.EndsWith(Seen, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f).ToList();
            if (pending.Count == 0) return null;
            var text = File.ReadAllText(pending[0]);
            string? shown = null;
            foreach (var f in pending)
            {
                var seen = f[..^Pending.Length] + Seen;
                try { File.Move(f, seen, true); if (f == pending[0]) shown = seen; } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            return (shown ?? pending[0], text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
