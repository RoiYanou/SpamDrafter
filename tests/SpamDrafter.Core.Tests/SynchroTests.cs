using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SpamDrafter.Core.Account;

namespace SpamDrafter.Core.Tests;

public sealed class SynchroTests : IDisposable
{
    /// <summary>Le serveur de sauvegarde, en mémoire, avec les mêmes règles de remplacement.</summary>
    private sealed class Server : HttpMessageHandler
    {
        public readonly Dictionary<string, (byte[] Content, DateTimeOffset At)> Files = new();
        public HttpStatusCode? Fail;
        static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            if (Fail is { } f) return new(f);
            var q = r.RequestUri!.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Split('=')).ToDictionary(x => x[0], x => Uri.UnescapeDataString(x[1]));
            if (!r.RequestUri.AbsolutePath.EndsWith("/fichier"))
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(Files.Select(x => new { chemin = x.Key, empreinte = Hash(x.Value.Content), taille = x.Value.Content.Length, modifieLe = x.Value.At })), Encoding.UTF8, "application/json"),
                };
            var path = q["chemin"];
            var current = Files.TryGetValue(path, out var e) ? Hash(e.Content) : null;
            var replaces = q.GetValueOrDefault("remplace");
            if (r.Method == HttpMethod.Get) return current is null ? new(HttpStatusCode.NotFound) : new(HttpStatusCode.OK) { Content = new ByteArrayContent(e.Content) };
            if (replaces != current) return new(HttpStatusCode.Conflict);
            if (r.Method == HttpMethod.Delete) Files.Remove(path);
            else Files[path] = (await r.Content!.ReadAsByteArrayAsync(ct), DateTimeOffset.UtcNow);
            return new(HttpStatusCode.NoContent);
        }
    }

    private sealed class Pc(string dir, Server server)
    {
        public string Root => dir;
        public string Decks => Path.Combine(dir, "decks");
        private readonly CloudSync _sync = new(new AccountClient("https://exemple.test", server), dir, Path.Combine(dir, "decks"));
        public void Write(string path, string text)
        {
            var f = Path.Combine(dir, path);
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, text);
        }
        public string? Read(string path) => File.Exists(Path.Combine(dir, path)) ? File.ReadAllText(Path.Combine(dir, path)) : null;
        public void Delete(string path) => File.Delete(Path.Combine(dir, path));
        public Task<SyncResult> Sync(string account = "A") => _sync.SyncAsync("J", account);
        /// <summary>Synchronise puis « redémarre » : ce qui a été reçu est appliqué.</summary>
        public async Task<SyncResult> SyncAndRestart() { var r = await Sync(); CloudSync.ApplyPending(Root, Decks); return r; }
    }

    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "spamdrafter-synchro-" + Guid.NewGuid().ToString("N"));
    private readonly Server _server = new();
    private readonly Pc _pc1, _pc2;
    private const string D1 = "decks/11111111-1111-1111-1111-111111111111.json";
    private const string Trash1 = "decks/corbeille/11111111-1111-1111-1111-111111111111.json";
    private const string D2 = "decks/22222222-2222-2222-2222-222222222222.json";
    private static string Deck(string name, int day) => $$"""{"Name":"{{name}}","ModifiedUtc":"2026-12-{{day:00}}T10:00:00Z"}""";

    public SynchroTests()
    {
        _pc1 = new(Path.Combine(_tmp, "pc1"), _server);
        _pc2 = new(Path.Combine(_tmp, "pc2"), _server);
    }

    public void Dispose() { try { Directory.Delete(_tmp, true); } catch (IOException) { } }

    [Fact]
    public async Task Un_PC_neuf_retrouve_tout_sans_ecraser_le_compte_avec_ses_reglages_par_defaut()
    {
        _pc1.Write("settings.json", """{"ElementTheme":"fire","WindowWidth":1000,"Presentation":{"ImagePath":"C:/moi.png","Blur":false}}""");
        _pc1.Write("collection.json", """{"Cards":{"a":3}}""");
        _pc1.Write("compte.json", "jeton");
        _pc1.Write(D1, Deck("Feu", 1));
        await _pc1.Sync();
        Assert.DoesNotContain("compte.json", _server.Files.Keys);
        var envoye = Encoding.UTF8.GetString(_server.Files["settings.json"].Content);
        Assert.DoesNotContain("WindowWidth", envoye);
        Assert.DoesNotContain("moi.png", envoye);

        _pc2.Write("settings.json", """{"ElementTheme":"default","WindowWidth":1500}""");
        var r = await _pc2.SyncAndRestart();
        Assert.Equal(3, r.Pending);
        Assert.Contains("fire", _pc2.Read("settings.json"));
        Assert.Contains("1500", _pc2.Read("settings.json"));                      // la fenêtre de ce PC reste
        Assert.Equal(Deck("Feu", 1), _pc2.Read(D1));
        Assert.Contains("default", _pc2.Read("avant-synchro/settings.json"));     // rien n'est perdu
        var apres = await _pc2.Sync();
        Assert.Equal((0, 0), (apres.Sent, apres.Pending));                        // plus rien à faire : pas de va-et-vient
        Assert.Equal((0, 0), ((await _pc1.Sync()).Sent, 0));
    }

    [Fact]
    public async Task Modification_envoyee_puis_recue_sur_l_autre_PC()
    {
        _pc1.Write(D1, Deck("Feu", 1));
        await _pc1.Sync();
        await _pc2.SyncAndRestart();
        _pc2.Write(D1, Deck("Feu 2", 2));
        Assert.Equal(1, (await _pc2.Sync()).Sent);
        await _pc1.SyncAndRestart();
        Assert.Equal(Deck("Feu 2", 2), _pc1.Read(D1));
    }

    [Fact]
    public async Task Deux_PC_modifient_le_meme_deck_le_plus_recent_gagne()
    {
        _pc1.Write(D1, Deck("Feu", 1));
        await _pc1.Sync();
        await _pc2.SyncAndRestart();
        _pc1.Write(D1, Deck("ancien", 2));
        _pc2.Write(D1, Deck("récent", 3));
        await _pc2.Sync();
        await _pc1.SyncAndRestart();
        Assert.Equal(Deck("récent", 3), _pc1.Read(D1));
        _pc1.Write(D1, Deck("encore plus récent", 5));
        _pc2.Write(D1, Deck("entre deux", 4));
        await _pc2.Sync();
        await _pc1.Sync();
        Assert.Contains("encore plus récent", Encoding.UTF8.GetString(_server.Files[D1].Content));
    }

    [Fact]
    public async Task Deck_d_un_seul_PC_jamais_efface_et_corbeille_suivie()
    {
        _pc1.Write(D1, Deck("Feu", 1));
        _pc2.Write(D2, Deck("Eau", 1));
        await _pc1.Sync();
        await _pc2.SyncAndRestart();
        await _pc1.SyncAndRestart();
        Assert.NotNull(_pc1.Read(D2));
        Assert.NotNull(_pc2.Read(D2));
        Assert.NotNull(_pc2.Read(D1));
        // Mis à la corbeille sur le PC 1 : il passe à la corbeille sur le PC 2 aussi.
        _pc1.Write(Trash1, _pc1.Read(D1)!);
        _pc1.Delete(D1);
        await _pc1.Sync();
        Assert.DoesNotContain(D1, _server.Files.Keys);
        await _pc2.SyncAndRestart();
        Assert.Null(_pc2.Read(D1));
        Assert.NotNull(_pc2.Read(Trash1));
    }

    [Fact]
    public async Task Dossier_perdu_ou_serveur_vide_rien_n_est_efface()
    {
        _pc1.Write(D1, Deck("Feu", 1));
        _pc1.Write("daily.json", "{}");
        await _pc1.Sync();
        Directory.Delete(_pc1.Decks, true);
        _pc1.Delete("daily.json");
        await _pc1.SyncAndRestart();
        Assert.NotNull(_pc1.Read(D1));
        Assert.NotNull(_pc1.Read("daily.json"));
        _server.Files.Clear();                       // compte supprimé puis recréé
        await _pc1.SyncAndRestart();
        Assert.NotNull(_pc1.Read(D1));
        Assert.Equal(2, _server.Files.Count);
    }

    [Fact]
    public async Task Collections_des_deux_PC_reunies()
    {
        string Org(string id, string name) => $$"""{"Collections":[{"Id":"{{id}}","Name":"{{name}}","DeckIds":[]}]}""";
        _pc1.Write("decks/organizer.sdo", Org("11111111-1111-1111-1111-111111111111", "Ranked"));
        await _pc1.Sync();
        _pc2.Write("decks/organizer.sdo", Org("22222222-2222-2222-2222-222222222222", "Fun"));
        await _pc2.SyncAndRestart();
        await _pc1.SyncAndRestart();
        foreach (var pc in new[] { _pc1, _pc2 })
        {
            Assert.Contains("Ranked", pc.Read("decks/organizer.sdo"));
            Assert.Contains("Fun", pc.Read("decks/organizer.sdo"));
        }
    }

    [Fact]
    public async Task Fichier_modifie_depuis_sa_reception_laisse_tel_quel()
    {
        _pc1.Write("collection.json", """{"v":1}""");
        await _pc1.Sync();
        await _pc2.SyncAndRestart();
        _pc1.Write("collection.json", """{"v":3}""");
        await _pc1.Sync();
        await _pc2.Sync();                          // reçu, pas encore appliqué
        _pc2.Write("collection.json", """{"v":2}""");
        CloudSync.ApplyPending(_pc2.Root, _pc2.Decks);
        Assert.Equal("""{"v":2}""", _pc2.Read("collection.json"));
    }

    [Fact]
    public async Task Reglages_par_defaut_reecrits_avant_le_redemarrage_d_un_PC_neuf_remplaces_quand_meme()
    {
        _pc1.Write("settings.json", """{"CardFrame":"multicolor"}""");
        await _pc1.Sync();
        await _pc2.Sync();                                                    // PC neuf : reçus avant tout réglage enregistré
        _pc2.Write("settings.json", """{"CardFrame":"rarity","WindowWidth":900}""");   // écrit à la fermeture
        CloudSync.ApplyPending(_pc2.Root, _pc2.Decks);
        Assert.Contains("multicolor", _pc2.Read("settings.json"));
        Assert.Contains("900", _pc2.Read("settings.json"));
        Assert.Equal((0, 0), ((await _pc2.Sync()).Sent, (await _pc2.Sync()).Pending));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, AccountCallStatus.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, AccountCallStatus.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError, AccountCallStatus.Error)]
    public async Task Refus_du_serveur_signale_sans_toucher_au_PC(HttpStatusCode code, AccountCallStatus attendu)
    {
        _pc1.Write("collection.json", "{}");
        _server.Fail = code;
        Assert.Equal(attendu, (await _pc1.Sync()).Status);
        Assert.Equal("{}", _pc1.Read("collection.json"));
    }
}
