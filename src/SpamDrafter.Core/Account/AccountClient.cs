using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpamDrafter.Core.Account;

/// <summary>Compte SpamDrafter tel que le serveur le décrit.</summary>
public sealed record AccountInfo(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("steamId")] string SteamId,
    [property: JsonPropertyName("creeLe")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("accordVersion")] int ConsentVersion,
    [property: JsonPropertyName("spam")] SpamLink? Spam = null);

/// <summary>Compte SPAM relié au compte SpamDrafter.</summary>
public sealed record SpamLink(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("pseudo")] string Pseudo,
    [property: JsonPropertyName("relieLe")] DateTimeOffset LinkedAt);

/// <summary>Code à envoyer au bot en message privé pour relier son compte SPAM.</summary>
public sealed record LinkCode(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("expireLe")] DateTimeOffset ExpiresAt);

/// <summary>Fichier présent dans la sauvegarde en ligne.</summary>
public sealed record BackupFile(
    [property: JsonPropertyName("chemin")] string Path,
    [property: JsonPropertyName("empreinte")] string Hash,
    [property: JsonPropertyName("taille")] long Size,
    [property: JsonPropertyName("modifieLe")] DateTimeOffset ModifiedAt);

/// <summary>Compte SPAM du bot, auquel le joueur envoie une demande d'ami.</summary>
public sealed record BotInfo(
    [property: JsonPropertyName("pseudo")] string Name,
    [property: JsonPropertyName("codeAmi")] string FriendCode);

/// <summary>Un usage à noter : un type court (« onglet », « bouton »…) et son détail.</summary>
public sealed record UsageEvent(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("detail")] string? Detail,
    [property: JsonPropertyName("quand")] DateTimeOffset At);

/// <summary>Issue d'un appel au serveur : réussi, refusé (session plus valable) ou serveur injoignable.</summary>
public enum AccountCallStatus { Ok, Unauthorized, Unreachable, Error, Rejected, TooManyAttempts, Forbidden, Conflict }

public sealed record AccountResult<T>(AccountCallStatus Status, T? Value = default)
{
    public bool Ok => Status == AccountCallStatus.Ok;
}

/// <summary>Appels au serveur SpamDrafter. Aucun appel n'est fait tant que le joueur ne se connecte pas.</summary>
public sealed class AccountClient
{
    public const string DefaultServer = "https://api.spamdrafter.com";
    private readonly HttpClient _http;

    public AccountClient(string server, HttpMessageHandler? handler = null)
    {
        Server = server.TrimEnd('/');
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(15);
    }

    public string Server { get; }

