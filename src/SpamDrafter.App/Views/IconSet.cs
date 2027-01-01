using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace SpamDrafter.App.Views;

/// <summary>
/// Les illustrations fixes de l'application, qui remplacent les émoji : tous les joueurs voient le même dessin, quelle que soit
/// la police de leur ordinateur. Chaque icône est dessinée sur une grille 24 × 24 avec des formes simples (path, circle, rect, line),
/// écrites comme du SVG réduit. <see cref="Resolve"/> sait aussi retrouver l'icône d'un ancien émoji (les décors de deck
/// et les collections déjà enregistrés gardent leur émoji, c'est l'affichage seul qui change).
/// </summary>
public static class IconSet
{
    /// <summary>Un élément à dessiner : forme, remplissage, contour, et rotation éventuelle (angle, centre).</summary>
    public sealed record Item(Geometry Shape, IBrush? Fill, IPen? Pen, (double A, double X, double Y)? Rotate)
    {
        /// <summary>Le remplissage ou le trait prend la couleur du texte autour (« currentColor » dans le dessin).</summary>
        public bool FillCurrent { get; init; }
        public bool StrokeCurrent { get; init; }
    }

    private static string Line_(string d, double w = 2.6) => $"<path d='{d}' fill='none' stroke='currentColor' stroke-width='{w.ToString(CultureInfo.InvariantCulture)}' stroke-linecap='round' stroke-linejoin='round'/>";
    private static string Full(string d) => $"<path d='{d}' fill='currentColor' stroke='currentColor' stroke-width='1.6' stroke-linejoin='round'/>";

    // Couleurs du thème (or, violet, bleu, rouge, vert, rose).
    private const string G = "#FFC93C", GS = "#C99A1B", V = "#5B3FA8", VL = "#A98AF0", D = "#3A2670", B = "#5AB0FF", BS = "#2F7FC4",
        R = "#FF5C5C", RS = "#B02F2F", GR = "#6EE08A", GRS = "#3FAE5F", P = "#FF7AC6", PS = "#C04A8C", Y = "#FFE08A", W = "#C9CDE8",
        Gold = "#FFD84D", Ink = "#1B1238", Pale = "#E8F2FF", PaleS = "#8FA0C8", Orange = "#FF7A3C", OrangeS = "#C0451C";

    private const string Star = "M12 2.8 l2.7 5.6 6.1 0.9 -4.4 4.3 1 6.1 -5.4 -2.9 -5.4 2.9 1 -6.1 -4.4 -4.3 6.1 -0.9 Z";
    private const string Heart = "M12 20 C4 14.5 3 10.5 3 8.5 a4.5 4.5 0 0 1 9-.5 a4.5 4.5 0 0 1 9 .5 c0 2-1 6-9 11.5Z";

    private static string Medal(string c, string s) =>
        $"<path d='M7 2.5 L12 11 L17 2.5' fill='none' stroke='{B}' stroke-width='2.6'/><circle cx='12' cy='15.5' r='6.5' fill='{c}' stroke='{s}' stroke-width='1.4'/><circle cx='12' cy='15.5' r='3.2' fill='none' stroke='{s}' stroke-width='1'/>";

    private static string Heart_(string f, string s) => $"<path d='{Heart}' fill='{f}' stroke='{s}' stroke-width='1.2'/>";

    private static string Canine(string f, string s, string muzzle, string nose, string extra = "") =>
        $"<path d='M3 4 L9 8 H15 L21 4 V13 C21 18 16 21 12 21 C8 21 3 18 3 13Z' fill='{f}' stroke='{s}' stroke-width='1.2' stroke-linejoin='round'/>" +
        $"<path d='M7 14 C9 17 15 17 17 14 C15 12.5 9 12.5 7 14Z' fill='{muzzle}'/><circle cx='12' cy='15.2' r='1.2' fill='{nose}'/>" +
        $"<circle cx='8.5' cy='11' r='1' fill='{D}'/><circle cx='15.5' cy='11' r='1' fill='{D}'/>" + extra;

