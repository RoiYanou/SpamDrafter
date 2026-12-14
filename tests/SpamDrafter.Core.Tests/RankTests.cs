using SpamDrafter.Core.Account;
using SpamDrafter.Core.Knowledge;
using Xunit;

namespace SpamDrafter.Core.Tests;

public class RankTests
{
    [Fact]
    public void Le_rang_suit_les_seuils_du_jeu()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "knowledge", "1.32", "ranks.json"))) d = d.Parent;
        if (d is null) return;   // base absente de ce poste
        var kb = KnowledgeBase.Load(Path.Combine(d.FullName, "knowledge", "1.32"));
        Assert.Equal("rank-unranked", kb.RankFor(0)!.Id);
        Assert.Equal("rank-bronze", kb.RankFor(1)!.Id);
        Assert.Equal("rank-bronze", kb.RankFor(15)!.Id);
        Assert.Equal("rank-silver", kb.RankFor(16)!.Id);
        Assert.Equal("rank-legend", kb.RankFor(500)!.Id);
        Assert.Null(kb.RankFor(null));
        Assert.Equal("Légende", kb.Text(kb.RankFor(500)!.NameKey));
    }

    [Fact]
    public void Le_rang_remplace_les_etoiles_et_les_garde_entre_parentheses()
    {
        var s = new ProfileSummary("Moi", 120, 5, 3, 1, 1, 50, 2, 4, 7, [], null);
        var d = StatsDashboard.Build(s, [], id => id ?? "", _ => new RankShown("Légende", "images/icons/rangs/rank-legend.webp"));
        Assert.StartsWith("Légende (120", d.RankText);
        Assert.NotNull(d.RankImage);
        Assert.Null(StatsDashboard.Build(s, [], id => id ?? "").RankImage);
    }
}
