using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SpamDrafter.Core.Account;

/// <summary>
/// Session gardée sur le PC (<c>compte.json</c> à côté des réglages). Sous Windows, le jeton est chiffré pour le seul compte
/// Windows de l'utilisateur : copier le fichier sur un autre PC ne permet pas de se connecter.
/// </summary>
public sealed record AccountSession(string Token, AccountInfo Account)
{
    public static string DefaultPath(string settingsPath) => Path.Combine(Path.GetDirectoryName(settingsPath) ?? ".", "compte.json");

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        var stored = new Stored(Protect(Token), Account);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(stored));
        File.Move(tmp, path, overwrite: true);
    }

    public static AccountSession? Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var s = JsonSerializer.Deserialize<Stored>(File.ReadAllText(path));
            return s?.Account is null || Unprotect(s.Token) is not { } token ? null : new AccountSession(token, s.Account);
        }
        catch (Exception e) when (e is IOException or JsonException or CryptographicException or FormatException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Delete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string Protect(string token) =>
        OperatingSystem.IsWindows()
            ? "dpapi:" + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), Entropy, DataProtectionScope.CurrentUser))
            : token;

    private static string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        if (!stored.StartsWith("dpapi:", StringComparison.Ordinal)) return stored;
        if (!OperatingSystem.IsWindows()) return null;
        return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored[6..]), Entropy, DataProtectionScope.CurrentUser));
    }

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SpamDrafter.compte");

    private sealed record Stored(string Token, AccountInfo Account);
}
