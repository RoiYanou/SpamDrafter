namespace SpamDrafter.Core.Account;

/// <summary>
/// Accord à accepter avant de créer un compte. Tout changement de ce qui est gardé demande une nouvelle version :
/// le serveur refuse alors les connexions avec l'ancienne, et le joueur relit le nouveau texte.
/// </summary>
public static class AccountConsent
{
    public const int Version = 6;
    /// <summary>Premières versions de l'accord qui décrivent la sauvegarde, puis les statistiques.</summary>
    public const int BackupVersion = 2, StatsVersion = 3;
    /// <summary>Première version qui décrit le suivi de l'utilisation de l'application.</summary>
    public const int UsageVersion = 4;
    /// <summary>Première version qui décrit la lecture des decks (challenges).</summary>
    public const int DeckVersion = 5;

    public const string Title = "Avant de créer ton compte";

    public static readonly IReadOnlyList<(string Heading, string Text)> Sections =
    [
        ("Le compte est facultatif",
         "SpamDrafter fonctionne sans compte. Le compte sert à retrouver tes données sur un autre PC, puis servira à de " +
         "nouvelles fonctions (succès, statistiques, profil). Chaque nouvelle utilisation de tes données te sera présentée avant."),
        ("La sauvegarde en ligne",
         "Une fois connecté, une copie de tes données SpamDrafter est envoyée automatiquement sur le serveur : tes decks (avec " +
         "leurs anciennes versions et la corbeille), ta collection de cartes, tes réglages, tes jeux, challenges et résultats. Le " +
         "serveur lit les decks qui portent un challenge pour vérifier leurs conditions et attribuer le succès."),
        ("Statistiques, historique et profil",
         "Si tu relies ton compte SPAM, SpamDrafter lit dans le jeu tes statistiques, tes tournois et tes parties, avec le pseudo " +
         "de tes adversaires : après chaque partie, même quand SpamDrafter est fermé. Il en garde l'historique. Les autres " +
         "utilisateurs peuvent te trouver par ton pseudo SPAM et voir le bandeau de ton profil (image, titre, niveau, rang, vitrines " +
         "de cartes et de pin's, poussière d'étoile totale) ; pendant un duel contre toi, leur application voit que tu utilises " +
         "SpamDrafter et entoure ta photo. Le reste (statistiques, parties avec le pseudo de tes adversaires, cartes, tournois, " +
         "succès) n'est visible que si tu actives ton profil."),
        ("Comment tu utilises SpamDrafter",
         "Une fois connecté, SpamDrafter envoie au serveur son numéro de version, la version de Windows, la langue, la taille de " +
         "l'écran, les onglets ouverts avec le temps passé dans chacun et les boutons utilisés (jamais ce que tu écris). Le serveur " +
         "garde aussi l'historique de tes connexions, de tes pluies d'étoiles et de ta poussière d'étoile. Cela sert à faire des " +
         "statistiques et à améliorer l'application."),
        ("Ce qui est gardé",
         "Ton identifiant Steam (un numéro public), la date de création de ton compte, la date de cet accord, la date de ta dernière " +
         "visite, la sauvegarde, tes pin's, ta poussière d'étoile, tes succès, la maîtrise de tes cartes et tes vitrines, l'utilisation décrite ci-dessus et, si tu relies ton compte SPAM, ce qui est décrit ci-dessus."),
        ("Ce qui n'est jamais demandé",
         "Ton mot de passe, ton adresse e-mail, ta liste d'amis. La connexion se fait sur la page officielle de Steam : " +
         "SpamDrafter ne voit jamais ton mot de passe."),
        ("Tu gardes la main",
         "Tu peux te déconnecter ou supprimer ton compte à tout moment depuis cette page. La suppression efface tout, définitivement."),
        ("Une application de fan",
         "SpamDrafter est gratuit et non officiel ; il n'est pas lié à l'éditeur de SPAM. Une question : contact@spamdrafter.com."),
    ];
}
