namespace SpamDrafter.Core.Knowledge;

/// <summary>Un rang du jeu : son seuil d'étoiles, la clé de son nom et son icône (chemin dans la base, absente pour « Sans rang »).</summary>
public sealed record Rank(string Id, int Threshold, string NameKey, string? Icon);
