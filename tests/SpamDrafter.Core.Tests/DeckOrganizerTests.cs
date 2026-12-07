using SpamDrafter.App.ViewModels;
using SpamDrafter.Core.Decks;

namespace SpamDrafter.Core.Tests;

/// <summary>Collections, tags, corbeille et sauvegarde de l'onglet « Decks » de la Bibliothèque.</summary>
public class DeckOrganizerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sd-organizer-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static Deck MakeDeck(string name, params string[] cards) => new()
    {
        Name = name, GameVersion = "1.32", Slots = cards.Select(c => new DeckSlot(c, null)).ToList(),
    };

    private DeckLibrary NewLibrary() => new(new DeckStore(_dir));

    [Fact]
    public void Un_deck_peut_etre_dans_plusieurs_collections_sans_copie()
    {
        var lib = NewLibrary();
        var d = MakeDeck("A", "c1", "c2");
        lib.Save(d);
        var o = lib.Organizer;
        var c1 = o.Create("Ranked"); var c2 = o.Create("Essais");
        Assert.Equal(1, o.Add(c1.Id, new[] { d.Id }));
        Assert.Equal(1, o.Add(c2.Id, new[] { d.Id }));
        Assert.Equal(0, o.Add(c1.Id, new[] { d.Id }));   // déjà présent : pas de doublon
        Assert.Single(lib.Decks);
        Assert.Equal(2, o.CollectionsOf(lib.Decks[0]).Count());
    }

    [Fact]
    public void Supprimer_une_collection_ne_supprime_aucun_deck()
    {
        var lib = NewLibrary();
        var d = MakeDeck("A", "c1"); lib.Save(d);
        var c = lib.Organizer.Create("X"); lib.Organizer.Add(c.Id, new[] { d.Id });
        lib.Organizer.Delete(c.Id);
        Assert.Single(lib.Decks);
        Assert.Empty(lib.Organizer.Data.Collections);
    }

    [Fact]
    public void Les_noms_de_collections_sont_uniques()
    {
        var o = new DeckOrganizer();
        o.Create("Ranked"); var b = o.Create("ranked");
        Assert.Equal("ranked (2)", b.Name);
    }

    [Fact]
    public void Les_collections_sont_gardees_dans_un_fichier_separe()
    {
        var lib = NewLibrary();
        var d = MakeDeck("A", "c1"); lib.Save(d);
        var c = lib.Organizer.Create("Mes favoris"); lib.Organizer.Add(c.Id, new[] { d.Id });
        lib.Organizer.SetNote(d.Id, "bon contre le feu");
        lib.SaveOrganizer();
        var again = NewLibrary();
        Assert.Equal("Mes favoris", again.Organizer.Data.Collections.Single().Name);
        Assert.Equal("bon contre le feu", again.Organizer.NoteOf(d.Id));
        Assert.DoesNotContain("Mes favoris", File.ReadAllText(Directory.GetFiles(_dir, d.Id + ".json").Single()));
    }

    [Fact]
    public void Un_fichier_de_collections_illisible_donne_des_donnees_vides()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, DeckOrganizer.FileName), "{ pas du json");
        Assert.Empty(NewLibrary().Organizer.Data.Collections);
    }

    [Fact]
    public void La_collection_intelligente_se_remplit_toute_seule()
    {
        var o = new DeckOrganizer();
        var smart = o.Create("Ranked feu", new SmartRule { TagsAll = { "ranked" }, CardIds = { "c1" } });
        var a = MakeDeck("A", "c1", "c2"); a.Tags.Add("Ranked");
        var b = MakeDeck("B", "c2"); b.Tags.Add("ranked");
        var c = MakeDeck("C", "c1");
        Assert.True(smart.Contains(a));
        Assert.False(smart.Contains(b));
        Assert.False(smart.Contains(c));
        Assert.Equal(0, o.Add(smart.Id, new[] { c.Id }));   // on ne range pas à la main dans une collection intelligente
    }

    [Fact]
    public void Une_regle_vide_ne_prend_aucun_deck()
    {
        Assert.False(new SmartRule().Matches(MakeDeck("A", "c1")));
    }

    [Fact]
    public void Renommer_un_tag_le_change_sur_tous_les_decks_et_fusionne_avec_un_tag_existant()
    {
        var o = new DeckOrganizer();
        var a = MakeDeck("A", "c1"); a.Tags.AddRange(new[] { "essai", "ranked" });
        var b = MakeDeck("B", "c1"); b.Tags.Add("essai");
        var c = MakeDeck("C", "c1");
        o.SetTagColor("essai", "#ff0000");
        var changed = DeckTags.Rename(new[] { a, b, c }, o.Data, "essai", "Test");
        Assert.Equal(2, changed.Count);
        Assert.Contains("Test", b.Tags); Assert.DoesNotContain("essai", a.Tags);
        Assert.Equal("#ff0000", o.TagColor("Test"));
        // Fusion : « Test » renommé en « ranked » ne laisse pas deux fois le même tag sur le deck A.
        DeckTags.Rename(new[] { a, b, c }, o.Data, "Test", "RANKED");
        Assert.Single(a.Tags);
        Assert.Equal(new[] { "RANKED" }, b.Tags);
    }

    [Fact]
    public void Supprimer_un_tag_le_retire_partout_y_compris_des_regles()
    {
        var o = new DeckOrganizer();
        var smart = o.Create("S", new SmartRule { TagsAll = { "x" }, Origin = "manual" });
        var a = MakeDeck("A", "c1"); a.Tags.Add("x");
        var changed = DeckTags.Delete(new[] { a }, o.Data, "X");
        Assert.Single(changed);
        Assert.Empty(a.Tags);
        Assert.Empty(smart.Rule!.TagsAll);
    }

    [Fact]
    public void Ajouter_un_tag_ne_cree_pas_de_doublon_et_nettoie_le_nom()
    {
        var a = MakeDeck("A", "c1"); a.Tags.Add("ranked");
        var b = MakeDeck("B", "c1");
        var changed = DeckTags.Add(new[] { a, b }, "# Ranked, ");
        Assert.Equal(new[] { b }, changed);
        Assert.Equal("Ranked", b.Tags.Single());
    }

    [Fact]
    public void Un_tag_cree_sans_deck_existe_dans_la_liste()
    {
        var o = new DeckOrganizer();
        Assert.True(DeckTags.Create(Array.Empty<Deck>(), o.Data, "futur"));
        Assert.False(DeckTags.Create(Array.Empty<Deck>(), o.Data, "FUTUR"));
        Assert.Equal(new[] { "futur" }, DeckTags.All(Array.Empty<Deck>(), o.Data));
    }

    [Fact]
    public void Changer_un_tag_ne_change_pas_la_date_de_modification()
    {
        var lib = NewLibrary();
        var d = MakeDeck("A", "c1"); lib.Save(d);
        var before = lib.Decks.Single().ModifiedUtc;
        var loaded = lib.Decks.Single();
        DeckTags.Add(new[] { loaded }, "ranked");
        lib.SaveQuiet(new[] { loaded });
        Assert.Equal(before, lib.Decks.Single().ModifiedUtc);
        Assert.Equal("ranked", lib.Decks.Single().Tags.Single());
    }

    [Fact]
    public void Supprimer_met_a_la_corbeille_et_on_peut_restaurer()
    {
        var lib = NewLibrary();
        var d = MakeDeck("A", "c1"); lib.Save(d);
        lib.Delete(d.Id);
        Assert.Empty(lib.Decks);
        Assert.Single(lib.Trashed);
        lib.RestoreFromTrash(new[] { d.Id });
        Assert.Single(lib.Decks);
        Assert.Empty(lib.Trashed);
    }

    [Fact]
    public void Vider_la_corbeille_supprime_pour_de_bon_et_oublie_les_collections()
    {
        var lib = NewLibrary();
        var d = MakeDeck("A", "c1"); lib.Save(d);
        var c = lib.Organizer.Create("X"); lib.Organizer.Add(c.Id, new[] { d.Id });
        lib.Delete(d.Id);
        lib.PurgeFromTrash(new[] { d.Id });
        Assert.Empty(lib.Trashed);
        Assert.Empty(lib.Organizer.Data.Collections.Single().DeckIds);
    }

    [Fact]
    public void La_corbeille_se_vide_toute_seule_apres_30_jours()
    {
        var store = new DeckStore(_dir);
        var d = MakeDeck("A", "c1"); store.Save(d);
        store.Trash(d.Id);
        Assert.Equal(0, store.PurgeOlderThan(TimeSpan.FromDays(30), DateTime.UtcNow.AddDays(10)));
        Assert.Equal(1, store.PurgeOlderThan(TimeSpan.FromDays(30), DateTime.UtcNow.AddDays(31)));
        Assert.Empty(store.LoadTrash());
    }

    [Fact]
    public void La_corbeille_n_est_pas_lue_comme_des_decks_et_pas_sauvegardee()
    {
        var lib = NewLibrary();
        var d = MakeDeck("A", "c1"); lib.Save(d);
        var e = MakeDeck("B", "c2"); lib.Save(e);
        lib.Delete(d.Id);
        var zip = Path.Combine(_dir, "b.zip");
        Assert.Equal(1, lib.BackupTo(zip));
        Assert.Single(NewLibrary().Decks);
    }

    [Fact]
    public void La_sauvegarde_garde_les_collections_et_la_restauration_les_fusionne()
    {
        var lib = NewLibrary();
        var d = MakeDeck("A", "c1"); lib.Save(d);
        var c = lib.Organizer.Create("Ranked"); lib.Organizer.Add(c.Id, new[] { d.Id }); lib.SaveOrganizer();
        var zip = Path.Combine(Path.GetTempPath(), "sd-bk-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            lib.BackupTo(zip);
            var other = Path.Combine(_dir, "autre");
            var lib2 = new DeckLibrary(new DeckStore(other));
            var r = lib2.RestoreFrom(zip);
            Assert.Equal(1, r.Added);
            var again = new DeckLibrary(new DeckStore(other));
            Assert.Equal("Ranked", again.Organizer.Data.Collections.Single().Name);
            Assert.Equal(d.Id, again.Organizer.Data.Collections.Single().DeckIds.Single());
        }
        finally { File.Delete(zip); }
    }

    [Fact]
    public void L_export_d_une_selection_recree_la_collection_chez_l_autre_joueur()
    {
        var a = MakeDeck("A", "c1"); var b = MakeDeck("B", "c2");
        var col = new DeckCollection { Name = "Pour Léo", DeckIds = { a.Id, b.Id } };
        var zip = Path.Combine(Path.GetTempPath(), "sd-ex-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            Assert.Equal(1, DeckBackup.CreateFor(new[] { a }, col, zip));
            var lib = new DeckLibrary(new DeckStore(Path.Combine(_dir, "ami")));
            Assert.Equal(1, lib.RestoreFrom(zip).Added);
            var again = new DeckLibrary(new DeckStore(Path.Combine(_dir, "ami")));
            Assert.Equal("Pour Léo", again.Organizer.Data.Collections.Single().Name);
            Assert.Equal(new[] { a.Id }, again.Organizer.Data.Collections.Single().DeckIds);
        }
        finally { File.Delete(zip); }
    }

    [Fact]
    public void Les_decks_proches_partagent_au_moins_trois_cartes()
    {
        var a = MakeDeck("A", "1", "2", "3", "4");
        var b = MakeDeck("B", "1", "2", "3", "9");
        var c = MakeDeck("C", "1", "2", "8", "7");
        var near = DeckSimilarity.Near(new[] { a, b, c });
        Assert.Equal(new[] { b }, near[a.Id]);
        Assert.False(near.ContainsKey(c.Id));
    }
}
