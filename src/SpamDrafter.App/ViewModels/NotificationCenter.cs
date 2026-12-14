using System.Collections.ObjectModel;
using System.Text.Json;
using SpamDrafter.Core.Games;

namespace SpamDrafter.App.ViewModels;

public sealed record Notice(string Key, string Icon, string Title, string Text, DateTimeOffset Date, bool Unread)
{
    public string When => Date.ToLocalTime().Date == DateTime.Today ? $"Aujourd'hui à {Date.ToLocalTime():HH:mm}" : $"{Date.ToLocalTime():dd/MM à HH:mm}";
}

/// <summary>
/// La cloche du bandeau : récompenses reçues, succès à récolter, nouveaux cosmétiques et jeux du jour réinitialisés.
/// Gardée dans un fichier à côté des réglages ; un fichier illisible est simplement oublié.
/// </summary>
public sealed class NotificationCenter : ViewModelBase
{
    private const int Kept = 40;
    private const string GamesKey = "jeux";

    private sealed class State
    {
        public List<Notice> Notices { get; set; } = new();
        /// <summary>Jour des jeux vu à la dernière ouverture.</summary>
        public string? GamesDay { get; set; }
        /// <summary>Poussière à récolter déjà annoncée, par succès.</summary>
        public Dictionary<string, int> Pending { get; set; } = new();
        /// <summary>Cosmétiques déjà connus (null : jamais lus, rien à annoncer).</summary>
        public List<string>? Cosmetics { get; set; }
    }

    private readonly string _path;
    private readonly State _state;

    public NotificationCenter(string path)
    {
        _path = path;
        State? read = null;
        try { if (File.Exists(path)) read = JsonSerializer.Deserialize<State>(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        _state = read ?? new();
        foreach (var n in _state.Notices) Items.Add(n);
    }

    public ObservableCollection<Notice> Items { get; } = new();
    public int Unread => Items.Count(n => n.Unread);
    public bool HasUnread => Unread > 0;
    public string Badge => Unread > 9 ? "9+" : Unread.ToString();
    public bool IsEmpty => Items.Count == 0;

    public void Add(string key, string icon, string title, string text)
    {
        for (var i = Items.Count - 1; i >= 0; i--) if (Items[i].Key == key) Items.RemoveAt(i);
        Items.Insert(0, new(key, icon, title, text, DateTimeOffset.Now, true));
        while (Items.Count > Kept) Items.RemoveAt(Items.Count - 1);
        Changed();
    }

    /// <summary>La cloche a été ouverte : tout est lu.</summary>
    public void MarkRead()
    {
        if (!HasUnread) return;
        for (var i = 0; i < Items.Count; i++) if (Items[i].Unread) Items[i] = Items[i] with { Unread = false };
        Changed();
    }

    public void Clear() { Items.Clear(); Changed(); }

    /// <summary>Un seul message « jeux réinitialisés », même après plusieurs jours d'absence : l'ancien est remplacé.</summary>
    public void CheckGames()
    {
        var today = DailyClock.Today().ToString("yyyy-MM-dd");
        if (_state.GamesDay == today) return;
        var first = _state.GamesDay is null;
        _state.GamesDay = today;
        if (first) Save();
        else Add(GamesKey, "🎮", "Jeux quotidiens réinitialisés", "De nouveaux défis t'attendent dans l'onglet « Jeux ».");
    }

    /// <summary>Annonce les succès dont la poussière à récolter a augmenté depuis la dernière lecture.</summary>
    public void CheckAchievements(IEnumerable<AchievementLine> lines)
    {
        var fresh = new List<AchievementLine>();
        var changed = false;
        foreach (var l in lines)
        {
            var known = _state.Pending.GetValueOrDefault(l.Code);
            if (l.Pending == known) continue;
            if (l.Pending > known) fresh.Add(l);
            _state.Pending[l.Code] = l.Pending;
            changed = true;
        }
        if (fresh.Count > 3)
            Add("succes-groupe", "🏆", $"{fresh.Count} succès validés", $"{fresh.Sum(l => l.Pending):N0} ✦ à récolter dans l'onglet « Succès ».");
        else
            foreach (var l in fresh) Add("succes-" + l.Code, "🏆", "Succès validé : " + l.Title, $"{l.Pending:N0} ✦ à récolter dans l'onglet « Succès ».");
        if (changed && fresh.Count == 0) Save();
    }

    /// <summary>Annonce les cosmétiques apparus depuis la dernière lecture.</summary>
    public void CheckCosmetics(IReadOnlyList<string> owned, Func<string, string?> name)
    {
        if (_state.Cosmetics is null) { _state.Cosmetics = owned.ToList(); Save(); return; }
        var fresh = owned.Where(c => !_state.Cosmetics.Contains(c)).ToList();
        if (fresh.Count == 0) return;
        _state.Cosmetics.AddRange(fresh);
        if (fresh.Count > 3) Add("cosmetiques", "🎁", $"{fresh.Count} nouveaux cosmétiques", "À équiper dans « Mon compte », onglet « Cosmétiques ».");
        else foreach (var c in fresh) Add("cosmetique-" + c, "🎁", "Récompense obtenue : " + (name(c) ?? "cosmétique"), "À équiper dans « Mon compte », onglet « Cosmétiques ».");
    }

    private void Changed()
    {
        foreach (var n in new[] { nameof(Unread), nameof(HasUnread), nameof(Badge), nameof(IsEmpty) }) Raise(n);
        Save();
    }

    private void Save()
    {
        _state.Notices = Items.ToList();
        try { Directory.CreateDirectory(Path.GetDirectoryName(_path)!); File.WriteAllText(_path, JsonSerializer.Serialize(_state)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
