using System.Text.Json;
using System.Text.Json.Serialization;
using SpamDrafter.Core.Text;

namespace SpamDrafter.Core.Decks;

/// <summary>
/// Règle d'une collection intelligente : elle se remplit toute seule avec les decks qui respectent TOUTES les conditions données
/// (une condition vide est ignorée).
/// </summary>
public sealed class SmartRule
{
    /// <summary>Tags que le deck doit tous avoir.</summary>
    public List<string> TagsAll { get; set; } = new();
    /// <summary>Le deck doit avoir au moins un de ces tags.</summary>
    public List<string> TagsAny { get; set; } = new();
    /// <summary>Cartes que le deck doit toutes contenir.</summary>
    public List<string> CardIds { get; set; } = new();
    /// <summary>« manual », « generated » ou « challenge » ; vide = toutes les origines.</summary>
    public string Origin { get; set; } = "";
    /// <summary>Version de SPAM de création ; vide = toutes.</summary>
    public string Version { get; set; } = "";
    public bool FavoriteOnly { get; set; }
    /// <summary>La recherche (syntaxe avancée) du deck ; vide = aucune.</summary>
    public string Search { get; set; } = "";
    /// <summary>Seulement les decks qui ne sont dans aucune collection.</summary>
    public bool Unfiled { get; set; }
    public bool Precision { get; set; }
    public bool Crit { get; set; }
    /// <summary>Éléments que le deck doit tous utiliser.</summary>
    public List<string> Elements { get; set; } = new();

    [JsonIgnore]
    private bool HasExtra => Search.Length > 0 || Unfiled || Precision || Crit || Elements.Count > 0;

    /// <summary>
    /// Évalue ce que le Core ne sait pas calculer seul (recherche, éléments utilisés, précision, critiques, « sans collection ») : branché par
    /// l'application, qui connaît les cartes. Sans lui, ces critères sont ignorés.
    /// </summary>
    [JsonIgnore]
    public static Func<SmartRule, Deck, bool>? Extra { get; set; }

    [JsonIgnore]
    public bool IsEmpty => TagsAll.Count == 0 && TagsAny.Count == 0 && CardIds.Count == 0 && Origin.Length == 0 && Version.Length == 0 && !FavoriteOnly && !HasExtra;

    public bool Matches(Deck d)
    {
        if (IsEmpty) return false;
        var tags = d.Tags.Select(TextSearch.Normalize).ToHashSet();
        if (!TagsAll.All(t => tags.Contains(TextSearch.Normalize(t)))) return false;
        if (TagsAny.Count > 0 && !TagsAny.Any(t => tags.Contains(TextSearch.Normalize(t)))) return false;
        if (!CardIds.All(c => d.Slots.Any(s => s.CardId == c))) return false;
        if (FavoriteOnly && !d.Favorite) return false;
        if (Version.Length > 0 && d.GameVersion != Version) return false;
        if (HasExtra && Extra is not null && !Extra(this, d)) return false;
        return Origin switch
        {
            "manual" => d.Origin == DeckOrigin.Manual && d.Challenge is null,
            "generated" => d.Origin == DeckOrigin.Generated,
            "challenge" => d.Challenge is not null,
            _ => true,
        };
    }
}

/// <summary>Une collection de decks du joueur : un deck peut être dans plusieurs collections, sans jamais être copié.</summary>
public sealed class DeckCollection
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string? Emoji { get; set; }
    public string? Color { get; set; }
    public bool Pinned { get; set; }
    /// <summary>Decks rangés à la main (collection normale).</summary>
    public List<Guid> DeckIds { get; set; } = new();
    /// <summary>Non nul : collection intelligente, remplie par la règle.</summary>
    public SmartRule? Rule { get; set; }

    [JsonIgnore] public bool IsSmart => Rule is not null;

    public bool Contains(Deck d) => Rule is { } r ? r.Matches(d) : DeckIds.Contains(d.Id);
}

