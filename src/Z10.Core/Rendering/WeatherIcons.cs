namespace Z10.Core.Rendering;

/// <summary>
/// Animierte Wettersymbole in 8 × 8 und 16 × 16 Pixeln: Sonnenstrahlen blinken, Regen und Schnee fallen,
/// Blitze zucken, Nebel und Wind ziehen vorbei. Namen: „rain-anim“ (8 px) bzw. „rain-anim-16“ (16 px);
/// „weather-anim“ / „weather-anim-16“ wechseln zusätzlich mit der Wetterlage.
/// </summary>
public static class WeatherIcons
{
    public const string Suffix8 = "-anim";
    public const string Suffix16 = "-anim-16";
    public const string Status8 = "weather-anim";
    public const string Status16 = "weather-anim-16";

    public static readonly string[] Kinds = { "sun", "moon", "cloud", "cloud-sun", "cloud-moon", "fog", "rain", "snow", "thunder", "wind" };

    /// <summary>Alle Namen für die Symbolauswahl (8 px, dann 16 px).</summary>
    public static IEnumerable<string> Names(int size) =>
        Kinds.Select(k => k + (size == 16 ? Suffix16 : Suffix8)).Prepend(size == 16 ? Status16 : Status8);

    /// <summary>Gehört der Name zu einem animierten Wettersymbol (auch die wechselnden)?</summary>
    public static bool IsAnimatedName(string spec)
    {
        spec = spec.Trim();
        return Parse(spec, out _, out _) || spec.Equals(Status8, StringComparison.OrdinalIgnoreCase)
               || spec.Equals(Status16, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Parse(string spec, out string kind, out int size)
    {
        kind = "";
        size = 8;
        string s = spec.Trim().ToLowerInvariant();
        if (s.EndsWith(Suffix16)) { size = 16; s = s[..^Suffix16.Length]; }
        else if (s.EndsWith(Suffix8)) s = s[..^Suffix8.Length];
        else return false;
        kind = s;
        return Array.IndexOf(Kinds, s) >= 0;
    }

    public static bool TryRender(string spec, long timeMs, out MonoBitmap bmp)
    {
        bmp = null!;
        if (!Parse(spec, out var kind, out var size)) return false;
        bmp = size == 16 ? Render16(kind, timeMs) : Render8(kind, timeMs);
        return true;
    }

    // ------------------------------------------------------------------------------------------------- 8 × 8

    private static readonly string[] Cloud8Top = { "...##...", "..#..##.", ".#.....#", "#......#", ".######." };

    private static MonoBitmap Render8(string kind, long t)
    {
        var b = new MonoBitmap(8, 8);
        switch (kind)
        {
            case "sun":
                Art(b, (t / 500) % 2 == 0
                    ? new[] { "...##...", "........", "...##...", "#.####.#", "#.####.#", "...##...", "........", "...##..." }
                    : new[] { "#......#", ".#....#.", "...##...", "..####..", "..####..", "...##...", ".#....#.", "#......#" });
                break;
            case "moon":
                Art(b, new[] { "..###...", ".##.....", "##......", "##......", "##......", "##.....#", ".##...##", "..####.." });
                Star8(b, 6, 1, t, 0);
                break;
            case "cloud":
                Art(b, new[] { "...##...", "..#..##.", ".#.....#", "#......#", "#......#", ".######." }, 0, (t / 700) % 2 == 0 ? 1 : 2);
                break;
            case "cloud-sun":
                Art(b, new[] { "........", ".###....", "##.##...", ".#.###..", "..#...#.", ".#.....#", ".######.", "........" });
                if ((t / 500) % 2 == 0) { b[0, 0] = true; b[2, 0] = true; b[0, 2] = true; }
                else { b[1, 0] = false; b[0, 1] = true; b[3, 0] = true; }
                break;
            case "cloud-moon":
                Art(b, new[] { ".##.....", "#.......", "#..###..", "#.#...#.", ".#.....#", "#......#", ".######.", "........" });
                Star8(b, 6, 0, t, 1);
                break;
            case "fog":
                for (int row = 0; row < 4; row++)
                {
                    int y = 1 + row * 2;
                    int shift = (int)((t / 250 + row * 2) % 8) * (row % 2 == 0 ? 1 : -1);
                    for (int x = 0; x < 8; x++)
                        b[x, y] = Mod(x + shift, 8) < 6;
                }
                break;
            case "rain":
                Art(b, Cloud8Top);
                {
                    long p = t / 160;
                    foreach (var (x, k) in new[] { (1, 0), (3, 2), (5, 1), (7, 0) })
                        b[x, 5 + (int)((p + k) % 3)] = true;
                }
                break;
            case "snow":
                Art(b, Cloud8Top);
                {
                    long p = t / 350;
                    foreach (var (x, k) in new[] { (1, 0), (4, 1), (6, 2) })
                    {
                        int step = (int)((p + k) % 3);
                        b[Math.Clamp(x + (step == 1 ? 1 : 0), 0, 7), 5 + step] = true;
                    }
                }
                break;
            case "thunder":
                Art(b, Cloud8Top);
                if ((t / 120) % 10 is 0 or 1 or 4)
                {
                    b[3, 4] = false; b[4, 4] = false;
                    Art(b, new[] { "....#...", "...##...", "..##....", "...#...." }, 0, 4, keep: true);
                }
                break;
            case "wind":
                for (int row = 0; row < 3; row++)
                {
                    int y = 1 + row * 3;
                    int p = (int)((t / 120 + row * 3) % 10);
                    for (int x = 0; x < 8; x++)
                    {
                        int d = Mod(x - p, 10);
                        b[x, y] = d < 5;
                    }
                }
                break;
        }
        return b;
    }

    private static void Star8(MonoBitmap b, int x, int y, long t, int phase)
    {
        bool big = (t / 600 + phase) % 3 == 0;
        b[x, y] = true;
        if (!big) return;
        foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
            if (x + dx is >= 0 and < 8 && y + dy is >= 0 and < 8) b[x + dx, y + dy] = true;
    }

    // ----------------------------------------------------------------------------------------------- 16 × 16

    private static MonoBitmap Render16(string kind, long t)
    {
        var b = new MonoBitmap(16, 16);
        switch (kind)
        {
            case "sun":
                Sun(b, 8, 8, 3.2, 5, 7, t);
                break;
            case "moon":
                Moon(b, 7, 8, 6.2, 3.6, -2.6);
                Star16(b, 13, 3, t, 0);
                Star16(b, 14, 10, t, 1);
                break;
            case "cloud":
                // schwebt auf und ab (seitlich würde die Wolke am Rand abgeschnitten)
                Cloud(b, 0, (t / 800) % 2 == 0 ? 1 : 2);
                break;
            case "cloud-sun":
                Sun(b, 5, 5, 2.2, 3.4, 5, t);
                Cloud(b, 2, 3, scale: 0.85);
                break;
            case "cloud-moon":
                Moon(b, 5, 5, 4.2, 2.4, -1.8);
                Star16(b, 12, 2, t, 0);
                Cloud(b, 2, 3, scale: 0.85);
                break;
            case "fog":
                for (int row = 0; row < 5; row++)
                {
                    int y = 2 + row * 3;
                    double shift = Math.Sin(t / 700.0 + row * 1.3) * 2.5;
                    int x0 = (int)Math.Round(1 + shift + (row % 2) * 2), len = 11;
                    for (int x = x0; x < x0 + len; x++)
                        if (x is >= 0 and < 16) b[x, y] = true;
                }
                break;
            case "rain":
                Cloud(b, 0, -2);
                {
                    long p = t / 110;
                    foreach (var (x, k) in new[] { (3, 0), (6, 3), (9, 1), (12, 4) })
                    {
                        int y = 10 + (int)((p + k) % 6);
                        Px(b, x, y); Px(b, x - 1, y + 1);
                    }
                }
                break;
            case "snow":
                Cloud(b, 0, -2);
                {
                    long p = t / 260;
                    foreach (var (x, k) in new[] { (3, 0), (8, 2), (12, 4) })
                    {
                        int step = (int)((p + k) % 5);
                        int fx = x + (step % 4 == 1 ? 1 : step % 4 == 3 ? -1 : 0), fy = 11 + step;
                        Px(b, fx, fy); Px(b, fx - 1, fy); Px(b, fx + 1, fy); Px(b, fx, fy - 1); Px(b, fx, fy + 1);
                    }
                }
                break;
            case "thunder":
                Cloud(b, 0, -2);
                if ((t / 110) % 12 is 0 or 1 or 4 or 5)
                {
                    b.DrawLine(9, 9, 6, 12);
                    b.DrawLine(6, 12, 10, 12);
                    b.DrawLine(10, 12, 7, 15);
                    if ((t / 110) % 12 is 0 or 4) { Px(b, 8, 15); Px(b, 6, 14); }
                }
                break;
            case "wind":
                for (int row = 0; row < 3; row++)
                {
                    int y = 3 + row * 5;
                    int p = (int)((t / 90 + row * 5) % 20);
                    for (int x = 0; x < 16; x++)
                        if (Mod(x - p, 20) < 9) b[x, y] = true;
                    // Wirbel am Ende eines Streifens
                    int end = Mod(p + 8, 20);
                    if (end is >= 1 and < 15) { Px(b, end + 1, y - 1); Px(b, end, y - 2); Px(b, end - 1, y - 1); }
                }
                break;
        }
        return b;
    }

    private static void Sun(MonoBitmap b, double cx, double cy, double r, double r1, double r2, long t)
    {
        Disk(b, cx, cy, r, true);
        // Strahlen drehen sich in 4 Schritten um je 22,5°
        double offset = (t / 250 % 4) * Math.PI / 8;
        for (int i = 0; i < 8; i++)
        {
            double a = offset + i * Math.PI / 4;
            b.DrawLine((int)Math.Round(cx + Math.Cos(a) * r1), (int)Math.Round(cy + Math.Sin(a) * r1),
                       (int)Math.Round(cx + Math.Cos(a) * r2), (int)Math.Round(cy + Math.Sin(a) * r2));
        }
    }

    private static void Moon(MonoBitmap b, double cx, double cy, double r, double cutR, double cutOffset)
    {
        for (int y = 0; y < b.Height; y++)
            for (int x = 0; x < b.Width; x++)
            {
                double dx = x - cx, dy = y - cy;
                double ex = x - (cx - cutOffset), ey = y - (cy + cutOffset);
                if (dx * dx + dy * dy <= r * r && ex * ex + ey * ey > cutR * cutR * 2.2) b[x, y] = true;
            }
    }

    private static void Star16(MonoBitmap b, int x, int y, long t, int phase)
    {
        int s = (int)((t / 450 + phase * 2) % 4);
        Px(b, x, y);
        if (s == 0) return;
        Px(b, x - 1, y); Px(b, x + 1, y); Px(b, x, y - 1); Px(b, x, y + 1);
        if (s == 2) { Px(b, x - 2, y); Px(b, x + 2, y); Px(b, x, y - 2); Px(b, x, y + 2); }
    }

    /// <summary>Wolke als Umriss; was darunter liegt (z. B. die Sonne), wird überdeckt.</summary>
    private static void Cloud(MonoBitmap b, int ox, int oy, double scale = 1)
    {
        bool In(double x, double y)
        {
            x = (x - ox) / scale; y = (y - oy) / scale;
            if (y > 12.5) return false;
            static bool C(double x, double y, double cx, double cy, double r) => (x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r;
            return C(x, y, 4.5, 9.5, 3.3) || C(x, y, 8.5, 7, 4.6) || C(x, y, 12, 9.5, 3.3) || (y >= 9.5 && x >= 4.5 && x <= 12);
        }
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                if (!In(x, y)) continue;
                bool edge = !In(x - 1, y) || !In(x + 1, y) || !In(x, y - 1) || !In(x, y + 1);
                b[x, y] = edge;
            }
    }

    private static void Disk(MonoBitmap b, double cx, double cy, double r, bool filled)
    {
        for (int y = 0; y < b.Height; y++)
            for (int x = 0; x < b.Width; x++)
            {
                double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                if (filled ? d <= r : Math.Abs(d - r) < 0.6) b[x, y] = true;
            }
    }

    // ------------------------------------------------------------------------------------------------ Helfer

    private static void Art(MonoBitmap b, string[] rows, int ox = 0, int oy = 0, bool keep = false)
    {
        for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
            {
                int px = x + ox, py = y + oy;
                if (px < 0 || py < 0 || px >= b.Width || py >= b.Height) continue;
                if (rows[y][x] == '#') b[px, py] = true;
                else if (!keep) b[px, py] = b[px, py];
            }
    }

    private static void Px(MonoBitmap b, int x, int y)
    {
        if (x >= 0 && y >= 0 && x < b.Width && y < b.Height) b[x, y] = true;
    }

    private static int Mod(long a, int m) => (int)(((a % m) + m) % m);
}