    private static readonly Dictionary<string, string> Sources = new()
    {
        // ---- interface ----
        ["avertissement"] = $"<path d='M12 3 L22 20 H2 Z' fill='{G}' stroke='{GS}' stroke-width='1.4' stroke-linejoin='round'/><rect x='11' y='9' width='2' height='6' rx='1' fill='{D}'/><circle cx='12' cy='17.2' r='1.2' fill='{D}'/>",
        ["cadenas"] = $"<rect x='5' y='10.5' width='14' height='10' rx='2.5' fill='{G}' stroke='{GS}' stroke-width='1.3'/><path d='M8 10.5 V8 a4 4 0 0 1 8 0 V10.5' fill='none' stroke='{W}' stroke-width='2' stroke-linecap='round'/><circle cx='12' cy='15.2' r='1.6' fill='{D}'/>",
        ["loupe"] = $"<path d='M13.86 15.84 L19.01 20.99 A1.4 1.4 0 0 0 20.99 19.01 L15.84 13.86 A7 7 0 0 1 13.86 15.84 Z' fill='{G}'/><circle cx='10' cy='10' r='6' fill='{B}' fill-opacity='.25' stroke='{W}' stroke-width='2'/><path d='M7 8 a4 4 0 0 1 3-2' stroke='#fff' stroke-width='1.2' fill='none' stroke-linecap='round'/>",
        ["interrogation"] = $"<circle cx='12' cy='12' r='9.5' fill='{V}' stroke='{VL}' stroke-width='1.2'/><path d='M9 9.5 a3 3 0 1 1 4.6 2.5 c-1 .7-1.6 1.2-1.6 2.4' fill='none' stroke='{Y}' stroke-width='2' stroke-linecap='round'/><circle cx='12' cy='17.3' r='1.2' fill='{Y}'/>",
        ["cloche"] = $"<path d='M12 3 c-3.5 0-5.5 2.6-5.5 6 v3.5 L4.5 16.5 H19.5 L17.5 12.5 V9 c0-3.4-2-6-5.5-6Z' fill='{G}' stroke='{GS}' stroke-width='1.3' stroke-linejoin='round'/><path d='M10 18.5 a2 2 0 0 0 4 0' fill='{GS}'/>",
        ["son"] = $"<path d='M4 9.5 H8 L13 5.5 V18.5 L8 14.5 H4 Z' fill='{G}' stroke='{GS}' stroke-width='1.2' stroke-linejoin='round'/><path d='M16 9 a4 4 0 0 1 0 6 M18.5 6.5 a7.5 7.5 0 0 1 0 11' fill='none' stroke='{B}' stroke-width='1.8' stroke-linecap='round'/>",
        ["disquette"] = $"<path d='M4 4 H17 L20 7 V20 H4 Z' fill='{B}' stroke='{BS}' stroke-width='1.3' stroke-linejoin='round'/><rect x='7' y='4' width='8' height='5' fill='{Pale}'/><rect x='7' y='13' width='10' height='7' rx='1' fill='{D}'/>",
        ["palette"] = $"<path d='M12 3 a9 9 0 1 0 0 18 c1.6 0 2-1 1.4-2 c-.7-1.2 0-2.5 1.6-2.5 H17 a4 4 0 0 0 4-4 C21 6.5 17 3 12 3Z' fill='#C06BFF' stroke='#7C3EC4' stroke-width='1.2'/><circle cx='7.5' cy='11' r='1.5' fill='{P}'/><circle cx='10' cy='7' r='1.5' fill='{Gold}'/><circle cx='15' cy='7.5' r='1.5' fill='{GR}'/>",
        ["manette"] = $"<rect x='3' y='7.5' width='18' height='10' rx='5' fill='{V}' stroke='{VL}' stroke-width='1.2'/><path d='M8 10.5 V14.5 M6 12.5 H10' stroke='{Y}' stroke-width='1.8' stroke-linecap='round'/><circle cx='15.5' cy='11.5' r='1.1' fill='{P}'/><circle cx='17.8' cy='13.5' r='1.1' fill='{GR}'/>",
        ["corbeille"] = $"<path d='M6 8 H18 L17 20 H7 Z' fill='#E05A4F' stroke='#A8342B' stroke-width='1.2' stroke-linejoin='round'/><path d='M4.5 8 H19.5' stroke='#A8342B' stroke-width='2' stroke-linecap='round'/><path d='M9.5 8 V6 H14.5 V8' fill='none' stroke='#A8342B' stroke-width='1.6'/><path d='M10 11 V17 M14 11 V17' stroke='#FFD0CB' stroke-width='1.3' stroke-linecap='round'/>",
        ["dossier"] = $"<path d='M3 7 a2 2 0 0 1 2-2 H10 L12 7.5 H19 a2 2 0 0 1 2 2 V17 a2 2 0 0 1-2 2 H5 a2 2 0 0 1-2-2Z' fill='{G}' stroke='{GS}' stroke-width='1.2' stroke-linejoin='round'/>",
        ["pile"] = $"<rect x='5' y='3.5' width='12' height='16' rx='2' fill='{B}' stroke='{BS}' stroke-width='1.1' transform='rotate(-8 11 11)'/><rect x='8' y='4.5' width='12' height='16' rx='2' fill='{G}' stroke='{GS}' stroke-width='1.1' transform='rotate(6 14 12)'/>",
        ["epingle"] = $"<path d='M9 3 H15 L14 9 L17.5 12.5 H6.5 L10 9 Z' fill='{R}' stroke='{RS}' stroke-width='1.2' stroke-linejoin='round'/><path d='M12 12.5 V21' stroke='{W}' stroke-width='1.8' stroke-linecap='round'/>",
        ["note"] = $"<rect x='5' y='3.5' width='14' height='17' rx='2' fill='#FFF3B0' stroke='{GS}' stroke-width='1.2'/><path d='M8 8.5 H16 M8 12 H16 M8 15.5 H13' stroke='#8A6D1E' stroke-width='1.4' stroke-linecap='round'/>",
        ["actualiser"] = $"<path d='M19 12 a7 7 0 1 1-2.2-5.1' fill='none' stroke='{B}' stroke-width='2.2' stroke-linecap='round'/><path d='M19.5 3.8 V8.2 H15.1' fill='none' stroke='{B}' stroke-width='2.2' stroke-linecap='round' stroke-linejoin='round'/>",
        ["page"] = $"<path d='M6 3.5 H14 L18.5 8 V20.5 H6 Z' fill='{Pale}' stroke='{PaleS}' stroke-width='1.2' stroke-linejoin='round'/><path d='M14 3.5 V8 H18.5' fill='#C9D6F0' stroke='{PaleS}' stroke-width='1.2' stroke-linejoin='round'/>",
        ["horloge"] = $"<circle cx='12' cy='12' r='9' fill='{V}' stroke='{VL}' stroke-width='1.2'/><path d='M12 6.5 V12 L15.5 14' fill='none' stroke='{Y}' stroke-width='1.8' stroke-linecap='round' stroke-linejoin='round'/>",
        ["image"] = $"<rect x='3.5' y='4.5' width='17' height='15' rx='2' fill='{B}' fill-opacity='.3' stroke='{W}' stroke-width='1.4'/><path d='M4 17 L9.5 11 L13 15 L15.5 12.5 L20 17.5' fill='{GR}' stroke='{GRS}' stroke-width='1' stroke-linejoin='round'/><circle cx='16' cy='8.5' r='1.6' fill='{Gold}'/>",
        ["crayon"] = $"<path d='M4 20 L5 15.5 L15.5 5 L19 8.5 L8.5 19 Z' fill='{G}' stroke='{GS}' stroke-width='1.2' stroke-linejoin='round'/><path d='M15.5 5 L17 3.5 a1.4 1.4 0 0 1 2 0 l1.5 1.5 a1.4 1.4 0 0 1 0 2 L19 8.5Z' fill='{P}' stroke='{PS}' stroke-width='1'/>",
        ["regle"] = $"<path d='M4 18 L18 4 L20 6 L6 20 Z' fill='{G}' stroke='{GS}' stroke-width='1.2' stroke-linejoin='round'/><path d='M8 14 L9.5 15.5 M11 11 L12.5 12.5 M14 8 L15.5 9.5' stroke='#8A6D1E' stroke-width='1.2' stroke-linecap='round'/>",
        ["oeil"] = $"<path d='M2.5 12 C5 7.5 8.5 5.5 12 5.5 s7 2 9.5 6.5 C19 16.5 15.5 18.5 12 18.5 S5 16.5 2.5 12Z' fill='{Pale}' stroke='{PaleS}' stroke-width='1.2'/><circle cx='12' cy='12' r='3.6' fill='{V}'/><circle cx='13.2' cy='10.8' r='1.1' fill='#fff'/>",
        ["etincelles"] = $"<path d='M10 3 L11.6 8.4 L17 10 L11.6 11.6 L10 17 L8.4 11.6 L3 10 L8.4 8.4Z' fill='{Y}' stroke='{GS}' stroke-width='1' stroke-linejoin='round'/><path d='M18 14 L18.9 16.6 L21.5 17.5 L18.9 18.4 L18 21 L17.1 18.4 L14.5 17.5 L17.1 16.6Z' fill='#FFF6C2'/>",
        ["cadeau"] = $"<rect x='4' y='10' width='16' height='10' rx='1.5' fill='{P}' stroke='{PS}' stroke-width='1.2'/><rect x='3' y='7' width='18' height='4' rx='1.2' fill='#FF9AD6' stroke='{PS}' stroke-width='1.2'/><path d='M12 7 V20' stroke='{Gold}' stroke-width='2.4'/><path d='M12 7 C10 3.5 6.5 4 7.5 6.5 C8 7.4 10 7 12 7 C14 7 16 7.4 16.5 6.5 C17.5 4 14 3.5 12 7Z' fill='none' stroke='{Gold}' stroke-width='1.5'/>",
        ["arcenciel"] = $"<path d='M3 18 a9 9 0 0 1 18 0' fill='none' stroke='{R}' stroke-width='2.2'/><path d='M5.5 18 a6.5 6.5 0 0 1 13 0' fill='none' stroke='{Gold}' stroke-width='2.2'/><path d='M8 18 a4 4 0 0 1 8 0' fill='none' stroke='{B}' stroke-width='2.2'/>",
        ["couronne"] = $"<path d='M3.5 18.5 L2.5 7.5 L8 12 L12 5 L16 12 L21.5 7.5 L20.5 18.5 Z' fill='{G}' stroke='{GS}' stroke-width='1.2' stroke-linejoin='round'/><circle cx='12' cy='14.5' r='1.4' fill='{R}'/>",
        ["etiquette"] = $"<path d='M3.5 3.5 V11.5 L12.5 20.5 L20.5 12.5 L11.5 3.5 Z' fill='{GR}' stroke='{GRS}' stroke-width='1.2' stroke-linejoin='round'/><circle cx='8' cy='8' r='1.5' fill='{Ink}'/>",
        ["cercle"] = $"<circle cx='12' cy='12' r='8' fill='none' stroke='{R}' stroke-width='3'/>",
        ["drapeau"] = $"<path d='M6 3.5 V21' stroke='{W}' stroke-width='2' stroke-linecap='round'/><path d='M6.5 4.5 H19 L16 8.5 L19 12.5 H6.5Z' fill='{R}' stroke='{RS}' stroke-width='1.1' stroke-linejoin='round'/>",
        ["trophee"] = $"<path d='M7 4 H17 V10 a5 5 0 0 1-10 0Z' fill='{G}' stroke='{GS}' stroke-width='1.2'/><path d='M7 5.5 H4 a3 3 0 0 0 3 5 M17 5.5 H20 a3 3 0 0 1-3 5' fill='none' stroke='{GS}' stroke-width='1.5'/><path d='M12 15 V18 M8.5 20 H15.5' stroke='{GS}' stroke-width='2.2' stroke-linecap='round'/>",
        ["etoile"] = $"<path d='{Star}' fill='{Gold}' stroke='{GS}' stroke-width='1.3' stroke-linejoin='round'/>",
        ["de"] = $"<rect x='3.5' y='3.5' width='17' height='17' rx='4.5' fill='{D}' stroke='{Gold}' stroke-width='1.5'/><circle cx='8.5' cy='8.5' r='1.6' fill='#fff'/><circle cx='15.5' cy='8.5' r='1.6' fill='#fff'/><circle cx='12' cy='12' r='1.6' fill='#fff'/><circle cx='8.5' cy='15.5' r='1.6' fill='#fff'/><circle cx='15.5' cy='15.5' r='1.6' fill='#fff'/>",
        ["joker"] = $"<rect x='5.5' y='3' width='13' height='18' rx='2.2' fill='#FFF3B0' stroke='{GS}' stroke-width='1.2'/><path d='M12 7.5 L13.4 10.6 L16.6 11 L14.2 13.2 L14.9 16.4 L12 14.7 L9.1 16.4 L9.8 13.2 L7.4 11 L10.6 10.6Z' fill='#C06BFF'/>",
        ["bulle"] = $"<path d='M4 5.5 a2 2 0 0 1 2-2 H18 a2 2 0 0 1 2 2 V14 a2 2 0 0 1-2 2 H10 L6 20 V16 a2 2 0 0 1-2-2Z' fill='{B}' stroke='{BS}' stroke-width='1.2' stroke-linejoin='round'/><circle cx='8.5' cy='9.8' r='1.2' fill='#fff'/><circle cx='12' cy='9.8' r='1.2' fill='#fff'/><circle cx='15.5' cy='9.8' r='1.2' fill='#fff'/>",
        ["medaille-or"] = Medal(Gold, GS),
        ["medaille-argent"] = Medal("#D9DEEA", PaleS),
        ["medaille-bronze"] = Medal("#E8914E", "#A8571F"),
        ["etoile-filante"] = $"<path d='M4 20 L13 11 M3 14 L9 9 M8 21 L14 16' stroke='#8FB8FF' stroke-width='1.6' stroke-linecap='round' opacity='.75'/><path d='M16.5 3 L18 7 L22 8.5 L18 10 L16.5 14 L15 10 L11 8.5 L15 7Z' fill='{Y}' stroke='{GS}' stroke-width='1'/>",
        // Une pluie d'étoiles : quatre étoiles de tailles et de couleurs différentes, chacune avec sa traînée.
        ["pluie-etoiles"] = $"<path d='M3 11 L12 2 M9 18 L19 8 M2 20 L8 14 M12 22 L16 18' fill='none' stroke='#8FB8FF' stroke-width='.9' stroke-linecap='round' opacity='.45'/>" +
            $"<path d='M18 2.2 L19.4 5.6 L23 6 L20.2 8.3 L21 11.8 L18 10 L15 11.8 L15.8 8.3 L13 6 L16.6 5.6Z' fill='{Gold}' stroke='{GS}' stroke-width='.5' stroke-linejoin='round'/>" +
            $"<path d='M9.5 8.2 L10.5 10.6 L13 10.9 L11.1 12.5 L11.7 15 L9.5 13.7 L7.3 15 L7.9 12.5 L6 10.9 L8.5 10.6Z' fill='#FFE9A0' stroke='{GS}' stroke-width='.4' stroke-linejoin='round'/>" +
            $"<path d='M17.5 15.2 L18.3 17.2 L20.4 17.4 L18.8 18.7 L19.3 20.8 L17.5 19.7 L15.7 20.8 L16.2 18.7 L14.6 17.4 L16.7 17.2Z' fill='#FF9AD6' stroke='{PS}' stroke-width='.35' stroke-linejoin='round'/>" +
            $"<path d='M4.6 15.8 L5.2 17.3 L6.8 17.5 L5.6 18.5 L6 20.1 L4.6 19.3 L3.2 20.1 L3.6 18.5 L2.4 17.5 L4 17.3Z' fill='#8FB8FF' stroke='{BS}' stroke-width='.3' stroke-linejoin='round'/>",
        ["coeur-vert"] = Heart_("#5FD86B", "#33A944"),
        ["infini"] = "<path d='M12 12 C9 6.5 3.5 7 3.5 12 s5.5 5.5 8.5 0 s8.5-5.5 8.5 0 s-5.5 5.5-8.5 0Z' fill='none' stroke='#5BE37D' stroke-width='2.2'/>",
        ["etoile4"] = $"<path d='M12 2 L14 10 L22 12 L14 14 L12 22 L10 14 L2 12 L10 10Z' fill='{Gold}' stroke='{GS}' stroke-width='1' stroke-linejoin='round'/>",

        // ---- symboles : ils prennent la couleur du texte autour ----
        ["etoile-couleur"] = $"<path d='{Star}' fill='currentColor' stroke='#66000000' stroke-width='.9' stroke-linejoin='round'/>",
        ["etoile-vide"] = $"<path d='{Star}' fill='none' stroke='currentColor' stroke-width='1.6' stroke-linejoin='round'/>",
        ["croix"] = Line_("M7 7 L17 17 M17 7 L7 17"),
        ["coche"] = Line_("M5 12.5 L10 17.5 L19 7", 3),
        ["chevron-bas"] = Line_("M6.5 9.5 L12 15 L17.5 9.5"),
        ["chevron-haut"] = Line_("M6.5 14.5 L12 9 L17.5 14.5"),
        ["tri-haut"] = Full("M12 7 L18 16 H6Z"),
        ["tri-bas"] = Full("M12 17 L6 8 H18Z"),
        ["fleche-gauche"] = Line_("M19 12 H5 M11 6 L5 12 L11 18"),
        ["fleche-droite"] = Line_("M5 12 H19 M13 6 L19 12 L13 18"),
        ["page-gauche"] = Line_("M14.5 6 L8.5 12 L14.5 18"),
        ["page-droite"] = Line_("M9.5 6 L15.5 12 L9.5 18"),
        ["annuler"] = Line_("M9 5.5 L4.5 10 L9 14.5 M4.5 10 H14 a5 5 0 0 1 0 10 H11"),
        ["retablir"] = Line_("M15 5.5 L19.5 10 L15 14.5 M19.5 10 H10 a5 5 0 0 0 0 10 H13"),
        ["reinitialiser"] = Line_("M5 12 a7 7 0 1 0 2.2-5.1 M4.5 3.8 V8.2 H8.9", 2.3),
        ["liste"] = Line_("M5 7 H19 M5 12 H19 M5 17 H19", 2.2),
        ["grille"] = Full("M5 5 H10 V10 H5Z M14 5 H19 V10 H14Z M5 14 H10 V19 H5Z M14 14 H19 V19 H14Z"),
        ["tableau"] = Full("M5 5 H19 V10 H5Z M5 14 H19 V19 H5Z"),
        ["puce"] = "<circle cx='12' cy='12' r='6' fill='currentColor'/>",
        ["losange"] = Full("M12 5 L19 12 L12 19 L5 12Z"),

        // ---- décors de deck : éléments ----
        ["flamme"] = $"<path d='M12 3 C13 7 18 9 18 14.5 a6 6 0 0 1-12 0 C6 11.5 8 10 9 8 C9.5 10 10.5 10.5 11 10.5 C11.5 8 11 5.5 12 3Z' fill='{Orange}' stroke='{OrangeS}' stroke-width='1.2' stroke-linejoin='round'/><path d='M12 12.5 C13.5 14 15 15 15 16.8 a3 3 0 0 1-6 0 C9 15 11 14.5 12 12.5Z' fill='{Gold}'/>",
        ["goutte"] = $"<path d='M12 3 C12 3 5.5 10.5 5.5 15 a6.5 6.5 0 0 0 13 0 C18.5 10.5 12 3 12 3Z' fill='{B}' stroke='{BS}' stroke-width='1.2'/><path d='M9 15 a3 3 0 0 0 2.5 3' fill='none' stroke='#fff' stroke-width='1.4' stroke-linecap='round'/>",
        ["feuille"] = $"<path d='M5 19 C4 10 10 4 20 4 C20 14 14 20 5 19Z' fill='{GR}' stroke='{GRS}' stroke-width='1.2' stroke-linejoin='round'/><path d='M5 19 C9 14 12 11 16 8' fill='none' stroke='#2F8A4C' stroke-width='1.3' stroke-linecap='round'/>",
        ["eclair"] = $"<path d='M13.5 2.5 L5.5 13 H11 L10 21.5 L18.5 10.5 H13Z' fill='{Gold}' stroke='{GS}' stroke-width='1.2' stroke-linejoin='round'/>",
        ["lune"] = $"<path d='M15.5 3.5 a8.5 8.5 0 1 0 5 12.5 a7 7 0 0 1-5-12.5Z' fill='{W}' stroke='{PaleS}' stroke-width='1.2' stroke-linejoin='round'/>",
        ["soleil"] = $"<path d='M12 2 V5 M12 19 V22 M2 12 H5 M19 12 H22 M5 5 L7 7 M17 17 L19 19 M19 5 L17 7 M5 19 L7 17' stroke='{G}' stroke-width='1.8' stroke-linecap='round'/><circle cx='12' cy='12' r='5' fill='#FFE066' stroke='{GS}' stroke-width='1.2'/>",
        ["tornade"] = $"<path d='M4 5 H20' stroke='{PaleS}' stroke-width='2.4' stroke-linecap='round'/><path d='M6 9.5 H18' stroke='{W}' stroke-width='2.4' stroke-linecap='round'/><path d='M8 14 H16' stroke='{PaleS}' stroke-width='2.4' stroke-linecap='round'/><path d='M10 18 H14' stroke='{W}' stroke-width='2.4' stroke-linecap='round'/><path d='M12 21.5 V21.6' stroke='{PaleS}' stroke-width='2.4' stroke-linecap='round'/>",
        ["volcan"] = $"<path d='M3 21 L9 9 H15 L21 21 Z' fill='#8A5A44' stroke='#5A3A2C' stroke-width='1.2' stroke-linejoin='round'/><path d='M9 9 L12 12.5 L15 9 Z' fill='{Orange}'/><circle cx='12' cy='5.5' r='2' fill='#FF9A4E'/><circle cx='8.8' cy='6.5' r='1.2' fill='{Orange}'/><circle cx='15.3' cy='6' r='1.2' fill='{Orange}'/>",
        ["vague"] = $"<path d='M2 14 C5 8 9 8 12 14 C15 20 19 20 22 14 V20 H2Z' fill='{B}' stroke='{BS}' stroke-width='1.2' stroke-linejoin='round'/><path d='M4 17 C7 14 9 14 12 18 C15 21 18 19 20 17' fill='none' stroke='#fff' stroke-width='1.1' stroke-linecap='round' opacity='.7'/>",
        ["crane"] = $"<path d='M12 3 C7 3 4.5 6.5 4.5 10.5 C4.5 13 5.5 14.5 7 15.5 V19 H17 V15.5 C18.5 14.5 19.5 13 19.5 10.5 C19.5 6.5 17 3 12 3Z' fill='#ECEFF8' stroke='{PaleS}' stroke-width='1.2' stroke-linejoin='round'/><circle cx='9' cy='11' r='2' fill='{Ink}'/><circle cx='15' cy='11' r='2' fill='{Ink}'/><path d='M12 13.5 L11 15.5 H13Z' fill='{Ink}'/><path d='M10 17 V19 M12 17 V19 M14 17 V19' stroke='{Ink}' stroke-width='1'/>",
        ["gemme"] = $"<path d='M6.5 4 H17.5 L21.5 9.5 L12 21 L2.5 9.5Z' fill='{B}' stroke='{BS}' stroke-width='1.2' stroke-linejoin='round'/><path d='M2.5 9.5 H21.5 M9 4 L7.5 9.5 L12 21 L16.5 9.5 L15 4' fill='none' stroke='{Pale}' stroke-width='1' stroke-linejoin='round' opacity='.8'/>",
        ["etoile-brillante"] = $"<path d='{Star}' fill='{Gold}' stroke='{GS}' stroke-width='1.2' stroke-linejoin='round' transform='translate(2.5 2.8) scale(.78)'/><path d='M12 .8 V3 M2 5 L3.8 6.3 M22 5 L20.2 6.3 M1 12 H3 M21 12 H23' stroke='{Y}' stroke-width='1.3' stroke-linecap='round'/>",
        ["explosion"] = $"<path d='M12 1.5 L14.2 8 L21 6 L16.5 11.5 L22.5 15 L15 15.5 L16 22.5 L12 17.5 L8 22.5 L9 15.5 L1.5 15 L7.5 11.5 L3 6 L9.8 8Z' fill='{Orange}' stroke='{OrangeS}' stroke-width='1' stroke-linejoin='round'/><path d='M12 7 L13.3 11 L17 11.5 L14 13.8 L15 17.5 L12 15.3 L9 17.5 L10 13.8 L7 11.5 L10.7 11Z' fill='{Gold}'/>",
        // ---- décors de deck : objets ----
        ["cible"] = $"<circle cx='12' cy='12' r='9.5' fill='{R}' stroke='{RS}' stroke-width='1'/><circle cx='12' cy='12' r='6.5' fill='#fff'/><circle cx='12' cy='12' r='3.6' fill='{R}'/><circle cx='12' cy='12' r='1.2' fill='#fff'/>",
        ["fiole"] = $"<path d='M9.5 3 H14.5 M10 3 V9 L4.7 19 a2 2 0 0 0 1.8 3 H17.5 a2 2 0 0 0 1.8-3 L14 9 V3' fill='{Pale}' stroke='{PaleS}' stroke-width='1.3' stroke-linejoin='round' stroke-linecap='round'/><path d='M7.8 15 H16.2 L18.6 19.5 a1 1 0 0 1-.9 1.5 H6.3 a1 1 0 0 1-.9-1.5Z' fill='{GR}'/><circle cx='11' cy='17.5' r='1' fill='#fff' opacity='.8'/><circle cx='14' cy='18.5' r='.7' fill='#fff' opacity='.8'/>",
        ["boule"] = $"<circle cx='12' cy='11' r='8' fill='{V}' stroke='{VL}' stroke-width='1.2'/><path d='M7.5 9 a5 5 0 0 1 3-3' fill='none' stroke='#fff' stroke-width='1.3' stroke-linecap='round' opacity='.8'/><path d='M6 21 H18 L16 18 H8Z' fill='{G}' stroke='{GS}' stroke-width='1' stroke-linejoin='round'/><path d='M12 8 L12.8 10.2 L15 11 L12.8 11.8 L12 14 L11.2 11.8 L9 11 L11.2 10.2Z' fill='{Y}'/>",
        ["baguette"] = $"<path d='M5 19 L16 8' stroke='#8A5A44' stroke-width='2.6' stroke-linecap='round'/><path d='M5 19 L8 16' stroke='{W}' stroke-width='2.6' stroke-linecap='round'/><path d='M18 3 L19 6 L22 7 L19 8 L18 11 L17 8 L14 7 L17 6Z' fill='{Y}' stroke='{GS}' stroke-width='.8' stroke-linejoin='round'/><circle cx='20.5' cy='12' r='1' fill='{Y}'/><circle cx='12' cy='3.5' r='1' fill='{Y}'/>",
        ["arc"] = $"<path d='M6 3.5 C17 5 19 19 6 20.5' fill='none' stroke='#8A5A44' stroke-width='2.2' stroke-linecap='round'/><path d='M6 3.5 V20.5' stroke='{W}' stroke-width='.9'/><path d='M2.5 12 H21' stroke='{GS}' stroke-width='1.5' stroke-linecap='round'/><path d='M21 12 L17.5 9.5 M21 12 L17.5 14.5 M4 12 L2.5 10 M4 12 L2.5 14' stroke='{GS}' stroke-width='1.5' stroke-linecap='round'/>",
        ["fusee"] = $"<path d='M12 2 C16 5 17 10 16 15 H8 C7 10 8 5 12 2Z' fill='{Pale}' stroke='{PaleS}' stroke-width='1.2' stroke-linejoin='round'/><circle cx='12' cy='9' r='2' fill='{B}' stroke='{BS}' stroke-width='.8'/><path d='M8 13 L4.5 17.5 L8 16.5Z M16 13 L19.5 17.5 L16 16.5Z' fill='{R}' stroke='{RS}' stroke-width='1' stroke-linejoin='round'/><path d='M10 16 L12 21.5 L14 16Z' fill='#FF9A4E'/>",
        ["cerveau"] = $"<path d='M8 5 C5 5 3.5 8 5 10 C3 12 4 15.5 7 16 C8 19 12 19 12 19 C12 19 16 19 17 16 C20 15.5 21 12 19 10 C20.5 8 19 5 16 5 C14.5 3.5 10.5 3.5 8 5Z' fill='#FF9AD6' stroke='{PS}' stroke-width='1.2' stroke-linejoin='round'/><path d='M12 5 V19 M8 9 C10 9.5 10 11 8 12 M16 9 C14 9.5 14 11 16 12' fill='none' stroke='{PS}' stroke-width='1' stroke-linecap='round'/>",
        ["coeur-rouge"] = Heart_(R, RS),
        ["coeur-violet"] = Heart_("#B28DFF", "#7C3EC4"),
        ["coeur-jaune"] = Heart_(Gold, GS),
        ["trefle"] = $"<path d='M12 14 C12 18 13 20 15.5 21.5' fill='none' stroke='{GRS}' stroke-width='1.6' stroke-linecap='round'/><circle cx='8.5' cy='8.5' r='3.6' fill='{GR}' stroke='{GRS}' stroke-width='1'/><circle cx='15.5' cy='8.5' r='3.6' fill='{GR}' stroke='{GRS}' stroke-width='1'/><circle cx='8.5' cy='14.5' r='3.6' fill='{GR}' stroke='{GRS}' stroke-width='1'/><circle cx='15.5' cy='14.5' r='3.6' fill='{GR}' stroke='{GRS}' stroke-width='1'/><circle cx='12' cy='11.5' r='2' fill='{GR}'/>",
        ["musique"] = $"<path d='M9 17 V6 M19 15 V4' stroke='{W}' stroke-width='1.8' stroke-linecap='round'/><path d='M9 6 L19 4 V8 L9 10Z' fill='{B}' stroke='{BS}' stroke-width='1' stroke-linejoin='round'/><circle cx='7' cy='17.5' r='2.8' fill='{B}' stroke='{BS}' stroke-width='1'/><circle cx='17' cy='15.5' r='2.8' fill='{B}' stroke='{BS}' stroke-width='1'/>",
        ["champignon"] = $"<path d='M9 12 H15 V19 a2 2 0 0 1-2 2 H11 a2 2 0 0 1-2-2Z' fill='#FFF3D6' stroke='#C9B88A' stroke-width='1.1'/><path d='M3 12 C3 6 7 3 12 3 C17 3 21 6 21 12 Z' fill='{R}' stroke='{RS}' stroke-width='1.2' stroke-linejoin='round'/><circle cx='8' cy='8' r='1.6' fill='#fff'/><circle cx='14' cy='7' r='1.8' fill='#fff'/><circle cx='17.5' cy='10' r='1.2' fill='#fff'/>",
        // ---- décors de deck : créatures ----
        ["dragon"] = $"<path d='M9 6 L8 2.5 L11.5 5Z' fill='{Y}' stroke='{GS}' stroke-width='.8' stroke-linejoin='round'/><path d='M4 14 C4 9 8 5 13 5 L19 3 L18 8 C20 10 20.5 13 19 16 L21 20 L15 18 C10 20 4 19 4 14Z' fill='{GR}' stroke='{GRS}' stroke-width='1.2' stroke-linejoin='round'/><circle cx='13' cy='10' r='1.4' fill='{Ink}'/><circle cx='18.2' cy='12.5' r='.9' fill='{Ink}'/><path d='M8 14 L10 16 L12 14' fill='none' stroke='{GRS}' stroke-width='1.1' stroke-linejoin='round'/>",
        ["renard"] = Canine("#FF8A3C", "#C0541C", "#fff", Ink),
        ["loup"] = Canine("#8E96AA", "#5A6178", "#D9DEEA", Ink),
        ["aigle"] = $"<path d='M4 8 C4 4 9 2 13 3 C18 4 20 8 19 12 C18 16 14 19 10 19 L4 20 C6 16 4 12 4 8Z' fill='#8A5A44' stroke='#5A3A2C' stroke-width='1.2' stroke-linejoin='round'/><circle cx='13' cy='8.5' r='4.2' fill='#F2F4FA'/><path d='M16 8 L22 10 L16.5 12Z' fill='{G}' stroke='{GS}' stroke-width='.9' stroke-linejoin='round'/><circle cx='13.8' cy='8' r='.9' fill='{Ink}'/>",
        ["serpent"] = $"<path d='M6 20 C2 16 8 13 12 13 C18 13 18 8 13 7 C9 6 8 5 10 4' fill='none' stroke='{GRS}' stroke-width='4.4' stroke-linecap='round'/><path d='M6 20 C2 16 8 13 12 13 C18 13 18 8 13 7 C9 6 8 5 10 4' fill='none' stroke='{GR}' stroke-width='3' stroke-linecap='round'/><circle cx='10.5' cy='3.8' r='.8' fill='{Ink}'/><path d='M7.5 3.2 L6 2 M7.5 3.2 L6 4.4' stroke='{R}' stroke-width='.8' stroke-linecap='round'/>",
        ["chat"] = Canine("#FFC970", "#B8782B", "#FFF3D6", "#FF9AD6", $"<path d='M2 13 H7 M2 16 H7 M17 13 H22 M17 16 H22' stroke='{Ink}' stroke-width='.7' stroke-linecap='round'/>"),
        ["chien"] = $"<path d='M6 6 C2 6 2 14 5.5 14Z M18 6 C22 6 22 14 18.5 14Z' fill='#8A5A2E' stroke='#5A3A1A' stroke-width='1' stroke-linejoin='round'/><path d='M6 6 C8 4 16 4 18 6 V13 C18 18 15 20 12 20 C9 20 6 18 6 13Z' fill='#D9A066' stroke='#8A5A2E' stroke-width='1.2' stroke-linejoin='round'/><ellipse cx='12' cy='15.2' rx='4' ry='3' fill='#F5DDB8'/><circle cx='12' cy='13.8' r='1.4' fill='{Ink}'/><circle cx='9.5' cy='10.5' r='1' fill='{Ink}'/><circle cx='14.5' cy='10.5' r='1' fill='{Ink}'/>",
        ["licorne"] = $"<path d='M7 9 C4 10 4 15 6 17 C7 14 8 12 9.5 10Z' fill='{P}' stroke='{PS}' stroke-width='.8'/><path d='M5 21 L6 13 C6 8 10 5 14 6 L15 3 L16.5 6.5 C19 8 19 12 17 15 L14 16 L14 21Z' fill='#F4F0FF' stroke='{VL}' stroke-width='1.2' stroke-linejoin='round'/><path d='M13.7 6 L15.5 .8 L16.6 6.4Z' fill='{Y}' stroke='{GS}' stroke-width='.9' stroke-linejoin='round'/><circle cx='14' cy='9.5' r='.9' fill='{Ink}'/>",
        ["fantome"] = $"<path d='M5 21 V10 a7 7 0 0 1 14 0 V21 L16.5 18.5 L14 21 L12 18.5 L10 21 L7.5 18.5Z' fill='#F4F6FF' stroke='{PaleS}' stroke-width='1.2' stroke-linejoin='round'/><circle cx='9.5' cy='10' r='1.5' fill='{Ink}'/><circle cx='14.5' cy='10' r='1.5' fill='{Ink}'/><circle cx='12' cy='14' r='1.1' fill='{Ink}'/>",
        ["robot"] = $"<path d='M12 7 V3.8' stroke='#5E6F8C' stroke-width='1.4'/><circle cx='12' cy='3.2' r='1.5' fill='{R}'/><rect x='2.5' y='11' width='2' height='5' rx='1' fill='#5E6F8C'/><rect x='19.5' y='11' width='2' height='5' rx='1' fill='#5E6F8C'/><rect x='4' y='7' width='16' height='13' rx='3' fill='#AFC0D8' stroke='#5E6F8C' stroke-width='1.2'/><circle cx='9' cy='12.5' r='2' fill='{B}'/><circle cx='15' cy='12.5' r='2' fill='{B}'/><path d='M9 17 H15' stroke='{D}' stroke-width='1.6' stroke-linecap='round'/>",
        ["extraterrestre"] = $"<path d='M12 3 C18 3 20 9 18 14 C16.5 18 14 21 12 21 C10 21 7.5 18 6 14 C4 9 6 3 12 3Z' fill='{GR}' stroke='{GRS}' stroke-width='1.2' stroke-linejoin='round'/><path d='M6.5 10 C9 10 10.5 12.5 10 14 C8 13.5 6.5 12 6.5 10Z M17.5 10 C15 10 13.5 12.5 14 14 C16 13.5 17.5 12 17.5 10Z' fill='{Ink}'/>",
        ["diable"] = $"<path d='M5 3 L9.5 8 L5.5 9.5Z M19 3 L14.5 8 L18.5 9.5Z' fill='{R}' stroke='{RS}' stroke-width='1' stroke-linejoin='round'/><circle cx='12' cy='13.5' r='8' fill='#B84AD6' stroke='#7A2C96' stroke-width='1.2'/><path d='M7.5 11 L10.5 12.2 M16.5 11 L13.5 12.2' stroke='{Ink}' stroke-width='1.5' stroke-linecap='round'/><path d='M8 17 Q12 19.5 16 17' fill='none' stroke='{Ink}' stroke-width='1.4' stroke-linecap='round'/>",
        ["cool"] = $"<circle cx='12' cy='12' r='9.5' fill='{Gold}' stroke='{GS}' stroke-width='1.2'/><rect x='4.5' y='9' width='6.5' height='5' rx='2' fill='{Ink}'/><rect x='13' y='9' width='6.5' height='5' rx='2' fill='{Ink}'/><path d='M11 10.5 H13' stroke='{Ink}' stroke-width='1.2'/><path d='M8 17 Q12 20 16 17' fill='none' stroke='{D}' stroke-width='1.5' stroke-linecap='round'/>",
        ["clown"] = $"<circle cx='4.5' cy='9' r='3.3' fill='{R}'/><circle cx='19.5' cy='9' r='3.3' fill='{R}'/><circle cx='12' cy='12.5' r='8.5' fill='#FFF3E8' stroke='{PaleS}' stroke-width='1.2'/><circle cx='9' cy='10' r='1.2' fill='{Ink}'/><circle cx='15' cy='10' r='1.2' fill='{Ink}'/><circle cx='12' cy='13.5' r='2.4' fill='{R}'/><path d='M8.5 17.5 Q12 20 15.5 17.5' fill='none' stroke='{R}' stroke-width='1.6' stroke-linecap='round'/>",
        ["froid"] = $"<circle cx='12' cy='12' r='9.5' fill='#BEE6FF' stroke='{B}' stroke-width='1.2'/><path d='M7.5 10.5 H10.5 M13.5 10.5 H16.5' stroke='{Ink}' stroke-width='1.6' stroke-linecap='round'/><path d='M8.5 16.5 L10 15 L11.5 16.5 L13 15 L14.5 16.5 L16 15' fill='none' stroke='{D}' stroke-width='1.3' stroke-linecap='round' stroke-linejoin='round'/><circle cx='5.5' cy='5' r='1' fill='#fff'/><circle cx='19' cy='4.5' r='.8' fill='#fff'/>",
        ["tete-qui-explose"] = $"<path d='M12 .8 L13.2 4.5 L17 3.5 L15 6.5 L12 7 L9 6.5 L7 3.5 L10.8 4.5Z' fill='{Orange}' stroke='{OrangeS}' stroke-width='.7' stroke-linejoin='round'/><circle cx='12' cy='14' r='7.8' fill='{Gold}' stroke='{GS}' stroke-width='1.2'/><circle cx='9' cy='13' r='2.2' fill='#fff' stroke='{GS}' stroke-width='.8'/><circle cx='15' cy='13' r='2.2' fill='#fff' stroke='{GS}' stroke-width='.8'/><circle cx='9' cy='13' r='.9' fill='{Ink}'/><circle cx='15' cy='13' r='.9' fill='{Ink}'/><circle cx='12' cy='18.3' r='1.7' fill='{D}'/>",
    };

