using SpamDrafter.Core.Pins;
using Xunit;

namespace SpamDrafter.Core.Tests;

public class PinCatalogTests
{
    [Fact]
    public void Ecrire_puis_relire_garde_les_emplacements_et_les_accents()
    {
        var c = new PinCatalog();
        c.Set("carte", 2, new PinZone("Épée", 0.5, 0.6, 0.2));
        var back = PinCatalog.Parse(c.ToJson());
        var zones = back.Get("carte");
        Assert.Equal(4, zones.Length);
        Assert.Null(zones[0]);
        Assert.Equal(new PinZone("Épée", 0.5, 0.6, 0.2), zones[2]);
        Assert.Contains("Épée", c.ToJson());
    }

    [Fact]
    public void Le_pin_secret_est_le_quatrieme_et_les_anciens_fichiers_se_lisent()
    {
        var old = PinCatalog.Parse("""{"version":1,"cards":{"c":[{"name":"a","x":0.5,"y":0.5,"r":0.2},null,null]}}""");
        Assert.Null(old.Get("c")[PinCatalog.SecretSlot]);
        old.Set("c", PinCatalog.SecretSlot, new PinZone("s", 0.5, 0.5, 0.2));
        Assert.Equal("s", PinCatalog.Parse(old.ToJson()).Get("c")[3]!.Name);
    }

    [Fact]
    public void Effacer_le_dernier_pin_retire_la_carte()
    {
        var c = new PinCatalog();
        c.Set("carte", 0, new PinZone("a", 0.5, 0.5, 0.2));
        c.Set("carte", 0, null);
        Assert.Empty(c.CardIds);
    }

    [Fact]
    public void Le_rond_reste_dans_l_image()
    {
        var z = new PinZone("a", 0.99, -1, 0.9).Clamped(1.43);
        Assert.Equal((0.5, 0.5, 0.5), (z.R, z.X, z.Y));
    }

    [Fact]
    public void Le_catalogue_livre_se_lit() => Assert.NotEmpty(PinCatalogContentTests.Livre().CardIds);
}

public class PinCatalogContentTests
{
    [Fact]
    public void Chaque_pin_livre_a_un_nom_et_un_rond_valable()
    {
        var c = Livre();
        foreach (var id in c.CardIds)
            foreach (var (z, slot) in c.Get(id).Select((z, slot) => (z, slot)))
            {
                if (z is null) continue;
                if (slot != PinCatalog.SecretSlot) Assert.False(string.IsNullOrWhiteSpace(z.Name), id);
                Assert.InRange(z.R, PinZone.MinRadius - 0.001, PinZone.MaxRadius);
                Assert.InRange(z.X - z.R, -0.001, 1);
                Assert.InRange(z.X + z.R, 0, 1.001);
            }
    }

    // Le catalogue des sources : knowledge/pins.json, à côté du dossier « app ».
    internal static PinCatalog Livre()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Path.Combine(d.FullName, "knowledge", PinCatalog.FileName) is var p && File.Exists(p))
                return PinCatalog.Load(p);
        return new PinCatalog();
    }
}
