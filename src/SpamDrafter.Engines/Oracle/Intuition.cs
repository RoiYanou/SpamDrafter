using System.Security.Cryptography;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Learning;

namespace SpamDrafter.Engines.Oracle;

/// <summary>
/// Intuition du Grand Joueur livrée avec les données (phase 20) : réseau de politique (<c>meta/politique.bin</c>) qui choisit
/// ses coups sans rien chercher. Mesuré le 24/11/2026 : il classe les bons decks presque comme le joueur le plus fort
/// (accord 0,72 contre 0,40 pour l'heuristique) et joue beaucoup plus vite. Le Cuisinier s'en sert pour la
/// <b>confirmation</b> de ses meilleurs candidats. Ce sont des réglages de l'IA (appris), pas des réglages du jeu.
/// </summary>
public sealed record Intuition(string Path, string Sha256)
{
    /// <summary>Nom du joueur pour le catalogue des joueurs (« politique:&lt;fichier&gt; »).</summary>
    public string Player => "politique:" + Path;

    public static string DefaultPath(string knowledgeDir) => System.IO.Path.Combine(knowledgeDir, "meta", "politique.bin");

    /// <summary>
    /// Intuition des données si elle existe et convient à cette version (codages identiques) ; sinon null, avec la raison.
    /// Absente : null sans raison (le Cuisinier confirme alors avec le joueur heuristique, comme avant).
    /// </summary>
    public static (Intuition? Intuition, string? Warning) TryLoad(SimKnowledge kb, string knowledgeDir)
    {
        var path = DefaultPath(knowledgeDir);
        if (!File.Exists(path)) return (null, null);
        try
        {
            PolicyNetwork.Load(path).EncodersFor(kb);   // refuse une intuition apprise sur une autre version
            using var f = File.OpenRead(path);
            return (new Intuition(System.IO.Path.GetFullPath(path), Convert.ToHexStringLower(SHA256.HashData(f))), null);
        }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IOException or ArgumentException)
        {
            return (null, "intuition du Grand Joueur ignorée : " + e.Message);
        }
    }
}