    // Ancien émoji (ou ancien caractère) → icône. Les variantes « ️ » (sélecteur d'emoji) sont retirées avant la recherche.
    private static readonly Dictionary<string, string> ByEmoji = new()
    {
        ["⚠"] = "avertissement", ["🔒"] = "cadenas", ["🔍"] = "loupe", ["❓"] = "interrogation", ["❔"] = "interrogation", ["🔔"] = "cloche",
        ["🔊"] = "son", ["💾"] = "disquette", ["🎨"] = "palette", ["🎮"] = "manette", ["🗑"] = "corbeille", ["📁"] = "dossier",
        ["🗂"] = "pile", ["📌"] = "epingle", ["📝"] = "note", ["🔄"] = "actualiser", ["📄"] = "page", ["🕒"] = "horloge", ["🖼"] = "image",
        ["✏"] = "crayon", ["📐"] = "regle", ["👁"] = "oeil", ["✨"] = "etincelles", ["🎁"] = "cadeau", ["🌈"] = "arcenciel", ["👑"] = "couronne",
        ["🏷"] = "etiquette", ["⭕"] = "cercle", ["🚩"] = "drapeau", ["🏆"] = "trophee", ["⭐"] = "etoile", ["🎲"] = "de", ["🃏"] = "joker",
        ["💬"] = "bulle", ["🥇"] = "medaille-or", ["🥈"] = "medaille-argent", ["🥉"] = "medaille-bronze", ["🌠"] = "etoile-filante",
        ["☄"] = "pluie-etoiles", ["♾"] = "infini", ["✦"] = "etoile4",
        ["🔥"] = "flamme", ["💧"] = "goutte", ["🌿"] = "feuille", ["⚡"] = "eclair", ["🌙"] = "lune", ["🌞"] = "soleil", ["🌪"] = "tornade",
        ["🌋"] = "volcan", ["🌊"] = "vague", ["💀"] = "crane", ["💎"] = "gemme", ["🌟"] = "etoile-brillante", ["💥"] = "explosion",
        ["🎯"] = "cible", ["🧪"] = "fiole", ["🔮"] = "boule", ["🪄"] = "baguette", ["🏹"] = "arc", ["🚀"] = "fusee", ["🧠"] = "cerveau",
        ["❤"] = "coeur-rouge", ["💜"] = "coeur-violet", ["💛"] = "coeur-jaune", ["🍀"] = "trefle", ["🎵"] = "musique", ["🍄"] = "champignon",
        ["🐉"] = "dragon", ["🦊"] = "renard", ["🐺"] = "loup", ["🦅"] = "aigle", ["🐍"] = "serpent", ["🐱"] = "chat", ["🐶"] = "chien",
        ["🦄"] = "licorne", ["👻"] = "fantome", ["🤖"] = "robot", ["👽"] = "extraterrestre", ["😈"] = "diable", ["😎"] = "cool", ["🤡"] = "clown",
        ["🥶"] = "froid", ["🤯"] = "tete-qui-explose",
        // Symboles de texte.
        ["★"] = "etoile-couleur", ["☆"] = "etoile-vide", ["♥"] = "coeur-vert", ["✕"] = "croix", ["✘"] = "croix", ["✗"] = "croix",
        ["✓"] = "coche", ["✔"] = "coche", ["▾"] = "chevron-bas", ["▴"] = "chevron-haut", ["▲"] = "tri-haut", ["▼"] = "tri-bas",
        ["←"] = "fleche-gauche", ["→"] = "fleche-droite", ["◀"] = "page-gauche", ["▶"] = "page-droite", ["↶"] = "annuler", ["↷"] = "retablir",
        ["↺"] = "reinitialiser", ["☰"] = "liste", ["▦"] = "grille", ["▤"] = "tableau", ["●"] = "puce", ["◆"] = "losange",
    };

