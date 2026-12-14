using System.Collections.ObjectModel;
using SpamDrafter.Core.Decks;

namespace SpamDrafter.App.ViewModels;

/// <summary>Liste des decks sauvegardés, partagée par le Deck builder et le Drafter (source unique, D-017).</summary>
public sealed class DeckLibrary
{
    private readonly DeckStore _store;

    /// <summary>Durée pendant laquelle un deck supprimé reste récupérable.</summary>
    public static readonly TimeSpan TrashKeepTime = TimeSpan.FromDays(30);

    public DeckLibrary(DeckStore store)
    {
        _store = store;
        Organizer = new DeckOrganizer(Path.Combine(store.Directory, DeckOrganizer.FileName));
        store.PurgeOlderThan(TrashKeepTime, DateTime.UtcNow);
        Reload();
    }

    public ObservableCollection<Deck> Decks { get; } = new();
    /// <summary>Decks supprimés et encore récupérables, du plus récent au plus ancien.</summary>
    public ObservableCollection<Deck> Trashed { get; } = new();
    private readonly Dictionary<Guid, DateTime> _deletedAt = new();
    /// <summary>Date (UTC) de mise à la corbeille d'un deck.</summary>
    public DateTime DeletedAt(Guid id) => _deletedAt.TryGetValue(id, out var d) ? d : DateTime.MinValue;

    /// <summary>Collections, couleurs de tags et notes (fichier à côté des decks).</summary>
    public DeckOrganizer Organizer { get; }
    /// <summary>Déclenché quand les collections, couleurs ou notes changent.</summary>
    public event EventHandler? OrganizerChanged;
    public void SaveOrganizer() { Organizer.Save(); OrganizerChanged?.Invoke(this, EventArgs.Empty); }
    public int UnreadableFiles { get; private set; }
    /// <summary>Decks dont le nom a reçu « (2) » au chargement parce qu'il existait en double (D-072).</summary>
    public int RenamedDuplicates { get; private set; }

    /// <summary>Déclenché après chaque sauvegarde, suppression ou rechargement.</summary>
    public event EventHandler? Changed;

    public void Reload()
    {
        var errors = new List<string>();
        Decks.Clear();
        var loaded = _store.LoadAll(errors);
        var renamed = DeckNames.FixDuplicates(loaded);
        foreach (var d in renamed) _store.Save(d);
        RenamedDuplicates = renamed.Count;
        foreach (var d in loaded.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)) Decks.Add(d);
        UnreadableFiles = errors.Count;
        Trashed.Clear(); _deletedAt.Clear();
        foreach (var (d, when) in _store.LoadTrash()) { Trashed.Add(d); _deletedAt[d.Id] = when; }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Un autre deck porte-t-il déjà ce nom ? (sans accents ni casse, D-072)</summary>
    public IReadOnlyList<Deck> History(Guid id) => _store.History(id);

    public bool NameTaken(string name, Guid exceptId) => DeckNames.IsTaken(Decks, name, exceptId);

    /// <summary>Sauvegarde tous les decks dans un .zip ; renvoie leur nombre.</summary>
    public int BackupTo(string zipPath) => DeckBackup.Create(_store.Directory, zipPath);

    /// <summary>Restaure les decks d'un .zip (rien n'est supprimé) puis recharge la liste.</summary>
    public RestoreResult RestoreFrom(string zipPath)
    {
        var result = DeckBackup.Restore(zipPath, _store.Directory);
        Reload();
        return result;
    }

    public void Save(Deck deck) { deck.ModifiedUtc = DateTime.UtcNow; _store.Save(deck); Reload(); }
    /// <summary>« Supprimer » met le deck à la corbeille (récupérable 30 jours) ; il reste dans ses collections tant qu'il y est.</summary>
    public void Delete(Guid id) { _store.Trash(id); Reload(); }

    /// <summary>Enregistre des decks sans toucher à leur date de modification (changement de tag ou de favori) : un seul rechargement.</summary>
    public void SaveQuiet(IEnumerable<Deck> decks) { foreach (var d in decks) _store.Save(d); Reload(); }

    public void Trash(IEnumerable<Guid> ids) { foreach (var id in ids) _store.Trash(id); Reload(); }

    public void RestoreFromTrash(IEnumerable<Guid> ids) { foreach (var id in ids) _store.RestoreFromTrash(id); Reload(); }

    /// <summary>Supprime pour de bon des decks de la corbeille (ils quittent aussi leurs collections).</summary>
    public void PurgeFromTrash(IEnumerable<Guid> ids)
    {
        var list = ids.ToList();
        foreach (var id in list) _store.PurgeFromTrash(id);
        Organizer.Forget(list);
        Organizer.Save();
        Reload();
        OrganizerChanged?.Invoke(this, EventArgs.Empty);
    }
}
