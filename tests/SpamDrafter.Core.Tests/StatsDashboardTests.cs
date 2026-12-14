using SpamDrafter.Core.Account;
using Xunit;

namespace SpamDrafter.Core.Tests;

public class StatsDashboardTests
{
    private static MatchRecord M(string result, string mode, string opp, int minutes) =>
        new("id" + minutes, DateTimeOffset.UtcNow.AddMinutes(-minutes), mode, result, opp, null, null);

    private static ProfileSummary Summary(long w, long l) =>
        new("Moi", 10, 5, 3, w, l, 50, w + l, 4, 7, [new PlayedCard("c1", 10, 7), new PlayedCard("c2", 0, 0)], null);

    [Fact]
    public void Taux_de_victoire_et_cartes()
    {
        var d = StatsDashboard.Build(Summary(30, 10), [], id => "Carte " + id);
        Assert.Equal(0.75, d.WinRate);
        Assert.Equal("75 %", d.WinRateText);
        Assert.Single(d.Cards);   // une carte sans partie n'est pas affichée
        Assert.Equal(0.7, d.Cards[0].Fraction, 3);
        Assert.False(d.HasRecent);
    }

    [Fact]
    public void Sans_partie_le_taux_est_vide()
    {
        var d = StatsDashboard.Build(Summary(0, 0), [], id => id ?? "");
        Assert.Null(d.WinRate);
        Assert.Equal("—", d.WinRateText);
    }

    [Fact]
    public void Serie_frise_et_modes()
    {
        var matches = new[] { M("victoire", "Ranked", "A", 1), M("victoire", "Ranked", "A", 2), M("defaite", "Normal", "B", 3) };
        var d = StatsDashboard.Build(Summary(2, 1), matches, id => id ?? "");
        Assert.Equal(3, d.Recent.Count);
        Assert.Equal(StatsDashboard.Loss, d.Recent[0].Color);   // la plus ancienne à gauche
        Assert.Contains("série en cours : 2", d.RecentText);
        Assert.Equal("Classée", d.Modes[0].Label);
        Assert.Equal(1.0, d.Modes[0].Fraction);
        Assert.Single(d.Opponents);   // « A » rencontré deux fois, « B » une seule
    }

    [Fact]
    public void Trophees_et_derniers_tournois()
    {
        var t = new Tournaments(5, 1, 2, 1, 3, [new TournamentEntry("Coupe", "2026-12-05T10:00:00Z", 8, 1), new TournamentEntry("Open", "2026-12-01T10:00:00Z", 8, 5)]);
        var d = StatsDashboard.Build(Summary(1, 1) with { Tournaments = t }, [], id => id ?? "");
        Assert.Equal(5, d.Trophies.Count);
        Assert.Equal(["Joués", "Meilleure place", "3ᵉ place", "2ᵉ place", "1ʳᵉ place"], d.Trophies.Select(x => x.Label));
        Assert.Equal(["5", "1ᵉ", "0", "0", "1"], d.Trophies.Select(x => x.Value));
        Assert.NotEqual("", d.TournamentNote);   // 2 podiums, 1 victoire : la 2ᵉ ou 3ᵉ place n'est pas dans les tournois lus
        Assert.StartsWith("Coupe · ", d.Tournaments[0].Label);
        Assert.Equal(1.0, d.Tournaments[0].Fraction);
        Assert.True(d.Tournaments[1].Fraction < 0.6);
        Assert.Equal("c1", d.Cards[0].Key);
    }
}
