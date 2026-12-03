using SpamDrafter.Engines.Evaluation;
using SpamDrafter.Engines.Meta;
using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>Phase R2 (D-112) : fiches des cartes, rôles, profils des Tox.</summary>
public class FichesCartesToxTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly Lazy<(SimKnowledge Kb, List<IReadOnlyList<DuelSlot>> Meta)?> Data = new(() =>
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "knowledge", "1.31");
            if (!File.Exists(Path.Combine(p, "manifest.json")) || !File.Exists(SyntheticMeta.DefaultPath(p))) continue;
            var kb = SimKnowledge.Load(p);
            return (kb, SyntheticMeta.Load(SyntheticMeta.DefaultPath(p), kb).Select(m => (IReadOnlyList<DuelSlot>)m.Deck).ToList());
        }
        return null;
    });

    private static CardDef ByName(SimKnowledge kb, string sanitized) => kb.Cards.First(c => c.SanitizedName.StartsWith(sanitized, StringComparison.Ordinal));

    [Fact]
    public void Chaque_carte_et_chaque_talent_a_une_fiche_lisible()
    {
        if (Data.Value is not { } w) return;
        var n = 0;
        foreach (var c in w.Kb.Cards)
            foreach (var t in c.Talents.Where(t => w.Kb.Talent(t) is not null).Prepend(null))
            {
                var text = SheetText.Card(w.Kb, c.Id, t);
                Assert.StartsWith(w.Kb.CardName(c), text);
                Assert.DoesNotContain("D-1", text);                      // aucune référence interne
                n++;
            }
        output.WriteLine($"{n} fiches.");
        Assert.True(n > 300);
    }

    [Fact]
    public void Les_fiches_lisent_les_effets_particuliers()
    {
        if (Data.Value is not { } w) return;
        var tisseuse = CardSheet.Of(w.Kb, ByName(w.Kb, "tisseuse").Id, null);
        Assert.False(tisseuse.Hits);
        Assert.True(tisseuse.DestroysPerTurn > 0);                     // « Veuve noire » détruit une carte
        Assert.True(tisseuse.Kills);
        Assert.Contains(CardRole.Finisher, CardRoles.For(w.Kb).Of(tisseuse));
        var midas = CardSheet.Of(w.Kb, ByName(w.Kb, "oisillons_de_midas").Id, null);
        Assert.False(midas.Hits);                                      // ne fait que soigner
        Assert.True(midas.HealPerTurn > 0);
        Assert.Contains("light", midas.LevelsUsed);
        var cornu = CardSheet.Of(w.Kb, ByName(w.Kb, "cornu").Id, null);
        Assert.True(cornu.HpCutPerTurn > 0);                           // ramène les PV d'une carte à 75, 50 ou 25 %
        Assert.True(cornu.Kills);
    }

    [Fact]
    public void Chaque_role_concerne_plusieurs_cartes()
    {
        if (Data.Value is not { } w) return;
        var roles = CardRoles.For(w.Kb);
        var counts = Enum.GetValues<CardRole>().ToDictionary(r => r, r => w.Kb.Cards.Count(c => roles.Of(CardSheet.Of(w.Kb, c.Id, null)).Contains(r)));
        output.WriteLine(string.Join(", ", counts.Select(kv => $"{CardRoles.Label(kv.Key)} {kv.Value}")));
        Assert.All(counts, kv => Assert.InRange(kv.Value, 10, 80));
    }

    [Fact]
    public void Chaque_tox_vendu_est_decrit()
    {
        if (Data.Value is not { } w) return;
        foreach (var t in w.Kb.AllTox.Where(t => t.ShopPool is not null))
        {
            var info = ToxProfiles.Info(t.StatusType);
            Assert.NotEqual("Effet non décrit.", info.What);
            Assert.NotEqual(ToxFamily.TalentOnly, info.Family);
        }
        var table = SheetText.ToxTable(w.Kb);
        Assert.Contains("| Cœur", table);
    }

    /// <summary>
    /// La fiche d'une carte en jeu et le contrôle R1 suivent les mêmes règles : mêmes niveaux d'élément utilisés, et un Cœur
    /// « sans effet possible » pour l'un l'est pour l'autre.
    /// </summary>
    [Fact]
    public void Les_fiches_et_l_audit_du_bon_sens_sont_d_accord()
    {
        if (Data.Value is not { } w) return;
        var games = CommonSenseAudit.SelfPlay(w.Kb, w.Meta, s => new HeuristicPlayer(s), "heuristique", 12, 900, threads: 4);
        int cards = 0, hearts = 0;
        foreach (var g in games)
            PolicyJournal.Replay(w.Kb, g, (duel, options, chosen) =>
            {
                foreach (var c in duel.Players.SelectMany(p => p.Board))
                {
                    Assert.Equal(CommonSense.ElementsUsed(w.Kb, c).Order(), CardSheet.Of(w.Kb, c).LevelsUsed.Order());
                    cards++;
                }
                if (chosen < 0 || options[chosen] is not { Kind: ActionKind.Buy, Item.StatusType: "CoeurElement" } buy) return;
                var me = duel.Players[duel.CurrentPlayer];
                var team = me.Board.Where(c => c.IsAlive).Select(c => CardSheet.Of(w.Kb, c)).ToList();
                var holder = team[me.Board.Where(c => c.IsAlive).ToList().IndexOf(buy.Card!)];
                var fit = ToxProfiles.Fit(team, holder, buy.Item!, s => s.CardId);
                var r1 = CommonSense.Check(duel, options, chosen).Any(f => f.Kind == FaultKind.UselessHeart);
                Assert.Equal(r1, fit.Useful == false);
                hearts++;
            });
        output.WriteLine($"{cards} cartes comparées, {hearts} achats de Cœur.");
        Assert.True(hearts > 10);
    }

    [Fact]
    public void Les_tox_d_un_deck_de_la_meta_sont_classes_avec_une_raison()
    {
        if (Data.Value is not { } w) return;
        var text = SheetText.Deck(w.Kb, w.Meta[0]);
        output.WriteLine(text);
        Assert.Contains("Tox qui conviennent", text);
        Assert.Contains("Tox sans effet possible", text);
        Assert.Contains(" → ", text);
        // Un Cœur dont aucune carte du deck n'utilise l'élément est classé « sans effet ».
        var team = w.Meta[0].Select(d => CardSheet.Of(w.Kb, d.CardId, d.TalentId)).ToList();
        foreach (var heart in w.Kb.AllTox.Where(t => t is { StatusType: "CoeurElement", ShopPool: not null, Element: not null }))
        {
            var used = team.Any(s => s.LevelsUsed.Contains(heart.Element!) || s.LevelsUsed.Contains("*"));
            Assert.Equal(used, ToxProfiles.Fit(team, team[0], heart, s => s.CardId).Useful == true);
        }
    }
}