    /// <summary>Adresse du serveur : variable SPAMDRAFTER_API, sinon fichier <c>api-url.txt</c> à côté des réglages, sinon l'adresse officielle.</summary>
    public static string ResolveServer(string settingsPath)
    {
        if (Environment.GetEnvironmentVariable("SPAMDRAFTER_API") is { Length: > 0 } env) return env;
        try
        {
            var file = Path.Combine(Path.GetDirectoryName(settingsPath) ?? ".", "api-url.txt");
            if (File.Exists(file) && File.ReadAllText(file).Trim() is { Length: > 0 } s) return s;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return DefaultServer;
    }

    /// <summary>Adresse à ouvrir dans le navigateur pour se connecter avec Steam.</summary>
    public string LoginUrl(LoopbackLogin login, int consentVersion) =>
        $"{Server}/auth/steam/debut?etat={login.State}&port={login.Port}&defi={login.Challenge}&accord={consentVersion}";

    public Task<AccountResult<(string token, AccountInfo account, bool isNew)>> ExchangeAsync(string code, string verifier, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "/auth/echange", null, JsonContent.Create(new { code, verificateur = verifier }), async r =>
        {
            var e = await r.Content.ReadFromJsonAsync<ExchangeReply>(ct).ConfigureAwait(false);
            return (e!.Token, e.Account, e.IsNew);
        }, ct);

    public Task<AccountResult<AccountInfo>> MeAsync(string token, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Get, "/moi", token, null, async r => (await r.Content.ReadFromJsonAsync<AccountInfo>(ct).ConfigureAwait(false))!, ct);

    public Task<AccountResult<bool>> LogoutAsync(string token, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "/deconnexion", token, null, _ => Task.FromResult(true), ct);

    public Task<AccountResult<bool>> DeleteAsync(string token, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Delete, "/moi", token, null, _ => Task.FromResult(true), ct);

    public Task<AccountResult<bool>> AcceptConsentAsync(string token, int version, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "/moi/accord", token, JsonContent.Create(new { version }), _ => Task.FromResult(true), ct);

    /// <summary>Nouveau code de liaison (le précédent ne vaut plus) : le joueur l'envoie au bot en message privé dans SPAM.</summary>
    public Task<AccountResult<LinkCode>> RequestLinkCodeAsync(string token, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "/moi/liaison/code", token, null,
            async r => (await r.Content.ReadFromJsonAsync<LinkCode>(ct).ConfigureAwait(false))!, ct);

    public Task<AccountResult<BotInfo>> BotInfoAsync(CancellationToken ct = default) =>
        CallAsync(HttpMethod.Get, "/bot", null, null, async r => (await r.Content.ReadFromJsonAsync<BotInfo>(ct).ConfigureAwait(false))!, ct);

    public Task<AccountResult<bool>> UnlinkSpamAsync(string token, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Delete, "/moi/liaison", token, null, _ => Task.FromResult(true), ct);

    private static string BackupRoute(string path, string? replaces) =>
        "/moi/sauvegarde/fichier?chemin=" + Uri.EscapeDataString(path) + (replaces is null ? "" : "&remplace=" + replaces);

    public Task<AccountResult<List<BackupFile>>> ListBackupAsync(string token, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Get, "/moi/sauvegarde", token, null,
            async r => (await r.Content.ReadFromJsonAsync<List<BackupFile>>(ct).ConfigureAwait(false))!, ct);

    public Task<AccountResult<byte[]>> GetBackupAsync(string token, string path, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Get, BackupRoute(path, null), token, null, r => r.Content.ReadAsByteArrayAsync(ct), ct);

    /// <param name="replaces">Empreinte de la version remplacée ; null si le fichier n'existe pas encore en ligne.</param>
    public Task<AccountResult<bool>> PutBackupAsync(string token, string path, byte[] content, string? replaces, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Put, BackupRoute(path, replaces), token, new ByteArrayContent(content), _ => Task.FromResult(true), ct);

    public Task<AccountResult<bool>> DeleteBackupAsync(string token, string path, string replaces, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Delete, BackupRoute(path, replaces), token, null, _ => Task.FromResult(true), ct);

    private Task<AccountResult<T>> GetAsync<T>(string token, string route, CancellationToken ct) =>
        CallAsync(HttpMethod.Get, route, token, null, async r => (await r.Content.ReadFromJsonAsync<T>(ct).ConfigureAwait(false))!, ct);

    public Task<AccountResult<MyProfile>> MyProfileAsync(string token, CancellationToken ct = default) =>
        GetAsync<MyProfile>(token, "/moi/profil", ct);

    /// <param name="before">Pour la suite de l'historique : les parties plus anciennes que cette date.</param>
    public Task<AccountResult<List<MatchRecord>>> MyMatchesAsync(string token, DateTimeOffset? before, CancellationToken ct = default) =>
        GetAsync<List<MatchRecord>>(token, "/moi/parties" + (before is { } d ? "?avant=" + Uri.EscapeDataString(d.UtcDateTime.ToString("O")) : ""), ct);

    public Task<AccountResult<bool>> SetProfileVisibleAsync(string token, bool visible, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Put, "/moi/profil", token, JsonContent.Create(new { visible }), _ => Task.FromResult(true), ct);

    public Task<AccountResult<bool>> RefreshProfileAsync(string token, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "/moi/profil/actualiser", token, null, _ => Task.FromResult(true), ct);

    public Task<AccountResult<List<FoundPlayer>>> SearchPlayersAsync(string token, string name, CancellationToken ct = default) =>
        GetAsync<List<FoundPlayer>>(token, "/joueurs?pseudo=" + Uri.EscapeDataString(name) + "&prives=1", ct);

    public Task<AccountResult<List<Achievement>>> MyAchievementsAsync(string token, CancellationToken ct = default) =>
        GetAsync<List<Achievement>>(token, "/moi/succes", ct);

    public Task<AccountResult<PublicProfile>> PlayerProfileAsync(string token, string id, CancellationToken ct = default) =>
        GetAsync<PublicProfile>(token, "/joueurs/" + Uri.EscapeDataString(id) + "?prives=1", ct);

    public Task<AccountResult<List<MatchRecord>>> PlayerMatchesAsync(string token, string id, DateTimeOffset? before, CancellationToken ct = default) =>
        GetAsync<List<MatchRecord>>(token, "/joueurs/" + Uri.EscapeDataString(id) + "/parties" + (before is { } d ? "?avant=" + Uri.EscapeDataString(d.UtcDateTime.ToString("O")) : ""), ct);

    public Task<AccountResult<DuelOpponent>> DuelOpponentAsync(string token, string pseudo, CancellationToken ct = default) =>
        GetAsync<DuelOpponent>(token, "/duel/adversaire?pseudo=" + Uri.EscapeDataString(pseudo), ct);

    /// <summary>Envoie le journal des usages (accord version 4).</summary>
    public Task<AccountResult<bool>> SendEventsAsync(string token, string version, IReadOnlyList<UsageEvent> events, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "/moi/evenements", token, JsonContent.Create(new { version, evenements = events }), _ => Task.FromResult(true), ct);

    // ----- Cosmétiques -----
    public Task<AccountResult<MyCosmetics>> MyCosmeticsAsync(string token, CancellationToken ct = default) =>
        GetAsync<MyCosmetics>(token, "/moi/cosmetiques", ct);

    public Task<AccountResult<bool>> SetCosmeticAsync(string token, string category, string id, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Put, "/moi/cosmetiques", token, JsonContent.Create(new { categorie = category, id }), _ => Task.FromResult(true), ct);

    // ----- Maîtrise des cartes -----
    public Task<AccountResult<MyMastery>> MyMasteryAsync(string token, CancellationToken ct = default) =>
        GetAsync<MyMastery>(token, "/moi/maitrise", ct);

    public Task<AccountResult<bool>> SetMasteryShowcaseAsync(string token, IReadOnlyList<string?> cards, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Put, "/moi/maitrise/vitrine", token, JsonContent.Create(new { cartes = cards }), _ => Task.FromResult(true), ct);

    // ----- Récompenses -----
    /// <summary>Récolte la poussière d'un succès (ou de la maîtrise d'une carte).</summary>
    public Task<AccountResult<Harvest>> HarvestAsync(string token, string code, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "/moi/succes/recolter", token, JsonContent.Create(new { code }),
            async r => (await r.Content.ReadFromJsonAsync<Harvest>(ct))!, ct);

    public Task<AccountResult<bool>> ClaimDiscordAsync(string token, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "/moi/discord", token, null, _ => Task.FromResult(true), ct);

    // ----- Pin's -----
    public Task<AccountResult<MyPins>> MyPinsAsync(string token, CancellationToken ct = default) =>
        GetAsync<MyPins>(token, "/moi/pins", ct);

    /// <summary>Une pluie d'étoiles. « Conflict » : pas assez de poussière, ou collection terminée.</summary>
    public Task<AccountResult<PinDraw>> DrawPinsAsync(string token, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "/moi/pins/tirage", token, null,
            async r => (await r.Content.ReadFromJsonAsync<PinDraw>(ct).ConfigureAwait(false))!, ct);

    /// <summary>Dix pluies d'un coup (50 pin's).</summary>
    public Task<AccountResult<PinDraw>> DrawManyPinsAsync(string token, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "/moi/pins/tirage10", token, null,
            async r => (await r.Content.ReadFromJsonAsync<PinDraw>(ct).ConfigureAwait(false))!, ct);

    /// <param name="pin">Le pin's regardé ; null : tout marquer comme vu.</param>
    public Task<AccountResult<bool>> MarkPinsSeenAsync(string token, PinRef? pin, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "/moi/pins/vus", token, JsonContent.Create(new { carte = pin?.Card, slot = pin?.Slot }), _ => Task.FromResult(true), ct);

    public Task<AccountResult<bool>> SetShowcaseAsync(string token, IReadOnlyList<PinRef?> pins, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Put, "/moi/pins/vitrine", token, JsonContent.Create(new { pins }), _ => Task.FromResult(true), ct);

    /// <summary>Temporaire : poussière d'essai, pour les seuls testeurs désignés sur le serveur.</summary>
    public Task<AccountResult<bool>> TestDustAsync(string token, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "/moi/pins/essai-poussiere", token, null, _ => Task.FromResult(true), ct);

    private async Task<AccountResult<T>> CallAsync<T>(HttpMethod method, string route, string? token, HttpContent? body,
        Func<HttpResponseMessage, Task<T>> read, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(method, Server + route) { Content = body };
            if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var rep = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (rep.StatusCode == HttpStatusCode.Unauthorized) return new(AccountCallStatus.Unauthorized);
            if (rep.StatusCode == HttpStatusCode.BadRequest) return new(AccountCallStatus.Rejected);
            if (rep.StatusCode == HttpStatusCode.TooManyRequests) return new(AccountCallStatus.TooManyAttempts);
            if (rep.StatusCode == HttpStatusCode.Forbidden) return new(AccountCallStatus.Forbidden);
            if (rep.StatusCode == HttpStatusCode.Conflict) return new(AccountCallStatus.Conflict);
            if (!rep.IsSuccessStatusCode) return new(AccountCallStatus.Error);
            return new(AccountCallStatus.Ok, await read(rep).ConfigureAwait(false));
        }
        catch (HttpRequestException) { return new(AccountCallStatus.Unreachable); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return new(AccountCallStatus.Unreachable); }
        catch (JsonException) { return new(AccountCallStatus.Error); }
    }

    private sealed record ExchangeReply(
        [property: JsonPropertyName("jeton")] string Token,
        [property: JsonPropertyName("nouveau")] bool IsNew,
        [property: JsonPropertyName("compte")] AccountInfo Account);
}
