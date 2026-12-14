using System.Net;
using System.Text;
using SpamDrafter.Core.Account;
using Xunit;

namespace SpamDrafter.Core.Tests;

public sealed class CompteTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sd-compte-" + Guid.NewGuid().ToString("N"));

    public CompteTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Requests.Add(r);
            return Task.FromResult(answer(r));
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private const string AccountJson = """{"id":"abc","steamId":"76561198000000001","creeLe":"2026-12-11T12:00:00Z","accordVersion":1,"accordAJour":true}""";

    [Fact]
    public void Session_gardee_puis_relue_avec_jeton_protege()
    {
        var path = Path.Combine(_dir, "compte.json");
        var account = new AccountInfo("abc", "76561198000000001", DateTimeOffset.Parse("2026-12-11T12:00:00Z"), 1);
        new AccountSession("jeton-secret", account).Save(path);
        Assert.DoesNotContain("jeton-secret", File.ReadAllText(path));   // chiffré sous Windows
        var back = AccountSession.Load(path);
        Assert.Equal("jeton-secret", back!.Token);
        Assert.Equal(account, back.Account);
        AccountSession.Delete(path);
        Assert.Null(AccountSession.Load(path));
    }

    [Fact]
    public void Session_illisible_ignoree()
    {
        var path = Path.Combine(_dir, "compte.json");
        File.WriteAllText(path, "pas du json");
        Assert.Null(AccountSession.Load(path));
        File.WriteAllText(path, """{"Token":"dpapi:AAAA","Account":null}""");
        Assert.Null(AccountSession.Load(path));
    }

    [Fact]
    public async Task Echange_lit_le_jeton_et_le_compte()
    {
        var h = new FakeHandler(_ => Json("""{"jeton":"J","nouveau":true,"compte":""" + AccountJson + "}"));
        var c = new AccountClient("https://exemple.test/", h);
        var r = await c.ExchangeAsync("code", "verif");
        Assert.True(r.Ok);
        Assert.Equal("J", r.Value.token);
        Assert.True(r.Value.isNew);
        Assert.Equal("76561198000000001", r.Value.account.SteamId);
        Assert.Equal("https://exemple.test/auth/echange", h.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    public async Task Moi_envoie_le_jeton_et_distingue_refus_et_panne()
    {
        var h = new FakeHandler(r => r.Headers.Authorization?.Parameter == "bon" ? Json(AccountJson) : new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var c = new AccountClient("https://exemple.test", h);
        Assert.Equal(AccountCallStatus.Ok, (await c.MeAsync("bon")).Status);
        Assert.Equal(AccountCallStatus.Unauthorized, (await c.MeAsync("mauvais")).Status);

        var panne = new AccountClient("https://exemple.test", new FakeHandler(_ => throw new HttpRequestException("hors ligne")));
        Assert.Equal(AccountCallStatus.Unreachable, (await panne.MeAsync("bon")).Status);
        var erreur = new AccountClient("https://exemple.test", new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        Assert.Equal(AccountCallStatus.Error, (await erreur.DeleteAsync("bon")).Status);
    }

    [Fact]
    public void Adresse_du_serveur_officielle_ou_fichier_d_essai()
    {
        var settings = Path.Combine(_dir, "settings.json");
        if (Environment.GetEnvironmentVariable("SPAMDRAFTER_API") is { Length: > 0 }) return;   // poste d'essai réglé autrement
        Assert.Equal(AccountClient.DefaultServer, AccountClient.ResolveServer(settings));
        File.WriteAllText(Path.Combine(_dir, "api-url.txt"), "http://localhost:5080\n");
        Assert.Equal("http://localhost:5080", AccountClient.ResolveServer(settings));
    }

    [Fact]
    public async Task Retour_du_navigateur_accepte_seulement_le_bon_etat()
    {
        using var http = new HttpClient();
        using (var login = new LoopbackLogin())
        {
            Assert.Matches("^[A-Za-z0-9_-]{43}$", login.Challenge);
            var url = new AccountClient("https://exemple.test").LoginUrl(login, 1);
            Assert.Contains($"port={login.Port}", url);
            Assert.DoesNotContain(login.Verifier, url);   // le vérificateur ne quitte jamais l'application
            var wait = login.WaitForCodeAsync(CancellationToken.None);
            var page = await http.GetStringAsync($"http://127.0.0.1:{login.Port}/retour?code=C0DE&etat={login.State}");
            Assert.Contains("Connexion terminée", page);
            Assert.Equal("C0DE", await wait);
        }
        using (var login = new LoopbackLogin())
        {
            var wait = login.WaitForCodeAsync(CancellationToken.None);
            await http.GetStringAsync($"http://127.0.0.1:{login.Port}/retour?code=C0DE&etat=autre");
            Assert.Null(await wait);
        }
    }

    [Fact]
    public async Task Attente_annulable()
    {
        using var login = new LoopbackLogin();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => login.WaitForCodeAsync(cts.Token));
    }

    [Fact]
    public void Accord_version_6_et_textes_presents()
    {
        Assert.Equal(6, AccountConsent.Version);
        Assert.All(AccountConsent.Sections, s => { Assert.NotEmpty(s.Heading); Assert.NotEmpty(s.Text); });
        Assert.Contains(AccountConsent.Sections, s => s.Text.Contains("supprimer", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Statistiques_historique_et_joueurs_lus()
    {
        var h = new FakeHandler(r => r.RequestUri!.AbsolutePath switch
        {
            "/moi/profil" => Json("""{"visible":true,"luLe":"2026-12-11T12:00:00Z","parties":2,"resume":{"pseudo":"RoiTest","etoiles":77,"classement":42,"cartesJouees":[{"carte":"c","parties":9,"victoires":5}],"tournois":{"joues":2,"derniers":[{"titre":"T","date":"2026-11-25T21:00:00Z","joueurs":16,"place":3}]}}}"""),
            "/moi/parties" => Json("""[{"id":"m1","date":"2026-12-01T10:00:00.0000000Z","mode":"Ranked","resultat":"victoire","adversaire":"Autre","cartes":[{"carte":"c","talent":null}],"cartesAdverses":[]}]"""),
            _ => Json("""[{"id":"x","pseudo":"Autre"}]"""),
        });
        var c = new AccountClient("https://exemple.test", h);
        var p = (await c.MyProfileAsync("J")).Value!;
        Assert.Equal((true, 77L, 2), (p.Visible, p.Summary!.Stars!.Value, p.Matches));
        Assert.Equal(3, p.Summary.Tournaments!.Recent![0].Placement);
        var m = Assert.Single((await c.MyMatchesAsync("J", DateTimeOffset.Parse("2026-12-02T00:00:00Z"))).Value!);
        Assert.Equal(("victoire", "Autre", "c"), (m.Result, m.Opponent, m.Cards![0].Card));
        Assert.Contains("avant=2026-12-02", h.Requests[^1].RequestUri!.Query);
        Assert.Equal("Autre", (await c.SearchPlayersAsync("J", "Au tre")).Value![0].Name);
        Assert.Contains("pseudo=Au%20tre", h.Requests[^1].RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Code_de_liaison_demande_et_refus_lus()
    {
        var h = new FakeHandler(r => r.Headers.Authorization?.Parameter == "J"
            ? Json("""{"code":"ABCD-2345","expireLe":"2026-12-11T12:15:00Z","minutes":15}""")
            : new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        var c = new AccountClient("https://exemple.test", h);
        var ok = await c.RequestLinkCodeAsync("J");
        Assert.Equal("ABCD-2345", ok.Value!.Code);
        Assert.Equal(DateTimeOffset.Parse("2026-12-11T12:15:00Z"), ok.Value.ExpiresAt);
        Assert.Equal("https://exemple.test/moi/liaison/code", h.Requests[0].RequestUri!.ToString());
        Assert.Equal(HttpMethod.Post, h.Requests[0].Method);
        Assert.Equal(AccountCallStatus.TooManyAttempts, (await c.RequestLinkCodeAsync("autre")).Status);
        Assert.Equal(AccountCallStatus.TooManyAttempts, (await c.UnlinkSpamAsync("autre")).Status);
    }

    [Fact]
    public async Task Code_ami_du_bot_lu()
    {
        var c = new AccountClient("https://exemple.test", new FakeHandler(_ => Json("""{"pseudo":"SpamDrafter","codeAmi":"C6977439"}""")));
        var r = await c.BotInfoAsync();
        Assert.Equal("C6977439", r.Value!.FriendCode);
    }

    [Fact]
    public void Compte_avec_ou_sans_liaison_lu_du_serveur()
    {
        var sans = System.Text.Json.JsonSerializer.Deserialize<AccountInfo>(AccountJson)!;
        Assert.Null(sans.Spam);
        var avec = System.Text.Json.JsonSerializer.Deserialize<AccountInfo>(AccountJson.TrimEnd('}') +
            ""","spam":{"id":"x","pseudo":"RoiTest","relieLe":"2026-12-11T12:00:00Z"}}""")!;
        Assert.Equal("RoiTest", avec.Spam!.Pseudo);
    }
}
