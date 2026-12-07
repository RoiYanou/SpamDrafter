using SpamDrafter.Core.Settings;

namespace SpamDrafter.App.Views;

/// <summary>
/// Taille des cartes réglée au curseur, propre à chaque endroit (clé : « library », « builder », « drafter », « generator », « decks.list »…).
/// Retenue d'une session à l'autre dans les réglages ; 1 = taille d'origine (alors rien n'est écrit).
/// </summary>
public static class TileScales
{
    public const double Min = 0.6, Max = 1.8;

    public static AppSettings? Settings { get; set; }
    public static Action? Save { get; set; }

    public static double Get(string key) =>
        Settings is not null && Settings.TileScales.TryGetValue(key, out var v) ? Math.Clamp(v, Min, Max) : 1.0;

    public static void Set(string key, double value)
    {
        if (Settings is null) return;
        value = Math.Round(Math.Clamp(value, Min, Max), 2);
        if (Math.Abs(value - Get(key)) < 0.001) return;
        if (Math.Abs(value - 1.0) < 0.001) Settings.TileScales.Remove(key); else Settings.TileScales[key] = value;
        Save?.Invoke();
    }

    public static void Reset(string key) => Set(key, 1.0);
}
