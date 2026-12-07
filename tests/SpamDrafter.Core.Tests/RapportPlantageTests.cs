using SpamDrafter.App;

namespace SpamDrafter.Core.Tests;

/// <summary>Rapport de plantage : écrit, montré une seule fois au lancement suivant, sans le nom de l'utilisateur.</summary>
public class RapportPlantageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spamdrafter-plantage-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private static Exception Raised()
    {
        try { throw new InvalidOperationException("erreur d'essai"); }
        catch (Exception e) { return e; }
    }

    [Fact]
    public void Le_rapport_contient_les_versions_et_l_erreur()
    {
        var text = CrashReport.Build(Raised(), new DateTime(2026, 12, 7, 10, 30, 0));
        Assert.Contains("07/12/2026 10:30:00", text);
        Assert.Contains("Version de SpamDrafter", text);
        Assert.Contains("erreur d'essai", text);
    }

    [Fact]
    public void Le_dossier_personnel_et_le_nom_sont_masques()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var text = CrashReport.Anonymize($"at X in {home}\\Projet\\A.cs:line 3");
        Assert.DoesNotContain(home, text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("%USERPROFILE%", text);
        if (Environment.UserName.Length >= 3) Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Un_rapport_est_montre_une_seule_fois_le_plus_recent_d_abord()
    {
        CrashReport.Write(Raised(), _dir, new DateTime(2026, 12, 7, 9, 0, 0));
        CrashReport.Write(Raised(), _dir, new DateTime(2026, 12, 7, 11, 0, 0));
        var first = CrashReport.TakePending(_dir);
        Assert.NotNull(first);
        Assert.Contains("11:00:00", first.Value.Text);
        Assert.True(File.Exists(first.Value.Path));
        Assert.Null(CrashReport.TakePending(_dir));                       // tous marqués vus : plus rien à montrer
        Assert.Equal(2, Directory.GetFiles(_dir, "*.vu.txt").Length);   // mais gardés sur le disque
    }

    [Fact]
    public void Seuls_les_10_derniers_rapports_sont_gardes()
    {
        for (var i = 0; i < 13; i++) CrashReport.Write(Raised(), _dir, new DateTime(2026, 12, 7, 8, 0, i));
        Assert.Equal(10, Directory.GetFiles(_dir, "plantage-*.txt").Length);
    }

    [Fact]
    public void Un_rapport_deja_montre_n_est_pas_remontre()
    {
        CrashReport.Write(Raised(), _dir, DateTime.Now, seen: true);
        Assert.Null(CrashReport.TakePending(_dir));
    }
}
