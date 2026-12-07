using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpamDrafter.Core.Decks;

/// <summary>Decks sauvegardés en JSON, un fichier par deck (D-022). Source unique du Drafter (D-017).</summary>
public sealed class DeckStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _dir;
    public DeckStore(string directory) { _dir = directory; }

    /// <summary>Dossier des decks.</summary>
    public string Directory => _dir;

    private string PathOf(Guid id) => Path.Combine(_dir, id + ".json");

    public void Save(Deck deck)
    {
        System.IO.Directory.CreateDirectory(_dir);
        var tmp = PathOf(deck.Id) + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(deck, Options));
        File.Move(tmp, PathOf(deck.Id), overwrite: true);
    }

    /// <summary>Lit un deck depuis son texte JSON (null si le texte est vide ou « null »).</summary>
    public Deck? Deserialize(string json) => JsonSerializer.Deserialize<Deck>(json, Options);

    public void Delete(Guid id) { if (File.Exists(PathOf(id))) File.Delete(PathOf(id)); }

    // ----- Corbeille : un deck supprimé reste récupérable (sous-dossier « corbeille », jamais lu comme un deck) -----
    public const string TrashFolder = "corbeille";
    public string TrashDirectory => Path.Combine(_dir, TrashFolder);
    private string TrashPathOf(Guid id) => Path.Combine(TrashDirectory, id + ".json");

    /// <summary>Met un deck à la corbeille (le fichier est déplacé ; la date de suppression est celle du fichier).</summary>
    public void Trash(Guid id)
    {
        if (!File.Exists(PathOf(id))) return;
        System.IO.Directory.CreateDirectory(TrashDirectory);
        File.Move(PathOf(id), TrashPathOf(id), overwrite: true);
        File.SetLastWriteTimeUtc(TrashPathOf(id), DateTime.UtcNow);
    }

    /// <summary>Remet un deck de la corbeille parmi les decks. Faux s'il n'y est pas.</summary>
    public bool RestoreFromTrash(Guid id)
    {
        if (!File.Exists(TrashPathOf(id))) return false;
        File.Move(TrashPathOf(id), PathOf(id), overwrite: true);
        return true;
    }

    public void PurgeFromTrash(Guid id) { if (File.Exists(TrashPathOf(id))) File.Delete(TrashPathOf(id)); }

    /// <summary>Decks de la corbeille avec leur date de suppression (UTC), du plus récent au plus ancien.</summary>
    public List<(Deck Deck, DateTime DeletedUtc)> LoadTrash()
    {
        var result = new List<(Deck, DateTime)>();
        if (!System.IO.Directory.Exists(TrashDirectory)) return result;
        foreach (var f in System.IO.Directory.EnumerateFiles(TrashDirectory, "*.json"))
        {
            try
            {
                var d = JsonSerializer.Deserialize<Deck>(File.ReadAllText(f), Options);
                if (d is not null) result.Add((d, File.GetLastWriteTimeUtc(f)));
            }
            catch (Exception e) when (e is JsonException or IOException) { }
        }
        return result.OrderByDescending(x => x.Item2).ToList();
    }

    /// <summary>Supprime pour de bon les decks restés plus longtemps que <paramref name="age"/> à la corbeille ; renvoie leur nombre.</summary>
    public int PurgeOlderThan(TimeSpan age, DateTime nowUtc)
    {
        var n = 0;
        foreach (var (d, when) in LoadTrash()) if (nowUtc - when > age) { PurgeFromTrash(d.Id); n++; }
        return n;
    }

    /// <summary>Charge tous les decks ; un fichier illisible est ignoré et signalé dans <paramref name="errors"/>.</summary>
    public List<Deck> LoadAll(List<string>? errors = null)
    {
        var result = new List<Deck>();
        if (!System.IO.Directory.Exists(_dir)) return result;
        foreach (var f in System.IO.Directory.EnumerateFiles(_dir, "*.json").Order())
        {
            try
            {
                var d = JsonSerializer.Deserialize<Deck>(File.ReadAllText(f), Options);
                if (d is not null) result.Add(d);
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                errors?.Add($"{Path.GetFileName(f)} : {e.Message}");
            }
        }
        return result.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
