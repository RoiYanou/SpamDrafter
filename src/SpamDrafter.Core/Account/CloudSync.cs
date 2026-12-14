using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SpamDrafter.Core.Decks;

namespace SpamDrafter.Core.Account;

/// <summary>Issue d'un passage de synchronisation. <paramref name="Pending"/> : changements reçus, appliqués au prochain démarrage.</summary>
public sealed record SyncResult(AccountCallStatus Status, int Sent = 0, int Pending = 0, int Failed = 0)
{
    public bool Ok => Status == AccountCallStatus.Ok;
}

/// <summary>
/// Sauvegarde en ligne automatique. Chaque fichier est comparé à trois versions : celle du PC, celle du serveur et la
/// dernière que les deux avaient en commun (<c>synchro.json</c>). Ce qui change sur ce PC est envoyé tout de suite ; ce qui
/// vient d'ailleurs est mis de côté et appliqué au démarrage suivant, avant que l'application ne lise quoi que ce soit
/// (<see cref="ApplyPending"/>). Tout fichier remplacé ou retiré est d'abord copié dans <c>avant-synchro</c>.
/// </summary>
public sealed partial class CloudSync(AccountClient client, string root, string decksDirectory)
{
    private static readonly string[] RootFiles =
        ["settings.json", "collection.json", "challenges.json", "daily.json", "daily-history.json", "rng-history.json", "history.json"];
    /// <summary>Réglages propres à ce PC (écran, fenêtre, chemins) : jamais envoyés, toujours conservés.</summary>
    private static readonly string[] LocalSettings =
        ["WindowWidth", "WindowHeight", "WindowX", "WindowY", "Maximized", "FullScreen", "SelectedTab", "PanelLayouts"];
    private const int MaxFileBytes = 2 * 1024 * 1024;

    private const string StateFile = "synchro.json";
    private const string PendingFolder = "synchro-recu";
    private const string PendingIndex = "index.json";
    public const string BackupFolder = "avant-synchro";

    [GeneratedRegex("^decks/(?:(?:corbeille|historique)/)?[0-9a-fA-F-]{36}\\.json$|^decks/organizer\\.sdo$")]
    private static partial Regex DeckPath();

    private readonly SemaphoreSlim _gate = new(1, 1);

    private sealed class State
    {
        public string Account { get; set; } = "";
        public Dictionary<string, string> Files { get; set; } = new();
    }

    /// <param name="Hash">Empreinte reçue ; null : le fichier a été retiré ailleurs.</param>
    /// <param name="Expected">Empreinte attendue sur ce PC au moment d'appliquer ; null : fichier absent.</param>
    private sealed record Pending(string Path, string? Hash, string? Expected, string? Content);

    // ---------- fichiers du PC ----------

    private static string FullPath(string root, string decks, string path) =>
        path.StartsWith("decks/", StringComparison.Ordinal)
            ? Path.Combine(decks, path[6..].Replace('/', Path.DirectorySeparatorChar))
            : Path.Combine(root, path);

    private static bool Accepted(string path) => RootFiles.Contains(path) || DeckPath().IsMatch(path);

