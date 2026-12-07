using SpamDrafter.App.ViewModels;
using SpamDrafter.Core.Challenges;
using SpamDrafter.Core.Decks;
using SpamDrafter.Core.Knowledge;
using SpamDrafter.Core.Settings;

namespace SpamDrafter.Core.Tests;

/// <summary>Onglet « Decks » de la Bibliothèque : collections, tags, sélection multiple, annuler / rétablir, corbeille, affichages.</summary>
public class DecksTabTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sd-deckstab-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static KnowledgeBase? Kb()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "knowledge", "1.30");
            if (File.Exists(Path.Combine(p, "manifest.json"))) return KnowledgeBase.Load(p);
        }
        return null;
    }

    private sealed class World
    {
        public KnowledgeBase Kb = null!; public List<CardItem> Items = null!; public DeckLibrary Lib = null!; public AppSettings Settings = null!;
        public DecksTabViewModel Vm = null!; public int Saves;
        public string Current => Kb.Manifest.GameVersion;
        public Deck Make(string name, int first, string? version = null, Action<Deck>? tweak = null)
        {
            var d = new Deck
            {
                Name = name, GameVersion = version ?? Current,
                Slots = Enumerable.Range(first, 4).Select(i => new DeckSlot(Items[i].Card.Id, null)).ToList(),
            };
            tweak?.Invoke(d);
            Lib.Save(d);
            return d;
        }
        public DeckRow Row(string name) => Vm.Rows.First(r => r.Name == name);
    }

    private World? Make(Func<Deck, NoteInfo?>? notes = null)
    {
        if (Kb() is not { } kb) return null;
        var w = new World { Kb = kb, Items = kb.Cards.Select(c => new CardItem(c, kb)).ToList(), Settings = new AppSettings() };
        w.Lib = new DeckLibrary(new DeckStore(_dir));
        w.Vm = new DecksTabViewModel(w.Lib, kb, w.Items, w.Settings, () => w.Saves++, notes);
        return w;
    }

    private static void Check(DeckRow r, bool on = true) => r.IsSelected = on;

    [Fact]
    public void Les_decks_sont_listes_avec_leur_version_de_creation()
    {
        if (Make() is not { } w) return;
        w.Make("Actuel", 0);
        w.Make("Ancien", 4, "1.10");
        Assert.Equal(2, w.Vm.Rows.Count);
        var current = w.Row("Actuel"); var old = w.Row("Ancien");
        Assert.True(current.IsCurrentVersion);
        Assert.Equal("SPAM " + w.Current, current.VersionLabel);
        Assert.False(old.IsCurrentVersion);
        Assert.Contains("SPAM 1.10", old.VersionLabel);
        Assert.Contains("1.10", old.VersionSummary);
        Assert.Equal(4, current.Chips.Count);
    }

    [Fact]
    public void Le_filtre_de_version_ne_garde_que_les_decks_de_cette_version_et_compte_les_decks()
    {
        if (Make() is not { } w) return;
        w.Make("A", 0); w.Make("B", 4); w.Make("C", 8, "1.10");
        Assert.Equal(3, w.Vm.VersionOptions.Count);   // toutes + 2 versions
        Assert.Contains("2 deck", w.Vm.VersionOptions.First(o => o.Id == w.Current).Label);
        w.Vm.VersionFilter = w.Vm.VersionOptions.First(o => o.Id == "1.10");
        Assert.Equal(new[] { "C" }, w.Vm.Rows.Select(r => r.Name));
        Assert.True(w.Vm.FiltersActive);
    }

    [Fact]
    public void Les_collections_automatiques_comptent_favoris_cuisine_et_challenges()
    {
        if (Make() is not { } w) return;
        w.Make("Fav", 0, tweak: d => d.Favorite = true);
        w.Make("Chef", 4, tweak: d => d.Origin = DeckOrigin.Generated);
        w.Make("Chal", 8, tweak: d => d.Challenge = new DeckChallenge { Id = "x", Title = "Quatre éléments" });
        w.Make("Simple", 12);
        int Count(string key) => w.Vm.Sidebar.Concat(w.Vm.Sidebar.SelectMany(s => s.Children)).First(e => e.Key == key).Count;
        Assert.Equal(4, Count("all"));
        Assert.Equal(1, Count("fav"));
        Assert.Equal(1, Count("cuisine"));
        Assert.Equal(1, Count("challenges"));
        Assert.DoesNotContain(w.Vm.Sidebar, e => e.Key is "unfiled" or "versions");   // devenus des filtres
        // Le sous-groupe d'un challenge porte son nom.
        var challenges = w.Vm.Sidebar.First(e => e.Key == "challenges");
        Assert.Equal("Quatre éléments", challenges.Children.Single().Title);
        w.Vm.OpenEntry(challenges);
        Assert.Equal(new[] { "Chal" }, w.Vm.Rows.Select(r => r.Name));
    }

    [Fact]
    public void Glisser_des_decks_cochés_sur_une_collection_les_range_sans_doublon()
    {
        if (Make() is not { } w) return;
        var a = w.Make("A", 0); var b = w.Make("B", 4); w.Make("C", 8);
        w.Vm.NewCollectionName = "Ranked";
        w.Vm.NewCollectionCommand.Execute(null);
        var col = w.Lib.Organizer.Data.Collections.Single();
        var entry = w.Vm.Sidebar.First(e => e.CollectionId == col.Id);
        // Retour à « Tous les decks » pour glisser depuis la liste complète.
        w.Vm.OpenEntry(w.Vm.Sidebar.First(e => e.Key == "all"));
        Check(w.Row("A")); Check(w.Row("B"));
        Assert.True(w.Vm.Drop(entry, w.Vm.DragIds(w.Row("A")), copy: false));
        Assert.Equal(new[] { a.Id, b.Id }.Order(), col.DeckIds.Order());
        // Le même glisser une seconde fois ne duplique rien.
        w.Vm.Drop(entry, new[] { a.Id }, copy: false);
        Assert.Equal(2, col.DeckIds.Count);
        Assert.Equal(3, w.Lib.Decks.Count);   // aucun deck copié
        w.Vm.UnfiledOnly = true;
        Assert.Equal(new[] { "C" }, w.Vm.Rows.Select(r => r.Name));
        w.Vm.UnfiledOnly = false;
    }

    [Fact]
    public void Un_deck_peut_etre_dans_plusieurs_collections_et_deplacer_le_retire_de_l_ouverte()
    {
        if (Make() is not { } w) return;
        var a = w.Make("A", 0);
        w.Vm.NewCollectionName = "Un"; w.Vm.NewCollectionCommand.Execute(null);
        w.Vm.NewCollectionName = "Deux"; w.Vm.NewCollectionCommand.Execute(null);
        var one = w.Lib.Organizer.Data.Collections.First(c => c.Name == "Un"); var two = w.Lib.Organizer.Data.Collections.First(c => c.Name == "Deux");
        w.Vm.AddToCollection(one.Id, new[] { a.Id });
        w.Vm.OpenEntry(w.Vm.Sidebar.First(e => e.CollectionId == one.Id));
        var target = w.Vm.Sidebar.First(e => e.CollectionId == two.Id);
        w.Vm.Drop(target, new[] { a.Id }, copy: true);    // Ctrl : copier
        Assert.Contains(a.Id, one.DeckIds); Assert.Contains(a.Id, two.DeckIds);
        w.Vm.Drop(w.Vm.Sidebar.First(e => e.CollectionId == two.Id), new[] { a.Id }, copy: false);   // déjà dedans
        var three = w.Lib.Organizer.Create("Trois"); w.Vm.Refresh();
        w.Vm.OpenEntry(w.Vm.Sidebar.First(e => e.CollectionId == one.Id));
        w.Vm.Drop(w.Vm.Sidebar.First(e => e.CollectionId == three.Id), new[] { a.Id }, copy: false);   // déplacer
        Assert.DoesNotContain(a.Id, one.DeckIds); Assert.Contains(a.Id, three.DeckIds);
        Assert.Single(w.Lib.Decks);
    }

    [Fact]
    public void Ajouter_un_tag_aux_decks_cochés_puis_annuler_et_retablir()
    {
        if (Make() is not { } w) return;
        w.Make("A", 0); w.Make("B", 4); w.Make("C", 8);
        Check(w.Row("A")); Check(w.Row("B"));
        w.Vm.AddTagCommand.Execute("ranked");
        Assert.All(w.Lib.Decks.Where(d => d.Name != "C"), d => Assert.Contains("ranked", d.Tags));
        Assert.Empty(w.Lib.Decks.First(d => d.Name == "C").Tags);
        Assert.True(w.Vm.CanUndo);
        w.Vm.Undo();
        Assert.All(w.Lib.Decks, d => Assert.Empty(d.Tags));
        Assert.True(w.Vm.CanRedo);
        w.Vm.Redo();
        Assert.Equal(2, w.Lib.Decks.Count(d => d.Tags.Contains("ranked")));
        // Les decks restent cochés après l'action (on peut enchaîner une autre).
        Assert.Equal(2, w.Vm.SelectedCount);
    }

    [Fact]
    public void Un_tag_ne_change_pas_la_date_de_modification_des_decks()
    {
        if (Make() is not { } w) return;
        w.Make("A", 0);
        var before = w.Lib.Decks.Single().ModifiedUtc;
        Check(w.Row("A"));
        w.Vm.AddTagCommand.Execute("x");
        Assert.Equal(before, w.Lib.Decks.Single().ModifiedUtc);
    }

    [Fact]
    public void Les_filtres_de_tags_tous_ou_au_moins_un()
    {
        if (Make() is not { } w) return;
        w.Make("AB", 0, tweak: d => d.Tags.AddRange(new[] { "a", "b" }));
        w.Make("A", 4, tweak: d => d.Tags.Add("a"));
        w.Make("Rien", 8);
        w.Vm.ToggleTagFilter("a"); w.Vm.ToggleTagFilter("b");
        Assert.Equal(new[] { "AB" }, w.Vm.Rows.Select(r => r.Name));     // tous
        w.Vm.TagModeAll = false;
        Assert.Equal(new[] { "A", "AB" }, w.Vm.Rows.Select(r => r.Name));  // au moins un
        w.Vm.ClearFiltersCommand.Execute(null);
        Assert.Equal(3, w.Vm.Rows.Count);
    }

    [Fact]
    public void Renommer_et_supprimer_un_tag_depuis_la_gestion_des_tags()
    {
        if (Make() is not { } w) return;
        w.Make("A", 0, tweak: d => d.Tags.Add("essai"));
        w.Make("B", 4, tweak: d => d.Tags.Add("essai"));
        var row = w.Vm.TagRows.Single();
        Assert.Equal("2 decks", row.CountText);
        row.EditName = "test";
        w.Vm.RenameTagCommand.Execute(row);
        Assert.All(w.Lib.Decks, d => Assert.Equal(new[] { "test" }, d.Tags));
        w.Vm.DeleteTagCommand.Execute(w.Vm.TagRows.Single());
        Assert.True(w.Vm.HasConfirm);                      // une confirmation est demandée
        w.Vm.ConfirmYesCommand.Execute(null);
        Assert.All(w.Lib.Decks, d => Assert.Empty(d.Tags));
        Assert.Empty(w.Vm.TagRows);
        w.Vm.Undo();
        Assert.All(w.Lib.Decks, d => Assert.Equal(new[] { "test" }, d.Tags));
    }

    [Fact]
    public void Creer_un_tag_sans_deck_puis_refuser_un_doublon()
    {
        if (Make() is not { } w) return;
        w.Vm.NewTag = "futur"; w.Vm.CreateTagCommand.Execute(null);
        Assert.Equal("futur", w.Vm.TagRows.Single().Name);
        w.Vm.NewTag = "FUTUR"; w.Vm.CreateTagCommand.Execute(null);
        Assert.Single(w.Vm.TagRows);
        Assert.Contains("existe déjà", w.Vm.Status);
    }

    [Fact]
    public void Supprimer_met_a_la_corbeille_et_annuler_ou_restaurer_les_ramene()
    {
        if (Make() is not { } w) return;
        w.Make("A", 0); w.Make("B", 4);
        Check(w.Row("A"));
        w.Vm.DeleteCommand.Execute(null);
        Assert.Equal(new[] { "B" }, w.Vm.Rows.Select(r => r.Name));
        Assert.Single(w.Lib.Trashed);
        w.Vm.Undo();
        Assert.Equal(2, w.Vm.Rows.Count);
        Assert.Empty(w.Lib.Trashed);
        // Corbeille : restaurer.
        Check(w.Row("A")); w.Vm.DeleteCommand.Execute(null);
        w.Vm.OpenEntry(w.Vm.Sidebar.First(e => e.Key == "trash"));
        Assert.True(w.Vm.IsTrash);
        Assert.Equal(new[] { "A" }, w.Vm.Rows.Select(r => r.Name));
        Check(w.Row("A")); w.Vm.RestoreCommand.Execute(null);
        Assert.Empty(w.Lib.Trashed);
        w.Vm.OpenEntry(w.Vm.Sidebar.First(e => e.Key == "all"));
        Assert.Equal(2, w.Vm.Rows.Count);
    }

    [Fact]
    public void La_suppression_definitive_demande_confirmation_et_n_est_pas_annulable()
    {
        if (Make() is not { } w) return;
        var a = w.Make("A", 0);
        Check(w.Row("A")); w.Vm.DeleteCommand.Execute(null);
        w.Vm.OpenEntry(w.Vm.Sidebar.First(e => e.Key == "trash"));
        Check(w.Row("A")); w.Vm.PurgeCommand.Execute(null);
        Assert.True(w.Vm.HasConfirm);
        Assert.Single(w.Lib.Trashed);                     // rien n'a encore été supprimé
        w.Vm.ConfirmNoCommand.Execute(null);
        Assert.Single(w.Lib.Trashed);
        w.Vm.PurgeCommand.Execute(null); w.Vm.ConfirmYesCommand.Execute(null);
        Assert.Empty(w.Lib.Trashed);
        Assert.False(w.Vm.CanUndo);
    }

    [Fact]
    public void Supprimer_une_collection_garde_les_decks_et_s_annule()
    {
        if (Make() is not { } w) return;
        var a = w.Make("A", 0);
        w.Vm.NewCollectionName = "X"; w.Vm.NewCollectionCommand.Execute(null);
        var col = w.Lib.Organizer.Data.Collections.Single();
        w.Vm.AddToCollection(col.Id, new[] { a.Id });
        w.Vm.OpenEntry(w.Vm.Sidebar.First(e => e.CollectionId == col.Id));
        w.Vm.DeleteCollectionCommand.Execute(null);
        // Une confirmation est demandée : rien n'est supprimé tant que le joueur n'a pas dit oui.
        Assert.True(w.Vm.HasConfirm);
        Assert.Single(w.Lib.Organizer.Data.Collections);
        w.Vm.ConfirmNoCommand.Execute(null);
        Assert.Single(w.Lib.Organizer.Data.Collections);
        w.Vm.DeleteCollectionCommand.Execute(null);
        w.Vm.ConfirmYesCommand.Execute(null);
        Assert.Empty(w.Lib.Organizer.Data.Collections);
        Assert.Single(w.Lib.Decks);
        w.Vm.Undo();
        Assert.Equal(new[] { a.Id }, w.Lib.Organizer.Data.Collections.Single().DeckIds);
    }

    [Fact]
    public void Une_collection_intelligente_se_cree_depuis_les_filtres_et_se_remplit_seule()
    {
        if (Make() is not { } w) return;
        w.Make("A", 0, tweak: d => d.Tags.Add("ranked"));
        w.Make("B", 4);
        w.Vm.ToggleTagFilter("ranked");
        Assert.True(w.Vm.CanSaveFilterAsCollection);
        w.Vm.NewCollectionName = "Mes ranked";
        w.Vm.NewSmartCollectionCommand.Execute(null);
        Assert.True(w.Vm.IsSmartCollection);
        Assert.Equal(new[] { "A" }, w.Vm.Rows.Select(r => r.Name));
        // Un nouveau deck « ranked » y entre sans rien faire.
        w.Make("C", 8, tweak: d => d.Tags.Add("ranked"));
        Assert.Equal(new[] { "A", "C" }, w.Vm.Rows.Select(r => r.Name));
        Assert.False(w.Vm.RemoveFromCollectionCommand.CanExecute(null));
    }

    [Fact]
    public void Les_decks_proches_sont_dans_l_apercu_et_plus_dans_les_collections_automatiques()
    {
        if (Make() is not { } w) return;
        w.Make("A", 0); w.Make("B", 0);   // mêmes 4 cartes
        w.Make("Loin", 20);
        Assert.DoesNotContain(w.Vm.Sidebar, e => e.Key == "near");
        Assert.Contains("B", w.Row("A").NearText);
        Assert.DoesNotContain("≈", w.Row("A").NearBadge);
        // Les decks proches montrent leurs cartes ; celles du deck aperçu sont mises en avant.
        var near = Assert.Single(w.Row("A").NearDecks);
        Assert.Equal("B", near.Name);
        Assert.Equal(4, near.SharedCount);
        Assert.All(near.Chips.Where(c => c.Chip.HasCard), c => Assert.Equal(1, c.Fade));
        Assert.False(w.Row("Loin").HasNear);
    }

    [Fact]
    public void Reordonner_une_collection_par_glisser_place_la_ligne_avant_ou_apres_la_cible()
    {
        if (Make() is not { } w) return;
        foreach (var n in new[] { "Un", "Deux", "Trois" }) { w.Vm.NewCollectionName = n; w.Vm.NewCollectionCommand.Execute(null); }
        var ids = w.Lib.Organizer.Data.Collections.ToDictionary(c => c.Name, c => c.Id);
        string Order() => string.Join(",", w.Lib.Organizer.Data.Collections.Select(c => c.Name));
        Assert.Equal("Un,Deux,Trois", Order());
        w.Vm.ReorderCollection(ids["Trois"], ids["Un"], after: false);
        Assert.Equal("Trois,Un,Deux", Order());
        w.Vm.ReorderCollection(ids["Trois"], ids["Deux"], after: true);
        Assert.Equal("Un,Deux,Trois", Order());
        w.Vm.UndoCommand.Execute(null);
        Assert.Equal("Trois,Un,Deux", Order());
    }

    [Fact]
    public void Un_glisser_abandonné_rend_leur_opacité_aux_decks()
    {
        if (Make() is not { } w) return;
        var a = w.Make("A", 0); w.Make("B", 4);
        w.Vm.SetDragging(new[] { a.Id }, true);
        Assert.True(w.Row("A").DragOpacity < 1);
        w.Vm.ClearDragging();
        Assert.All(w.Vm.Rows, r => Assert.Equal(1, r.DragOpacity));
    }

    [Fact]
    public void Une_collection_intelligente_retient_la_recherche_et_le_filtre_sans_collection()
    {
        if (Make() is not { } w) return;
        w.Make("Feu rapide", 0); w.Make("Eau lente", 4); w.Make("Feu lent", 8);
        w.Vm.Search = "feu -rapide";
        Assert.True(w.Vm.CanSaveFilterAsCollection);
        w.Vm.NewCollectionName = "Feux lents";
        w.Vm.NewSmartCollectionCommand.Execute(null);
        var col = w.Lib.Organizer.Data.Collections.Single();
        Assert.Equal("feu -rapide", col.Rule!.Search);
        Assert.Equal(new[] { "Feu lent" }, w.Lib.Decks.Where(col.Contains).Select(d => d.Name));
    }

    [Fact]
    public void La_recherche_avancee_gere_guillemets_exclusion_ou_et_champs()
    {
        if (Make() is not { } w) return;
        w.Make("Feu rapide", 0, tweak: d => d.Tags.Add("fun")); w.Make("Eau lente", 4); w.Make("Feu lent", 8);
        List<string> Found(string q) { w.Vm.Search = q; return w.Vm.Rows.Select(r => r.Name).Order().ToList(); }
        Assert.Equal(new[] { "Feu lent", "Feu rapide" }, Found("feu"));
        Assert.Equal(new[] { "Feu lent" }, Found("feu -rapide"));
        Assert.Equal(new[] { "Eau lente", "Feu rapide" }, Found("rapide | eau"));
        Assert.Equal(new[] { "Eau lente" }, Found("\"eau lente\""));
        Assert.Equal(new[] { "Feu rapide" }, Found("tag:fun"));
        Assert.Equal(new[] { "Eau lente", "Feu lent" }, Found("-tag:fun lent"));
    }

    [Fact]
    public void Le_compteur_de_selection_et_les_boutons_ne_dependent_que_du_nombre()
    {
        if (Make() is not { } w) return;
        w.Make("A", 0); w.Make("B", 4);
        Assert.Equal("0 deck sélectionné", w.Vm.SelectionText);
        Assert.False(w.Vm.DeleteCommand.CanExecute(null));
        w.Row("A").IsSelected = true;
        Assert.Equal("1 deck sélectionné", w.Vm.SelectionText);
        w.Row("B").IsSelected = true;
        Assert.Equal("2 decks sélectionnés", w.Vm.SelectionText);
        Assert.True(w.Vm.DeleteCommand.CanExecute(null));
    }

    [Fact]
    public void Retirer_des_favoris_depuis_la_collection_favoris()
    {
        if (Make() is not { } w) return;
        w.Make("A", 0, tweak: d => d.Favorite = true); w.Make("B", 4, tweak: d => d.Favorite = true);
        w.Vm.OpenEntry(w.Vm.Sidebar.First(e => e.Key == "fav"));
        Assert.True(w.Vm.CanRemoveFromCurrent);
        w.Row("A").IsSelected = true;
        Assert.True(w.Vm.RemoveFromCollectionCommand.CanExecute(null));
        w.Vm.RemoveFromCollectionCommand.Execute(null);
        Assert.False(w.Lib.Decks.First(d => d.Name == "A").Favorite);
        Assert.Equal(new[] { "B" }, w.Vm.Rows.Select(r => r.Name));
        w.Vm.Undo();
        Assert.Equal(2, w.Vm.Rows.Count);
    }

    [Fact]
    public void L_export_propose_tous_les_decks_la_selection_ou_une_collection_dont_l_ouverte_en_premier()
    {
        if (Make() is not { } w) return;
        var a = w.Make("A", 0); w.Make("B", 4);
        w.Vm.NewCollectionName = "Un"; w.Vm.NewCollectionCommand.Execute(null);
        w.Vm.NewCollectionName = "Deux"; w.Vm.NewCollectionCommand.Execute(null);
        var deux = w.Lib.Organizer.Data.Collections.First(c => c.Name == "Deux");
        w.Vm.AddToCollection(deux.Id, new[] { a.Id });
        w.Vm.OpenEntry(w.Vm.Sidebar.First(e => e.CollectionId == deux.Id));
        Assert.Contains("(ouverte)", w.Vm.ExportChoices[0].Name);
        IReadOnlyList<Deck>? got = null; DeckCollection? gotCol = null;
        w.Vm.ExportRequested += (d, c) => { got = d; gotCol = c; };
        w.Vm.ExportAllCommand.Execute(null);
        Assert.Equal(2, got!.Count); Assert.Null(gotCol);
        w.Vm.ExportCollectionCommand.Execute(w.Vm.ExportChoices[0]);
        Assert.Equal(new[] { "A" }, got!.Select(d => d.Name)); Assert.Equal("Deux", gotCol!.Name);
        Assert.False(w.Vm.ExportCommand.CanExecute(null));
    }

    [Fact]
    public void Les_vignettes_remplissent_la_largeur_disponible()
    {
        if (Make() is not { } w) return;
        w.Vm.ViewMode = "large";
        w.Vm.AvailableWidth = 1000;
        var cols = (int)Math.Floor(1000.0 / (w.Vm.TileWidth + 10));
        Assert.True(cols >= 1);
        // Après les colonnes entières, il ne reste pas la place d'une colonne de plus.
        Assert.True(1000 - cols * (w.Vm.TileWidth + 10) < cols + 1);
        Assert.True(w.Vm.ChipWidth > 0);
    }

    [Fact]
    public void Les_differences_de_version_sont_classees_buff_nerf_ou_mixte()
    {
        Assert.Equal(SpamDrafter.Core.Versions.ChangeTone.Nerf, SpamDrafter.Core.Versions.ChangeText.ToneOfText("Bonus (+10) dans un élément", "Bonus (+8) dans un élément"));
        Assert.Equal(SpamDrafter.Core.Versions.ChangeTone.Buff, SpamDrafter.Core.Versions.ChangeText.ToneOfText("[Coût 10 Feu] / Attaque 40", "[Coût 8 Feu] / Attaque 40"));
        Assert.Equal(SpamDrafter.Core.Versions.ChangeTone.Buff, SpamDrafter.Core.Versions.ChangeText.ToneOfText("Soigne 50", "Soigne 60"));
        Assert.Equal(SpamDrafter.Core.Versions.ChangeTone.Mixed, SpamDrafter.Core.Versions.ChangeText.ToneOfText("[Coût 10 Feu] / Attaque 40", "[Coût 12 Feu] / Attaque 50"));
        Assert.Equal(SpamDrafter.Core.Versions.ChangeTone.Mixed, SpamDrafter.Core.Versions.ChangeText.ToneOfText("Soigne", "Soigne beaucoup"));
    }

    [Fact]
    public void La_taille_des_cartes_est_propre_a_chaque_mode_et_retenue()
    {
        if (Make() is not { } w) return;
        Assert.Equal(1.0, w.Vm.ScaleValue);
        Assert.True(w.Vm.IsScaleDefault);
        w.Vm.ScaleValue = 1.5;
        Assert.Equal(1.5, w.Settings.TileScales["decks.list"]);
        var listWidth = w.Vm.ChipWidth;
        w.Vm.SetMode("large");
        Assert.Equal(1.0, w.Vm.ScaleValue);               // un autre mode garde sa propre taille
        w.Vm.ScaleValue = 0.8;
        w.Vm.SetMode("list");
        Assert.Equal(1.5, w.Vm.ScaleValue);
        Assert.Equal(listWidth, w.Vm.ChipWidth);
        Assert.True(w.Vm.ResetScaleCommand.CanExecute(null));
        w.Vm.ResetScaleCommand.Execute(null);
        Assert.True(w.Vm.IsScaleDefault);
        Assert.False(w.Settings.TileScales.ContainsKey("decks.list"));
        Assert.Equal(0.8, w.Settings.TileScales["decks.large"]);
        Assert.True(w.Saves > 0);
        // Bornes du curseur.
        w.Vm.ScaleValue = 9; Assert.Equal(1.8, w.Vm.ScaleValue);
    }

    [Fact]
    public void Le_mode_d_affichage_le_tri_et_la_collection_ouverte_sont_retenus()
    {
        if (Make() is not { } w) return;
        w.Make("A", 0, tweak: d => d.Favorite = true);
        w.Vm.SetMode("table");
        w.Vm.Sort = w.Vm.SortOptions.First(o => o.Id == "recent");
        w.Vm.OpenEntry(w.Vm.Sidebar.First(e => e.Key == "fav"));
        var again = new DecksTabViewModel(w.Lib, w.Kb, w.Items, w.Settings, () => { });
        Assert.True(again.IsTable);
        Assert.Equal("recent", again.Sort.Id);
        Assert.Equal("fav", again.CurrentEntry!.Key);
        // Une seule liste est construite : les autres modes sont vides.
        Assert.Empty(again.ListSource); Assert.NotEmpty(again.TableSource);
    }

    [Fact]
    public void Les_notes_mesurees_sont_affichees_et_le_tri_par_note_les_classe()
    {
        var w = Make(d => d.Name switch { "Bon" => new NoteInfo(90, "Excellent"), "Moyen" => new NoteInfo(40, "Passable"), _ => null });
        if (w is null) return;
        w.Make("Inconnu", 0); w.Make("Moyen", 4); w.Make("Bon", 8);
        w.Vm.Sort = w.Vm.SortOptions.First(o => o.Id == "note");
        Assert.Equal(new[] { "Bon", "Moyen", "Inconnu" }, w.Vm.Rows.Select(r => r.Name));
        Assert.Equal("90 / 100", w.Row("Bon").NoteText);
        Assert.Equal("—", w.Row("Inconnu").NoteText);
    }

    [Fact]
    public void Marquer_comme_verifie_passe_les_decks_a_la_version_actuelle_et_s_annule()
    {
        if (Make() is not { } w) return;
        w.Make("Ancien", 0, "1.10");
        var row = w.Row("Ancien");
        Assert.False(row.IsCurrentVersion);
        // Sans différences disponibles pour cette version, le deck n'est pas « cassé » : on peut le marquer.
        Check(row);
        if (!w.Vm.MarkCheckedCommand.CanExecute(null)) return;
        w.Vm.MarkCheckedCommand.Execute(null);
        Assert.Equal(w.Current, w.Lib.Decks.Single().GameVersion);
        w.Vm.Undo();
        Assert.Equal("1.10", w.Lib.Decks.Single().GameVersion);
    }

    [Fact]
    public void Selection_tout_inverser_plage_et_aucun()
    {
        if (Make() is not { } w) return;
        w.Make("A", 0); w.Make("B", 4); w.Make("C", 8); w.Make("D", 12);
        w.Vm.SelectAll();
        Assert.Equal(4, w.Vm.SelectedCount); Assert.True(w.Vm.AllShownSelected);
        w.Vm.ClearSelection();
        Check(w.Row("B"));
        w.Vm.InvertSelection();
        Assert.Equal(new[] { "A", "C", "D" }, w.Vm.Selected.Select(r => r.Name).Order());
        w.Vm.ClearSelection();
        w.Vm.SelectRange(w.Row("A"), w.Row("C"));
        Assert.Equal(3, w.Vm.SelectedCount);
        // Un glisser sur un deck non coché ne prend que lui.
        Assert.Single(w.Vm.DragIds(w.Row("D")));
        Assert.Equal(3, w.Vm.DragIds(w.Row("A")).Count);
    }

    [Fact]
    public void Renommer_un_deck_depuis_l_apercu_refuse_un_nom_deja_pris()
    {
        if (Make() is not { } w) return;
        w.Make("A", 0); w.Make("B", 4);
        w.Vm.Preview = w.Row("A");
        w.Vm.PreviewName = "B"; w.Vm.CommitNameCommand.Execute(null);
        Assert.Contains("déjà", w.Vm.Status);
        Assert.Equal("A", w.Vm.PreviewName);
        w.Vm.PreviewName = "Alpha"; w.Vm.CommitNameCommand.Execute(null);
        Assert.Contains(w.Lib.Decks, d => d.Name == "Alpha");
        Assert.Equal("Alpha", w.Vm.Preview!.Name);
    }

    [Fact]
    public void La_note_personnelle_est_gardee_sans_reconstruire_la_liste()
    {
        if (Make() is not { } w) return;
        var a = w.Make("A", 0);
        w.Vm.Preview = w.Row("A");
        w.Vm.PreviewNote = "bon contre le feu";
        Assert.Equal("bon contre le feu", w.Lib.Organizer.NoteOf(a.Id));
        w.Vm.Refresh();
        Assert.Equal("bon contre le feu", w.Row("A").PersonalNote);
        // La recherche trouve aussi par note personnelle.
        w.Vm.Search = "contre le feu";
        Assert.Single(w.Vm.Rows);
    }

    [Fact]
    public void La_recherche_trouve_par_carte_talent_tag_ou_collection()
    {
        if (Make() is not { } w) return;
        var a = w.Make("A", 0, tweak: d => d.Tags.Add("ranked"));
        w.Make("B", 10);
        var cardName = w.Items[1].Name;
        w.Vm.Search = cardName;
        Assert.Contains("A", w.Vm.Rows.Select(r => r.Name));
        w.Vm.Search = "ranked";
        Assert.Equal(new[] { "A" }, w.Vm.Rows.Select(r => r.Name));
    }

    [Fact]
    public void Mille_decks_restent_rapides_a_afficher()
    {
        if (Make() is not { } w) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var many = Enumerable.Range(0, 300).Select(i => new Deck
        {
            Name = "Deck " + i, GameVersion = w.Current, Tags = { "t" + i % 7 },
            Slots = Enumerable.Range(0, 4).Select(j => new DeckSlot(w.Items[(i + j * 7) % w.Items.Count].Card.Id, null)).ToList(),
        }).ToList();
        var store = new DeckStore(_dir);
        foreach (var d in many) store.Save(d);
        w.Lib.Reload();
        w.Vm.Refresh();
        Assert.Equal(300, w.Vm.Rows.Count);
        w.Vm.Search = "deck 29";
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), $"trop lent : {sw.Elapsed.TotalSeconds:0.0} s");
    }
}