    private static readonly Dictionary<string, Item[]> Cache = new();

    /// <summary>Retire le sélecteur d'emoji (U+FE0F), qui suit certains émoji et n'a pas d'image propre.</summary>
    public static string Clean(string? s) => (s ?? "").Replace("️", "").Trim();

    /// <summary>Nom de l'icône pour un émoji ou un nom d'icône, ou <c>null</c> si rien ne correspond.</summary>
    public static string? Resolve(string? glyph)
    {
        var g = Clean(glyph);
        if (g.Length == 0) return null;
        if (ByEmoji.TryGetValue(g, out var k)) return k;
        return Sources.ContainsKey(g) ? g : null;
    }

    /// <summary>Si le texte commence par un émoji connu : l'icône et le texte restant (sans l'espace qui suit).</summary>
    public static (string Key, string Tail)? SplitLeading(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var e = StringInfo.GetNextTextElementLength(text);
        var head = Clean(text[..e]);
        // Un émoji peut compter deux éléments de texte quand il est suivi de U+FE0F : Clean s'en occupe, on l'avale ici aussi.
        var len = e;
        if (len < text.Length && text[len] == '️') len++;
        if (!ByEmoji.TryGetValue(head, out var key)) return null;
        return (key, text[len..].TrimStart());
    }