    private IEnumerable<string> LocalPaths()
    {
        foreach (var f in RootFiles)
            if (File.Exists(Path.Combine(root, f))) yield return f;
        foreach (var sub in new[] { "", DeckStore.TrashFolder + "/", DeckStore.HistoryFolder + "/" })
        {
            var dir = sub.Length == 0 ? decksDirectory : Path.Combine(decksDirectory, sub.TrimEnd('/'));
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                var path = "decks/" + sub + Path.GetFileName(f);
                if (DeckPath().IsMatch(path)) yield return path;
            }
        }
    }

    private static string Hash(byte[] content) => Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    /// <summary>Contenu envoyé pour un fichier : tel quel, sauf les réglages sans ce qui est propre à ce PC. Null : illisible ou trop gros.</summary>
    private static byte[]? Content(string root, string decks, string path)
    {
        try
        {
            var file = FullPath(root, decks, path);
            if (!File.Exists(file) || new FileInfo(file).Length > MaxFileBytes) return null;
            var bytes = File.ReadAllBytes(file);
            if (path != "settings.json") return bytes;
            if (JsonNode.Parse(bytes) is not JsonObject o) return null;
            foreach (var k in LocalSettings) o.Remove(k);
            (o["Presentation"] as JsonObject)?.Remove("ImagePath");
            return Encoding.UTF8.GetBytes(o.ToJsonString(Indented));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    // ---------- synchronisation ----------

    public async Task<SyncResult> SyncAsync(string token, string accountId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try { return await SyncCoreAsync(token, accountId, ct).ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(AccountCallStatus.Error); }
        finally { _gate.Release(); }
    }

    private async Task<SyncResult> SyncCoreAsync(string token, string accountId, CancellationToken ct)
    {
        var list = await client.ListBackupAsync(token, ct).ConfigureAwait(false);
        if (!list.Ok) return new(list.Status);
        var remote = list.Value!.Where(f => Accepted(f.Path)).ToDictionary(f => f.Path);
        var state = LoadState(root);
        // Autre compte, ou serveur reparti de zéro : on ne déduit aucune suppression de l'ancienne mémoire.
        if (state.Account != accountId || remote.Count == 0) state = new State { Account = accountId };

        var local = new Dictionary<string, (byte[] bytes, string hash)>();
        var unreadable = new HashSet<string>();
        foreach (var p in LocalPaths())
            if (Content(root, decksDirectory, p) is { } b) local[p] = (b, Hash(b));
            else unreadable.Add(p);
        // Plus aucun deck sur ce PC alors qu'il y en avait : dossier perdu plutôt que tout supprimé, on récupère.
        if (!local.Keys.Any(k => DeckPath().IsMatch(k)))
            foreach (var k in state.Files.Keys.Where(k => DeckPath().IsMatch(k)).ToList()) state.Files.Remove(k);

        var pending = new List<Pending>();
        var contents = new List<byte[]>();
        int sent = 0, failed = 0;
        var stop = AccountCallStatus.Ok;

        void Receive(string path, string? hash, string? expected, byte[]? bytes)
        {
            string? name = null;
            if (bytes is not null) { name = contents.Count + ".bin"; contents.Add(bytes); }
            pending.Add(new(path, hash, expected, name));
        }
        void Check(AccountCallStatus s)
        {
            if (s is AccountCallStatus.Ok) return;
            if (s is AccountCallStatus.Unauthorized or AccountCallStatus.Forbidden or AccountCallStatus.Unreachable) stop = s;
            else failed++;   // conflit ou refus : repris au passage suivant
        }
        async Task Send(string path, byte[] bytes, string? replaces)
        {
            var r = await client.PutBackupAsync(token, path, bytes, replaces, ct).ConfigureAwait(false);
            Check(r.Status);
            if (r.Ok) { state.Files[path] = Hash(bytes); sent++; }
        }
        async Task<byte[]?> Fetch(string path)
        {
            var r = await client.GetBackupAsync(token, path, ct).ConfigureAwait(false);
            Check(r.Status);
            return r.Value;
        }

        foreach (var path in local.Keys.Union(remote.Keys).Union(state.Files.Keys).OrderBy(p => p, StringComparer.Ordinal).ToList())
        {
            if (stop != AccountCallStatus.Ok) break;
            if (unreadable.Contains(path)) continue;
            var hasLocal = local.TryGetValue(path, out var l);
            var r = remote.GetValueOrDefault(path);
            var b = state.Files.GetValueOrDefault(path);

            if (!hasLocal && r is null) { state.Files.Remove(path); continue; }
            if (hasLocal && r is not null && l.hash == r.Hash) { state.Files[path] = l.hash; continue; }

            if (r is null)
            {
                // Deck retiré sur un autre PC (et inchangé ici) : retiré ici aussi. Tout le reste est simplement (r)envoyé.
                if (b == l.hash && DeckPath().IsMatch(path) && path != "decks/" + DeckOrganizer.FileName) Receive(path, null, l.hash, null);
                else await Send(path, l.bytes, null).ConfigureAwait(false);
            }
            else if (!hasLocal)
            {
                if (b == r.Hash && DeckPath().IsMatch(path))
                {
                    var d = await client.DeleteBackupAsync(token, path, r.Hash, ct).ConfigureAwait(false);
                    Check(d.Status);
                    if (d.Ok) { state.Files.Remove(path); sent++; }
                }
                else if (await Fetch(path).ConfigureAwait(false) is { } bytes) Receive(path, Hash(bytes), null, bytes);
            }
            else if (b == r.Hash) await Send(path, l.bytes, r.Hash).ConfigureAwait(false);
            else if (await Fetch(path).ConfigureAwait(false) is { } theirs)
            {
                if (b == l.hash) Receive(path, Hash(theirs), l.hash, theirs);
                else if (path == "decks/" + DeckOrganizer.FileName && Merge(l.bytes, theirs) is { } merged)
                {
                    await Send(path, merged, r.Hash).ConfigureAwait(false);
                    Receive(path, Hash(merged), l.hash, merged);
                }
                else if (Mine(path, l.bytes, theirs, r.ModifiedAt, firstTime: b is null)) await Send(path, l.bytes, r.Hash).ConfigureAwait(false);
                else Receive(path, Hash(theirs), l.hash, theirs);
            }
        }

        SaveState(root, state);
        WritePending(pending, contents, accountId);
        return new(stop, sent, pending.Count, failed);
    }

    /// <summary>Les deux versions ont changé : celle de ce PC doit-elle l'emporter ?</summary>
    private bool Mine(string path, byte[] mine, byte[] theirs, DateTimeOffset theirsDate, bool firstTime)
    {
        // Deck : le plus récemment modifié gagne.
        if (Modified(mine) is { } a && Modified(theirs) is { } b) return a > b;
        // Autres fichiers, PC jamais synchronisé : le compte l'emporte (un PC neuf vient de créer ses réglages par défaut).
        if (firstTime) return false;
        return File.GetLastWriteTimeUtc(FullPath(root, decksDirectory, path)) > theirsDate.UtcDateTime;
    }

    private static DateTime? Modified(byte[] json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            return d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("ModifiedUtc", out var v)
                && v.ValueKind == JsonValueKind.String && v.TryGetDateTime(out var date) ? date : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Collections et tags des deux PC réunis.</summary>
    private static byte[]? Merge(byte[] mine, byte[] theirs)
    {
        try
        {
            var o = new DeckOrganizer();
            o.RestoreSnapshot(Encoding.UTF8.GetString(mine));
            var other = new DeckOrganizer();
            other.RestoreSnapshot(Encoding.UTF8.GetString(theirs));
            o.MergeFrom(other.Data);
            return Encoding.UTF8.GetBytes(o.Snapshot());
        }
        catch (JsonException) { return null; }
    }

    // ---------- mémoire et mise de côté ----------

    private static State LoadState(string root)
    {
        try
        {
            var f = Path.Combine(root, StateFile);
            if (File.Exists(f)) return JsonSerializer.Deserialize<State>(File.ReadAllText(f)) ?? new State();
        }
        catch (Exception e) when (e is IOException or JsonException) { }
        return new State();
    }

    private static void SaveState(string root, State state)
    {
        Directory.CreateDirectory(root);
        var f = Path.Combine(root, StateFile);
        File.WriteAllText(f + ".tmp", JsonSerializer.Serialize(state, Indented));
        File.Move(f + ".tmp", f, overwrite: true);
    }

    private void WritePending(List<Pending> pending, List<byte[]> contents, string accountId)
    {
        Forget(root);
        if (pending.Count == 0) return;
        var dir = Path.Combine(root, PendingFolder);
        Directory.CreateDirectory(dir);
        for (var i = 0; i < contents.Count; i++) File.WriteAllBytes(Path.Combine(dir, i + ".bin"), contents[i]);
        // L'index est écrit en dernier : sans lui, rien n'est appliqué.
        File.WriteAllText(Path.Combine(dir, PendingIndex), JsonSerializer.Serialize(pending, Indented));
    }

    /// <summary>Abandonne les changements reçus et pas encore appliqués (déconnexion).</summary>
    public static void Forget(string root)
    {
        try { if (Directory.Exists(Path.Combine(root, PendingFolder))) Directory.Delete(Path.Combine(root, PendingFolder), recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// À appeler au démarrage, avant de lire les réglages et les decks. Un fichier déjà synchronisé puis modifié sur ce PC
    /// depuis la réception est laissé tel quel (le passage suivant tranchera). Renvoie le nombre de fichiers appliqués ; ne lève jamais d'erreur.
    /// </summary>
    public static int ApplyPending(string root, string decksDirectory)
    {
        var dir = Path.Combine(root, PendingFolder);
        var applied = 0;
        try
        {
            var index = Path.Combine(dir, PendingIndex);
            if (!File.Exists(index)) return 0;
            var pending = JsonSerializer.Deserialize<List<Pending>>(File.ReadAllText(index)) ?? [];
            var state = LoadState(root);
            var backup = Path.Combine(root, BackupFolder);
            foreach (var p in pending)
            {
                if (!Accepted(p.Path)) continue;
                try
                {
                    var target = FullPath(root, decksDirectory, p.Path);
                    var current = File.Exists(target) ? Content(root, decksDirectory, p.Path) : null;
                    if (File.Exists(target) && current is null) continue;
                    // Fichier changé depuis sa réception : on le laisse, le passage suivant tranchera. Sauf pour un fichier (hors
                    // decks) jamais synchronisé sur ce PC : le compte l'emporte de toute façon, et l'application a pu réécrire
                    // ses réglages par défaut en se fermant pour redémarrer.
                    var neverSynced = !state.Files.ContainsKey(p.Path) && !DeckPath().IsMatch(p.Path);
                    if (!neverSynced && (current is null ? null : Hash(current)) != p.Expected) continue;
                    if (current is not null)
                    {
                        var copy = FullPath(backup, Path.Combine(backup, "decks"), p.Path);
                        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                        File.Copy(target, copy, overwrite: true);
                    }
                    if (p.Content is null)
                    {
                        if (File.Exists(target)) File.Delete(target);
                        state.Files.Remove(p.Path);
                    }
                    else
                    {
                        var bytes = File.ReadAllBytes(Path.Combine(dir, Path.GetFileName(p.Content)));
                        if (p.Path == "settings.json") bytes = KeepLocal(target, bytes);
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.WriteAllBytes(target + ".tmp", bytes);
                        File.Move(target + ".tmp", target, overwrite: true);
                        state.Files[p.Path] = p.Hash!;
                    }
                    applied++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
            }
            SaveState(root, state);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        Forget(root);
        return applied;
    }

    /// <summary>Les réglages reçus, avec ceux propres à ce PC repris du fichier actuel.</summary>
    private static byte[] KeepLocal(string current, byte[] received)
    {
        if (!File.Exists(current) || JsonNode.Parse(File.ReadAllBytes(current)) is not JsonObject mine
            || JsonNode.Parse(received) is not JsonObject theirs) return received;
        foreach (var k in LocalSettings)
            if (mine.TryGetPropertyValue(k, out var v)) theirs[k] = v?.DeepClone();
        if ((mine["Presentation"] as JsonObject)?["ImagePath"] is { } image && theirs["Presentation"] is JsonObject presentation)
            presentation["ImagePath"] = image.DeepClone();
        return Encoding.UTF8.GetBytes(theirs.ToJsonString(Indented));
    }
}
