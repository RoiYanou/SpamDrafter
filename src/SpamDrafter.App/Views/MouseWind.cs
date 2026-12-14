using Avalonia;
using Avalonia.Controls;

namespace SpamDrafter.App.Views;

/// <summary>
/// Ce que le déplacement de la souris fait aux particules : une « énergie » qui monte quand elle bouge et retombe quand elle s'arrête.
/// Chaque particule décide comment réagir (poussée comme par un souffle, attirée, mise en fuite, plus brillante).
/// </summary>
public static class MouseWind
{
    private static Point? _at;
    private static double _energy;
    private static long _when;

    /// <summary>Force générale des poussées : à baisser si les particules paraissent bousculées.</summary>
    private const double Strength = 0.35;
    // Valeurs lissées : la souris vue par les particules suit la vraie avec un léger retard, sans à-coups.
    private static Point? _soft;
    private static double _softEnergy;
    private static long _softWhen;

    public static void Move(Point inWindow)
    {
        if (_at is { } last) _energy = Math.Min(1, Energy + Math.Sqrt(Math.Pow(inWindow.X - last.X, 2) + Math.Pow(inWindow.Y - last.Y, 2)) / 300);
        _at = inWindow;
        _when = Environment.TickCount64;
    }

    public static void Leave() => _at = null;

    private static double Energy => _energy * Math.Exp(-(Environment.TickCount64 - _when) / 900.0);

    /// <summary>La souris vue depuis un contrôle, à un instant donné (à prendre une fois par image).</summary>
    public readonly record struct Gust(Point? At, double Power)
    {
        /// <summary>Proximité de 0 (loin ou souris immobile) à 1 (sur la particule).</summary>
        public double Near(Point p, double radius)
        {
            if (At is not { } m || Power < 0.01) return 0;
            var d = Math.Sqrt((p.X - m.X) * (p.X - m.X) + (p.Y - m.Y) * (p.Y - m.Y));
            return d >= radius ? 0 : Math.Pow(1 - d / radius, 1.5) * Power;
        }

        /// <summary>Écarte la particule tant que la souris est proche, même immobile (animal craintif).</summary>
        public Point Flee(Point p, double radius, double amount)
        {
            if (At is not { } m) return p;
            double dx = p.X - m.X, dy = p.Y - m.Y, d = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            if (d >= radius) return p;
            var move = amount * Math.Pow(1 - d / radius, 2);
            return new Point(p.X + dx / d * move, p.Y + dy / d * move);
        }

        /// <summary>Pour ce qui tombe : décalé sur le côté seulement, la hauteur ne change jamais (rien ne remonte).</summary>
        public Point Aside(Point p, double radius, double amount)
        {
            var near = Near(p, radius);
            if (near <= 0 || At is not { } m) return p;
            // Progressif près de l'axe de la souris : la particule ne saute pas d'un côté à l'autre.
            return new Point(p.X + Math.Clamp((p.X - m.X) / 30, -1, 1) * amount * near * Strength, p.Y);
        }

        /// <summary>Écarte la particule de la souris (<paramref name="amount"/> négatif : l'attire).</summary>
        public Point Push(Point p, double radius, double amount)
        {
            var near = Near(p, radius);
            if (near <= 0 || At is not { } m) return p;
            double dx = p.X - m.X, dy = p.Y - m.Y, d = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            // En attraction, on ne dépasse jamais la souris.
            var move = amount < 0 ? -Math.Min(d * 0.8, -amount * near * Strength) : amount * near * Strength;
            return new Point(p.X + dx / d * move, p.Y + dy / d * move);
        }
    }

    public static Gust For(Visual v)
    {
        Smooth();
        return _soft is { } m && !Motion.Reduce && TopLevel.GetTopLevel(v) is { } top && top.TranslatePoint(m, v) is { } local
            ? new Gust(local, _softEnergy) : default;
    }

    private static void Smooth()
    {
        var now = Environment.TickCount64;
        var k = 1 - Math.Exp(-(now - _softWhen) / 220.0);
        _softWhen = now;
        _softEnergy += (Energy - _softEnergy) * k;
        _soft = _at is not { } m ? null : _soft is not { } s ? m : new Point(s.X + (m.X - s.X) * k, s.Y + (m.Y - s.Y) * k);
    }
}

/// <summary>
/// Décalage de côté des particules qui tombent, retenu pour chacune : il change petit à petit, quelle que soit la vitesse de la souris
/// (au plus un pixel par image), puis revient de la même façon.
/// </summary>
public sealed class SideDrift
{
    private const double MaxStep = 1;
    private readonly Dictionary<int, (double Off, double Y, double Time)> _state = new();

    public Point Move(int key, Point p, MouseWind.Gust gust, double radius, double amount, double time)
    {
        // Une particule qui repart d'en haut repart sans décalage.
        if (!_state.TryGetValue(key, out var a) || p.Y < a.Y - 40) a = (0, p.Y, time);
        var off = a.Off;
        if (time != a.Time)
            off += Math.Clamp((gust.Aside(p, radius, amount).X - p.X - off) * 0.08, -MaxStep, MaxStep);
        _state[key] = (off, p.Y, time);
        return new Point(p.X + off, p.Y);
    }
}
