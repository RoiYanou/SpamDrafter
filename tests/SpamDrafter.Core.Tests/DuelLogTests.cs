using SpamDrafter.Core.Overlay;
using Xunit;

namespace SpamDrafter.Core.Tests;

public class DuelLogTests
{
    const string Debut = """<color=#2962FF>[Matchmaker]</color> OnMatchStarted : [{"matchId":"match-1","ticket":"SECRET","opponent":{"username":"Adversaire","avatar":"a","stars":63,"rank":131}}]""";
    const string Connexion = "<color=#1565C0>[GameClient]</color> OnConnectedServer -> ConnectToGame(match-1) mode=Casual";

    [Fact]
    public void Duel_en_ligne_du_debut_a_la_fin()
    {
        var l = new DuelLog();
        Assert.Equal(DuelChange.None, l.Feed(Debut));
        Assert.Null(l.Current);
        Assert.Equal(DuelChange.Started, l.Feed(Connexion));
        Assert.Equal(new DuelInfo("Casual", "match-1", "Adversaire", 63, 131), l.Current);
        Assert.Equal(DuelPhase.Loading, l.Phase);
        l.Feed("<color=#1565C0>[GameClient]</color> OnGameStart");
        Assert.Equal(DuelPhase.Board, l.Phase);
        Assert.Equal(DuelChange.None, l.Feed("<color=#1565C0>[GameClient]</color> {\"state\":\"Loser\"}"));
        Assert.Equal(DuelChange.GameOver, l.Feed("<color=#1565C0>[GameClient]</color> OnGameEnd"));
        Assert.Equal(DuelPhase.Summary, l.Phase);   // le résumé reste affiché jusqu'au retour au menu
        Assert.NotNull(l.Current);
        Assert.Equal(DuelChange.Ended, l.Feed("<color=#00BCD4>[Network]</color> Disconnect"));
        Assert.Null(l.Current);
        Assert.Equal(DuelPhase.None, l.Phase);
        Assert.Equal(DuelChange.None, l.Feed("<color=#00BCD4>[Network]</color> Disconnect"));
    }

    [Fact]
    public void Duel_amical_l_adversaire_est_connu()
    {
        var l = new DuelLog();
        l.Feed("""<color=#2962FF>[Matchmaker]</color> OnMatchFriendStarted : [{"matchId":"match-9","ticket":"SECRET","opponent":{"username":"Ami","stars":32,"rank":5033}}]""");
        l.Feed("OnConnectedServer -> ConnectToGame(match-9) mode=Friends");
        Assert.Equal("Ami", l.Current!.Opponent);
    }

    [Fact]
    public void Entrainement_sans_adversaire()
    {
        var l = new DuelLog();
        Assert.Equal(DuelChange.Started, l.Feed("<color=#1565C0>[GameClient]</color> OnConnectedServer -> ConnectToGame(Training) mode=Training"));
        Assert.Equal(new DuelInfo("Training", "Training", null, null, null), l.Current);
        Assert.Equal(DuelChange.GameOver, l.Feed("<color=#1565C0>[GameClient]</color> OnGameEndTraining 1"));
        Assert.Equal(DuelPhase.Summary, l.Phase);
    }

    [Fact]
    public void Deconnexion_en_secours_et_adversaire_d_une_autre_partie_ignore()
    {
        var l = new DuelLog();
        l.Feed(Debut);
        l.Feed("<color=#1565C0>[GameClient]</color> OnConnectedServer -> ConnectToGame(match-2) mode=Ranked");
        Assert.Null(l.Current!.Opponent);
        Assert.Equal(DuelChange.Ended, l.Feed("<color=#00BCD4>[Network]</color> Disconnect"));
    }

    [Fact]
    public void Ligne_abimee_ou_sans_rapport_ne_change_rien()
    {
        var l = new DuelLog();
        Assert.Equal(DuelChange.None, l.Feed("OnMatchStarted : [{pas du json"));
        Assert.Equal(DuelChange.None, l.Feed("[Matchmaker] Socket OnDisconnected"));
        Assert.Null(l.Current);
    }
}