/// <summary>Données de gestion des decks : collections, couleurs et tags créés sans deck, notes personnelles.</summary>
public sealed class OrganizerData
{
    public List<DeckCollection> Collections { get; set; } = new();
    /// <summary>Couleur « #RRGGBB » d'un tag (clé : nom normalisé du tag).</summary>
    public Dictionary<string, string> TagColors { get; set; } = new();
    /// <summary>Tags créés dans la gestion des tags mais qu'aucun deck ne porte encore.</summary>
    public List<string> ExtraTags { get; set; } = new();
    /// <summary>Note personnelle d'un deck (clé : identifiant du deck).</summary>
    public Dictionary<string, string> Notes { get; set; } = new();
}

/// <summary>
/// Collections, couleurs de tags et notes : un fichier à part (à côté des decks), jamais dans les fichiers de decks. Ainsi renommer ou
/// supprimer une collection ne touche aucun deck. Un fichier absent ou illisible donne des données vides, sans erreur.
/// </summary>
public sealed class DeckOrganizer
{
    public const string FileName = "organizer.sdo";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly string? _path;
    public OrganizerData Data { get; private set; } = new();

    public DeckOrganizer(string? path = null)
    {
        _path = path;
        if (path is not null && File.Exists(path))
        {
            try { Data = JsonSerializer.Deserialize<OrganizerData>(File.ReadAllText(path), Options) ?? new OrganizerData(); }
            catch (Exception e) when (e is JsonException or IOException) { Data = new OrganizerData(); }
        }
    }

    public string? Path => _path;

    public void Save()
    {
        if (_path is null) return;
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Data, Options));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Photo des données (pour annuler et rétablir).</summary>
    public string Snapshot() => JsonSerializer.Serialize(Data, Options);

    public void RestoreSnapshot(string json) => Data = JsonSerializer.Deserialize<OrganizerData>(json, Options) ?? new OrganizerData();

    public DeckCollection? Find(Guid id) => Data.Collections.FirstOrDefault(c => c.Id == id);

    /// <summary>Crée une collection (nom rendu unique : « Ranked », « Ranked (2) »…).</summary>
    public DeckCollection Create(string name, SmartRule? rule = null)
    {
        var c = new DeckCollection { Name = UniqueName(name.Trim().Length > 0 ? name.Trim() : "Nouvelle collection", Guid.Empty), Rule = rule };
        Data.Collections.Add(c);
        return c;
    }

    public string UniqueName(string name, Guid except)
    {
        var taken = Data.Collections.Where(c => c.Id != except).Select(c => TextSearch.Normalize(c.Name)).ToHashSet();
        if (!taken.Contains(TextSearch.Normalize(name))) return name;
        for (var i = 2; ; i++) if (!taken.Contains(TextSearch.Normalize($"{name} ({i})"))) return $"{name} ({i})";
    }

    public void Rename(Guid id, string name)
    {
        if (Find(id) is { } c && name.Trim().Length > 0) c.Name = UniqueName(name.Trim(), id);
    }

    public void Delete(Guid id) => Data.Collections.RemoveAll(c => c.Id == id);

    /// <summary>Range des decks dans une collection normale ; renvoie le nombre de decks réellement ajoutés (un deck déjà présent n'est jamais dupliqué).</summary>
    public int Add(Guid collectionId, IEnumerable<Guid> deckIds)
    {
        if (Find(collectionId) is not { IsSmart: false } c) return 0;
        var added = 0;
        foreach (var id in deckIds.Distinct()) if (!c.DeckIds.Contains(id)) { c.DeckIds.Add(id); added++; }
        return added;
    }

    public int Remove(Guid collectionId, IEnumerable<Guid> deckIds)
    {
        if (Find(collectionId) is not { IsSmart: false } c) return 0;
        var set = deckIds.ToHashSet();
        return c.DeckIds.RemoveAll(set.Contains);
    }

    /// <summary>Retire un deck de toutes les collections (suppression définitive).</summary>
    public void Forget(IEnumerable<Guid> deckIds)
    {
        var set = deckIds.ToHashSet();
        foreach (var c in Data.Collections) c.DeckIds.RemoveAll(set.Contains);
        foreach (var id in set) Data.Notes.Remove(id.ToString());
    }

    /// <summary>Déplace une collection vers une position (ordre choisi à la main).</summary>
    public void Move(Guid id, int newIndex)
    {
        var i = Data.Collections.FindIndex(c => c.Id == id);
        if (i < 0) return;
        var c = Data.Collections[i];
        Data.Collections.RemoveAt(i);
        Data.Collections.Insert(Math.Clamp(newIndex, 0, Data.Collections.Count), c);
    }

    public IEnumerable<DeckCollection> CollectionsOf(Deck d) => Data.Collections.Where(c => c.Contains(d));

    // ----- Notes personnelles -----
    public string NoteOf(Guid deckId) => Data.Notes.TryGetValue(deckId.ToString(), out var n) ? n : "";

    public void SetNote(Guid deckId, string note)
    {
        if (string.IsNullOrWhiteSpace(note)) Data.Notes.Remove(deckId.ToString()); else Data.Notes[deckId.ToString()] = note.Trim();
    }

    // ----- Couleur des tags -----
    public string? TagColor(string tag) => Data.TagColors.TryGetValue(TextSearch.Normalize(tag), out var c) ? c : null;

    public void SetTagColor(string tag, string? color)
    {
        var key = TextSearch.Normalize(tag);
        if (string.IsNullOrEmpty(color)) Data.TagColors.Remove(key); else Data.TagColors[key] = color;
    }

    /// <summary>Ajoute à ce fichier les collections d'un autre (import d'une sauvegarde ou d'une collection partagée) : rien n'est supprimé.</summary>
    public void MergeFrom(OrganizerData other)
    {
        foreach (var oc in other.Collections)
        {
            if (Find(oc.Id) is { } mine)
            {
                if (!mine.IsSmart) foreach (var id in oc.DeckIds) if (!mine.DeckIds.Contains(id)) mine.DeckIds.Add(id);
            }
            else
            {
                oc.Name = UniqueName(oc.Name, oc.Id);
                Data.Collections.Add(oc);
            }
        }
        foreach (var (k, v) in other.TagColors) Data.TagColors.TryAdd(k, v);
        foreach (var t in other.ExtraTags) if (!Data.ExtraTags.Any(x => TextSearch.Normalize(x) == TextSearch.Normalize(t))) Data.ExtraTags.Add(t);
        foreach (var (k, v) in other.Notes) Data.Notes.TryAdd(k, v);
    }
}

