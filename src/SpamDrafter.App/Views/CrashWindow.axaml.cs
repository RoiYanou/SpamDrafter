using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace SpamDrafter.App.Views;

/// <summary>Fenêtre du rapport de plantage (voir <see cref="CrashReport"/>).</summary>
public partial class CrashWindow : Window
{
    private readonly string _path = "";

    public CrashWindow() => InitializeComponent();

    /// <param name="stillRunning">Vrai pour une erreur que l'application a survécu (montrée tout de suite) ; faux après un plantage.</param>
    public CrashWindow(string path, string text, bool stillRunning = false) : this()
    {
        _path = path;
        ReportText.Text = text;
        if (!stillRunning) return;
        Title = "SpamDrafter a rencontré une erreur";
        Heading.Text = "Oups, une erreur imprévue";
        Intro.Text = "SpamDrafter a rencontré une erreur imprévue. L'application continue, mais une action n'a peut-être pas abouti. "
            + "Tu peux aider à la corriger en envoyant ce rapport sur Discord (onglet « Contact » en bas à gauche). "
            + "Il ne contient aucune donnée personnelle : seulement les versions, le système et le détail de l'erreur.";
    }

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        try { if (Clipboard is { } cb) { await cb.SetTextAsync(ReportText.Text ?? ""); Message.Text = "Rapport copié !"; } } catch (Exception) { }
    }

    private void OpenFolder_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return;
            var args = File.Exists(_path) ? $"/select,\"{_path}\"" : $"\"{CrashReport.Folder}\"";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
        }
        catch (Exception) { }
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
