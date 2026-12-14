using System.Windows.Input;
using Avalonia.Threading;
using SpamDrafter.Core.Account;

namespace SpamDrafter.App.ViewModels;

/// <summary>
/// Le journal des usages envoyé au serveur (accord version 4) : lancement, onglets et temps passé, boutons utilisés.
/// Rien n'est retenu tant que le joueur n'est pas connecté avec cet accord ; jamais ce qu'il écrit.
/// </summary>
public sealed class UsageLog
{
    private readonly AccountClient _client;
    private readonly Func<string?> _token;
    private readonly List<UsageEvent> _pending = new();
    private static readonly string Version = typeof(UsageLog).Assembly.GetName().Version?.ToString(3) ?? "?";

    /// <param name="token">Jeton du joueur s'il a accepté le suivi, sinon null.</param>
    public UsageLog(AccountClient client, Func<string?> token)
    {
        _client = client;
        _token = token;
        new DispatcherTimer(TimeSpan.FromSeconds(60), DispatcherPriority.Background, (_, _) => _ = FlushAsync()).Start();
    }

    public void Add(string type, string? detail = null)
    {
        if (_token() is null) return;
        if (_pending.Count >= 200) _pending.RemoveAt(0);   // serveur injoignable longtemps : on garde les plus récents
        _pending.Add(new(type, detail, DateTimeOffset.UtcNow));
    }

    public async Task FlushAsync()
    {
        if (_pending.Count == 0 || _token() is not { } token) return;
        var batch = _pending.ToList();
        _pending.Clear();
        var r = await _client.SendEventsAsync(token, Version, batch).ConfigureAwait(true);
        if (r.Status == AccountCallStatus.Unreachable) _pending.InsertRange(0, batch.Take(200 - Math.Min(200, _pending.Count)));
    }

    /// <summary>À la fermeture : un dernier envoi, sans retenir l'application plus d'une seconde et demie.</summary>
    public void FlushOnClose()
    {
        if (_pending.Count == 0 || _token() is not { } token) return;
        var batch = _pending.ToList();
        _pending.Clear();
        Task.Run(() => _client.SendEventsAsync(token, Version, batch)).Wait(1500);
    }

    /// <summary>
    /// Le nom d'un bouton dans le code (« PinsViewModel.DrawCommand »), jamais son texte à l'écran : un texte peut contenir
    /// un nom de deck ou un pseudo.
    /// </summary>
    public static string? CommandName(ICommand command, object? context, object root)
    {
        var owners = new List<object?> { context, root };
        owners.AddRange(root.GetType().GetProperties().Where(p => typeof(ViewModelBase).IsAssignableFrom(p.PropertyType)).Select(p => p.GetValue(root)));
        foreach (var owner in owners)
        {
            if (owner is null) continue;
            foreach (var p in owner.GetType().GetProperties())
                if (typeof(ICommand).IsAssignableFrom(p.PropertyType) && p.GetIndexParameters().Length == 0 && ReferenceEquals(p.GetValue(owner), command))
                    return owner.GetType().Name + "." + p.Name;
        }
        return null;
    }
}