/// <summary>Gestion des tags des decks. Chaque opération modifie les decks en mémoire et renvoie ceux qui ont changé (à sauvegarder).</summary>
public static class DeckTags
{
    private static bool Same(string a, string b) => TextSearch.Normalize(a) == TextSearch.Normalize(b);

    /// <summary>Tous les tags connus (portés par un deck ou créés à part), triés, sans doublon (accents et casse ignorés).</summary>
    public static List<string> All(IEnumerable<Deck> decks, OrganizerData data) =>
        decks.SelectMany(d => d.Tags).Concat(data.ExtraTags).Where(t => t.Trim().Length > 0)
            .DistinctBy(TextSearch.Normalize).OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase).ToList();

    public static int Count(IEnumerable<Deck> decks, string tag) => decks.Count(d => d.Tags.Any(t => Same(t, tag)));

    public static string Clean(string tag) => string.Join(" ", tag.Replace("#", " ").Replace(",", " ").Replace(";", " ")
        .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    public static List<Deck> Add(IEnumerable<Deck> decks, string tag)
    {
        tag = Clean(tag);
        var changed = new List<Deck>();
        if (tag.Length == 0) return changed;
        foreach (var d in decks) if (!d.Tags.Any(t => Same(t, tag))) { d.Tags.Add(tag); changed.Add(d); }
        return changed;
    }

    public static List<Deck> Remove(IEnumerable<Deck> decks, string tag)
    {
        var changed = new List<Deck>();
        foreach (var d in decks) if (d.Tags.RemoveAll(t => Same(t, tag)) > 0) changed.Add(d);
        return changed;
    }

    /// <summary>Renomme un tag sur tous les decks ; si le nouveau nom existe déjà, les deux tags sont fusionnés (aucun doublon sur un deck).</summary>
    public static List<Deck> Rename(IEnumerable<Deck> allDecks, OrganizerData data, string oldTag, string newTag)
    {
        newTag = Clean(newTag);
        var changed = new List<Deck>();
        if (newTag.Length == 0) return changed;
        foreach (var d in allDecks)
        {
            if (!d.Tags.Any(t => Same(t, oldTag))) continue;
            d.Tags.RemoveAll(t => Same(t, oldTag));
            if (!d.Tags.Any(t => Same(t, newTag))) d.Tags.Add(newTag);
            changed.Add(d);
        }
        for (var i = 0; i < data.ExtraTags.Count; i++) if (Same(data.ExtraTags[i], oldTag)) data.ExtraTags[i] = newTag;
        var oldKey = TextSearch.Normalize(oldTag); var newKey = TextSearch.Normalize(newTag);
        if (oldKey != newKey && data.TagColors.Remove(oldKey, out var color)) data.TagColors.TryAdd(newKey, color);
        foreach (var c in data.Collections.Where(c => c.Rule is not null))
        {
            for (var i = 0; i < c.Rule!.TagsAll.Count; i++) if (Same(c.Rule.TagsAll[i], oldTag)) c.Rule.TagsAll[i] = newTag;
            for (var i = 0; i < c.Rule.TagsAny.Count; i++) if (Same(c.Rule.TagsAny[i], oldTag)) c.Rule.TagsAny[i] = newTag;
        }
        return changed;
    }

    /// <summary>Supprime un tag partout (decks, tags créés à part, couleur).</summary>
    public static List<Deck> Delete(IEnumerable<Deck> allDecks, OrganizerData data, string tag)
    {
        var changed = Remove(allDecks, tag);
        data.ExtraTags.RemoveAll(t => Same(t, tag));
        data.TagColors.Remove(TextSearch.Normalize(tag));
        foreach (var c in data.Collections.Where(c => c.Rule is not null))
        {
            c.Rule!.TagsAll.RemoveAll(t => Same(t, tag));
            c.Rule.TagsAny.RemoveAll(t => Same(t, tag));
        }
        return changed;
    }

    /// <summary>Crée un tag sans deck (il apparaît dans la gestion des tags). Faux s'il existe déjà.</summary>
    public static bool Create(IEnumerable<Deck> decks, OrganizerData data, string tag)
    {
        tag = Clean(tag);
        if (tag.Length == 0 || All(decks, data).Any(t => Same(t, tag))) return false;
        data.ExtraTags.Add(tag);
        return true;
    }
}

/// <summary>Decks qui se ressemblent : au moins <c>minShared</c> cartes en commun (quels que soient les talents).</summary>
public static class DeckSimilarity
{
    public static int Shared(Deck a, Deck b) => a.Slots.Select(s => s.CardId).Intersect(b.Slots.Select(s => s.CardId)).Count();

    /// <summary>Pour chaque deck ayant des proches : la liste de ses proches. Un deck identique carte pour carte est aussi un proche.</summary>
    public static Dictionary<Guid, List<Deck>> Near(IReadOnlyList<Deck> decks, int minShared = 3)
    {
        var result = new Dictionary<Guid, List<Deck>>();
        for (var i = 0; i < decks.Count; i++)
            for (var j = i + 1; j < decks.Count; j++)
            {
                if (decks[i].Slots.Count < minShared || decks[j].Slots.Count < minShared) continue;
                if (Shared(decks[i], decks[j]) < minShared) continue;
                if (!result.TryGetValue(decks[i].Id, out var a)) result[decks[i].Id] = a = new();
                if (!result.TryGetValue(decks[j].Id, out var b)) result[decks[j].Id] = b = new();
                a.Add(decks[j]); b.Add(decks[i]);
            }
        return result;
    }
}