    /// <summary>La place réservée à une icône dans une ligne : un cadratin, tenu par un « gluon » pour compter même en fin de ligne.</summary>
    public const string Slot = "\u2003\u2060";

    /// <summary>
    /// Remplace chaque émoji ou symbole connu par une place vide (<see cref="Slot"/>) et dit où peindre quelle icône.
    /// </summary>
    public static (string Text, IReadOnlyList<(int Index, string Key)> Icons) Reserve(string? text)
    {
        var icons = new List<(int, string)>();
        if (string.IsNullOrEmpty(text)) return (text ?? "", icons);
        var result = new System.Text.StringBuilder();
        var it = StringInfo.GetTextElementEnumerator(text);
        while (it.MoveNext())
        {
            var element = it.GetTextElement();
            if (element == "\uFE0F") continue;
            if (!ByEmoji.TryGetValue(Clean(element), out var key)) { result.Append(element); continue; }
            icons.Add((result.Length, key));
            result.Append(Slot);
        }
        return (result.ToString(), icons);
    }

    public static IReadOnlyCollection<string> Keys => Sources.Keys;

    public static Item[] Get(string key)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(key, out var items)) Cache[key] = items = Sources.TryGetValue(key, out var src) ? Parse(src) : [];
            return items;
        }
    }

    // ---------------------------------------------------------------- lecture du dessin
    private static Item[] Parse(string src)
    {
        var list = new List<Item>();
        foreach (var e in XElement.Parse("<g>" + src.Replace("'", "\"") + "</g>").Elements())
        {
            Geometry? geo;
            try
            {
                geo = e.Name.LocalName switch
                {
                    "path" => Geometry.Parse(A(e, "d")),
                    "circle" => Ellipse(N(e, "cx"), N(e, "cy"), N(e, "r"), N(e, "r")),
                    "ellipse" => Ellipse(N(e, "cx"), N(e, "cy"), N(e, "rx"), N(e, "ry")),
                    "rect" => new RectangleGeometry(new Rect(N(e, "x"), N(e, "y"), N(e, "width"), N(e, "height")), N(e, "rx"), N(e, "ry") is var ry and > 0 ? ry : N(e, "rx")),
                    _ => null,
                };
            }
            catch (FormatException) { continue; }   // un dessin mal écrit ne doit jamais faire tomber l'affichage
            if (geo is null) continue;
            var opacity = e.Attribute("opacity") is { } o ? double.Parse(o.Value, CultureInfo.InvariantCulture) : 1;
            // Comme en SVG : sans « fill », la forme est pleine (noire) ; seul un trait sans remplissage reste vide.
            var fillColor = A(e, "fill", e.Attribute("stroke") is null ? "#000000" : "none");
            var fill = fillColor == "currentColor" ? null : Paint(fillColor, N(e, "fill-opacity", 1) * opacity);
            var strokeColor = A(e, "stroke", "none");
            IPen? pen = null;
            if (strokeColor != "none")
            {
                var cap = A(e, "stroke-linecap", "butt") switch { "round" => PenLineCap.Round, "square" => PenLineCap.Square, _ => PenLineCap.Flat };
                var join = A(e, "stroke-linejoin", "miter") switch { "round" => PenLineJoin.Round, "bevel" => PenLineJoin.Bevel, _ => PenLineJoin.Miter };
                pen = new Pen(strokeColor == "currentColor" ? Brushes.White : Paint(strokeColor, N(e, "stroke-opacity", 1) * opacity), N(e, "stroke-width", 1), lineCap: cap, lineJoin: join);
            }
            (double, double, double)? rot = null;
            if (e.Attribute("transform") is { } t) rot = Transform(t.Value, out var tr) ? tr : null;
            if (e.Attribute("transform") is { } t2 && rot is null) geo = Apply(geo, t2.Value);
            list.Add(new Item(geo, fill, pen, rot) { FillCurrent = fillColor == "currentColor", StrokeCurrent = strokeColor == "currentColor" });
        }
        return [.. list];
    }

    private static string A(XElement e, string name, string def = "") => e.Attribute(name)?.Value ?? def;
    private static double N(XElement e, string name, double def = 0) => e.Attribute(name) is { } a ? double.Parse(a.Value, CultureInfo.InvariantCulture) : def;
    private static EllipseGeometry Ellipse(double cx, double cy, double rx, double ry) => new(new Rect(cx - rx, cy - ry, rx * 2, ry * 2));

    private static IBrush? Paint(string color, double opacity)
    {
        if (color == "none") return null;
        var c = Color.Parse(color);
        return new ImmutableSolidColorBrush(Color.FromArgb((byte)Math.Round(c.A * Math.Clamp(opacity, 0, 1)), c.R, c.G, c.B));
    }

    // « rotate(a cx cy) » : gardé comme rotation à appliquer au dessin.
    private static bool Transform(string text, out (double, double, double) rot)
    {
        rot = default;
        if (!text.StartsWith("rotate(")) return false;
        var p = text[7..^1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        rot = (double.Parse(p[0], CultureInfo.InvariantCulture), double.Parse(p[1], CultureInfo.InvariantCulture), double.Parse(p[2], CultureInfo.InvariantCulture));
        return true;
    }

    // « translate(x y) scale(s) » : appliqué directement à la forme.
    private static Geometry Apply(Geometry geo, string text)
    {
        var m = Matrix.Identity;
        foreach (var part in text.Split(')', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = part.IndexOf('(');
            var name = part[..i].Trim();
            var v = part[(i + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            if (name == "translate") m = Matrix.CreateTranslation(v[0], v.Length > 1 ? v[1] : 0) * m;
            else if (name == "scale") m = Matrix.CreateScale(v[0], v.Length > 1 ? v[1] : v[0]) * m;
        }
        var clone = geo.Clone();
        clone.Transform = new MatrixTransform(m);
        return clone;
    }
}
