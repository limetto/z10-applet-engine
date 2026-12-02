namespace Z10.Core.Rendering;

/// <summary>
/// Symbole für den Symbol-Baustein:
///   - eingebaute Pixel-Symbole (8 × 8, einige 16 × 16) per Name, z. B. "cpu", "fan", "speaker"
///   - eigene Hex-Zeilen, z. B. "18 3C 7E FF FF 7E 3C 18" (8 px breit) oder "0FF0 1008 …" (16 px breit)
///   - importierte Grafiken "img:&lt;Name&gt;" (auch animiert), siehe <see cref="ImageLibrary"/>
/// </summary>
public static class Icons
{
    public const string ImagePrefix = "img:";

    /// <summary>Kategorie → Symbole, für die Auswahl im Editor.</summary>
    public static readonly IReadOnlyList<(string Category, string[] Names)> Categories = new[]
    {
        ("Hardware", new[] { "cpu", "gpu", "ram", "disk", "fan", "temp", "bolt", "plug", "battery", "monitor", "keyboard", "mouse", "gamepad", "net", "wifi" }),
        ("Audio & Medien", new[] { "speaker", "speaker-mute", "mic", "mic-mute", "headphones", "music", "play", "pause", "stop", MediaStatus }),
        ("Status", new[] { "check", "cross", "warn", "info", "bell", "lock", "unlock", "gear", "clock", "up", "down", "left", "right" }),
        ("Wetter & Haus", new[] { "sun", "moon", "cloud", "cloud-sun", "cloud-moon", "fog", "rain", "snow", "thunder", "wind", WeatherStatus, "house", "drop", "flame", "leaf", "car" }),
        ("Wetter animiert", WeatherIcons.Names(8).ToArray()),
        ("Wetter animiert (16 px)", WeatherIcons.Names(16).ToArray()),
        ("Sonstiges", new[] { "heart", "star", "mail", "chart", "smile", "skull", "ghost", "invader" }),
        ("Groß (16 px)", new[] { "cpu-16", "fan-16", "temp-16", "speaker-16", "z10-16" }),
    };

    /// <summary>Wechselt je nach Medienwiedergabe zwischen „play“, „pause“ und „stop“.</summary>
    public const string MediaStatus = "media-status";

    /// <summary>Symbol für den Stand der Wiedergabe.</summary>
    public static string ForMediaStatus(Media.MediaStatus status) => status switch
    {
        Media.MediaStatus.Playing => "play",
        Media.MediaStatus.Paused => "pause",
        _ => "stop",
    };

    /// <summary>Wechselt je nach Wetterlage (Sonne, Wolken, Regen …).</summary>
    public const string WeatherStatus = "weather";

    public static string ForWeather(Weather.WeatherCondition c, bool isDay) => c switch
    {
        Weather.WeatherCondition.Clear => isDay ? "sun" : "moon",
        Weather.WeatherCondition.PartlyCloudy => isDay ? "cloud-sun" : "cloud-moon",
        Weather.WeatherCondition.Fog => "fog",
        Weather.WeatherCondition.Wind => "wind",
        Weather.WeatherCondition.Drizzle or Weather.WeatherCondition.Rain => "rain",
        Weather.WeatherCondition.Sleet or Weather.WeatherCondition.Snow or Weather.WeatherCondition.Hail => "snow",
        Weather.WeatherCondition.Thunderstorm => "thunder",
        _ => "cloud",
    };

    private static readonly Dictionary<string, string[]> Art = new(StringComparer.OrdinalIgnoreCase)
    {
        // ---------- Hardware ----------
        ["cpu"] = new[] { ".#.#.#..", "#######.", "#.....#.", "#.###.##", "#.###.#.", "#.....##", "#######.", ".#.#.#.." },
        ["gpu"] = new[] { "........", "########", "#......#", "#.##.#.#", "#.##.#.#", "#......#", "########", ".#....#." },
        ["ram"] = new[] { "........", "########", "#.#.#.##", "#.#.#.##", "########", "#......#", "########", "........" },
        ["disk"] = new[] { ".######.", "#......#", "#......#", "#......#", "########", "#......#", "#....#.#", ".######." },
        ["fan"] = new[] { "..###...", "...##..#", "#..##.##", "###..###", "###..###", "##.##..#", "#..##...", "...###.." },
        ["temp"] = new[] { "...##...", "..#..#..", "..#..#..", "..####..", "..####..", ".######.", ".######.", "..####.." },
        ["bolt"] = new[] { "....##..", "...##...", "..##....", ".######.", "....##..", "...##...", "..##....", ".#......" },
        ["plug"] = new[] { "..#..#..", "..#..#..", ".######.", ".######.", ".######.", "..####..", "...##...", "...##..." },
        ["battery"] = new[] { "........", "#######.", "#.##.###", "#.##.#.#", "#.##.#.#", "#.##.###", "#######.", "........" },
        ["monitor"] = new[] { "########", "#......#", "#......#", "#......#", "#......#", "########", "...##...", "..####.." },
        ["keyboard"] = new[] { "........", "########", "#.#.#.##", "########", "##.#.#.#", "########", "#.####.#", "########" },
        ["mouse"] = new[] { "..####..", ".#.#..#.", ".#.#..#.", ".######.", ".#....#.", ".#....#.", ".#....#.", "..####.." },
        ["gamepad"] = new[] { "........", ".######.", "#.####.#", "...##.##", "#.####.#", "########", "###..###", ".#....#." },
        ["net"] = new[] { "..####..", ".#.##.#.", "#..##..#", "########", "#..##..#", "#..##..#", ".#.##.#.", "..####.." },
        ["wifi"] = new[] { "........", ".######.", "#......#", "..####..", ".#....#.", "...##...", "........", "...##..." },

        // ---------- Audio & Medien ----------
        ["speaker"] = new[] { "...#....", "..##..#.", "###.#..#", "#.#.#.#.", "#.#.#.#.", "###.#..#", "..##..#.", "...#...." },
        ["speaker-mute"] = new[] { "...#....", "..##....", "###.##.#", "#.#..##.", "#.#..##.", "###.##.#", "..##....", "...#...." },
        ["mic"] = new[] { "..###...", ".##.##..", ".##.##..", ".##.##..", "#.###.#.", ".#...#..", "..###...", "...#...." },
        ["mic-mute"] = new[] { "#.###...", "..#.##..", ".#..##..", ".#####..", "#.##..#.", ".#......", "..###.#.", "...#...#" },
        ["headphones"] = new[] { "..####..", ".#....#.", "#......#", "#......#", "##....##", "###..###", "###..###", ".#....#." },
        ["music"] = new[] { "...#####", "...#####", "...#...#", "...#...#", "...#...#", ".###.###", "####.###", ".##...#." },
        ["play"] = new[] { ".#......", ".##.....", ".###....", ".####...", ".####...", ".###....", ".##.....", ".#......" },
        ["pause"] = new[] { "........", ".##..##.", ".##..##.", ".##..##.", ".##..##.", ".##..##.", ".##..##.", "........" },
        ["stop"] = new[] { "........", ".######.", ".######.", ".######.", ".######.", ".######.", ".######.", "........" },
        [MediaStatus] = new[] { ".#......", ".##.....", ".###....", ".####...", ".####...", ".###....", ".##.....", ".#......" },   // Vorschau (= play), im Applet je nach Wiedergabe

        // ---------- Status ----------
        ["check"] = new[] { "........", ".......#", "......##", "#....##.", "##..##..", ".####...", "..##....", "........" },
        ["cross"] = new[] { "........", ".##..##.", "..####..", "...##...", "..####..", ".##..##.", "........", "........" },
        ["warn"] = new[] { "...##...", "...##...", "..#..#..", "..#..#..", ".#.##.#.", ".#....#.", "#..##..#", "########" },
        ["info"] = new[] { "..####..", ".#.##.#.", "#......#", "#..##..#", "#..##..#", "#..##..#", ".#....#.", "..####.." },
        ["bell"] = new[] { "...##...", "..####..", ".######.", ".######.", ".######.", "########", "........", "...##..." },
        ["lock"] = new[] { "..####..", ".#....#.", ".#....#.", "########", "###..###", "###..###", "########", "########" },
        ["unlock"] = new[] { "..####..", ".#....#.", ".#......", "########", "###..###", "###..###", "########", "########" },
        ["gear"] = new[] { "...##...", ".#.##.#.", "..####..", "###..###", "###..###", "..####..", ".#.##.#.", "...##..." },
        ["clock"] = new[] { "..####..", ".#....#.", "#..#...#", "#..#...#", "#..###.#", "#......#", ".#....#.", "..####.." },
        ["up"] = new[] { "...##...", "..####..", ".######.", "########", "...##...", "...##...", "...##...", "...##..." },
        ["down"] = new[] { "...##...", "...##...", "...##...", "...##...", "########", ".######.", "..####..", "...##..." },
        ["left"] = new[] { "...#....", "..##....", ".###....", "########", "########", ".###....", "..##....", "...#...." },
        ["right"] = new[] { "....#...", "....##..", "....###.", "########", "########", "....###.", "....##..", "....#..." },

        // ---------- Wetter & Haus ----------
        ["sun"] = new[] { "#..#..#.", ".#...#..", "...##...", "#.####.#", "..####..", "...##...", ".#...#..", "#..#..#." },
        ["moon"] = new[] { "..###...", ".##.....", "##......", "##......", "##......", "##.....#", ".##...##", "..####.." },
        ["cloud"] = new[] { "........", "...##...", "..#..##.", ".#.....#", "#......#", "#......#", ".######.", "........" },
        ["rain"] = new[] { "...##...", "..#..##.", ".#.....#", "#......#", ".######.", "..#.#.#.", ".#.#.#..", "#.#.#..." },
        ["snow"] = new[] { "#..#..#.", ".#.#.#..", "..###...", "#######.", "..###...", ".#.#.#..", "#..#..#.", "........" },
        ["cloud-sun"] = new[] { "#.#.....", ".###....", "##.##...", ".#.###..", "..#...#.", ".#.....#", ".######.", "........" },
        ["cloud-moon"] = new[] { ".##.....", "#.......", "#..###..", "#.#...#.", ".#.....#", "#......#", ".######.", "........" },
        ["fog"] = new[] { "........", "######..", "........", "..######", "........", "######..", "........", "..######" },
        ["thunder"] = new[] { "...##...", "..#..##.", ".#.....#", "#......#", ".##.###.", "...#....", "..###...", "...#...." },
        ["wind"] = new[] { "......#.", "######.#", "......#.", "####....", "....#...", "#####...", "........", "........" },
        [WeatherStatus] = new[] { "#.#.....", ".###....", "##.##...", ".#.###..", "..#...#.", ".#.....#", ".######.", "........" },
        ["house"] = new[] { "...##...", "..####..", ".######.", "########", ".#....#.", ".#.##.#.", ".#.##.#.", ".######." },
        ["drop"] = new[] { "...#....", "...#....", "..###...", "..###...", ".#####..", ".##.##..", ".#####..", "..###..." },
        ["flame"] = new[] { "...#....", "...##...", "..###.#.", ".#####..", "####.##.", "###..###", ".##..##.", "..####.." },
        ["leaf"] = new[] { ".....###", "...#####", "..####.#", ".###.###", ".##.####", ".#.####.", "#.####..", "#......." },
        ["car"] = new[] { "........", "..####..", ".#..#.#.", "########", "########", "#.####.#", ".#....#.", "........" },

        // ---------- Sonstiges ----------
        ["heart"] = new[] { "........", ".##..##.", "########", "########", "########", ".######.", "..####..", "...##..." },
        ["star"] = new[] { "...##...", "...##...", "########", ".######.", "..####..", ".######.", ".##..##.", "#......#" },
        ["mail"] = new[] { "........", "########", "##....##", "#.#..#.#", "#..##..#", "#......#", "########", "........" },
        ["chart"] = new[] { "#.......", "#.....#.", "#.....#.", "#...#.#.", "#.#.#.#.", "#.#.#.#.", "#.#.#.#.", "########" },
        ["smile"] = new[] { "..####..", ".#....#.", "#.#..#.#", "#......#", "#.#..#.#", "#..##..#", ".#....#.", "..####.." },
        ["skull"] = new[] { ".######.", "########", "##.##.##", "#..##..#", "########", ".######.", ".#.##.#.", ".#.##.#." },
        ["ghost"] = new[] { "..####..", ".######.", "#..##..#", "#.###.##", "########", "########", "########", "#.#..#.#" },
        ["invader"] = new[] { "..#..#..", "...##...", "..####..", ".##.##.#", "########", "#.####.#", "#.#..#.#", "...##..." },

        // ---------- Groß (16 × 16) ----------
        ["cpu-16"] = new[]
        {
            "...#..#..#..#...", "...#..#..#..#...", "..############..", "..#..........#..",
            "###.########.###", "..#.#......#.#..", "..#.#.####.#.#..", "###.#.#..#.#.###",
            "..#.#.#..#.#.#..", "..#.#.####.#.#..", "###.#......#.###", "..#.########.#..",
            "..#..........#..", "..############..", "...#..#..#..#...", "...#..#..#..#...",
        },
        ["fan-16"] = new[]
        {
            "................", ".....#####......", "....#######.....", "....######......", "##...#####...###", "###..###....####",
            "####..##..######", "#######..#######", "#######..#######", "######..##..####", "####....###..###",
            "###...#####...##", "......######....", ".....#######....", "......#####.....", "................",
        },
        ["temp-16"] = new[]
        {
            "......####......", ".....#....#.....", ".....#....#.##..", ".....#....#.....", ".....#.##.#.##..", ".....#.##.#.....",
            ".....#.##.#.##..", ".....#.##.#.....", ".....#.##.#.....", "....#.####.#....", "...#.######.#...",
            "...#.######.#...", "...#.######.#...", "....#.####.#....", ".....#....#.....", "......####......",
        },
        ["speaker-16"] = new[]
        {
            "......#.........", ".....##.........", "....#.#.....#...", "...#..#..#...#..", "####..#...#...#.", "#..#..#.#..#..#.",
            "#..#..#..#.#...#", "#..#..#..#.#...#", "#..#..#..#.#...#", "#..#..#..#.#...#", "#..#..#.#..#..#.",
            "####..#...#...#.", "...#..#..#...#..", "....#.#.....#...", ".....##.........", "......#.........",
        },
        ["z10-16"] = new[]
        {
            "................", "...##########...", "................", ".##############.", "#..............#", "#..............#", "#...........##.#", "#...........##.#", "#.....##....##.#", "#.....##....##.#", "#.....##.##.##.#", "#..##.##.##.##.#", "#..##.##.##.##.#", "#..##.##.##.##.#", "#..............#", ".##############.",
        },
    };

    /// <summary>Alle eingebauten Symbolnamen.</summary>
    public static IEnumerable<string> BuiltInNames => Art.Keys;

    /// <summary>Für ältere Dateien: Namen → Hex-Darstellung (nur zur Anzeige).</summary>
    public static readonly IReadOnlyDictionary<string, string> BuiltIn =
        Art.ToDictionary(kv => kv.Key, kv => string.Join(" ", kv.Value.Select(RowHex)), StringComparer.OrdinalIgnoreCase);

    public static bool IsBuiltIn(string name) => Art.ContainsKey(name.Trim()) || WeatherIcons.IsAnimatedName(name);

    /// <summary>Symbol als Einzelbild (bei Animationen das passende Bild zur Zeit <paramref name="timeMs"/>).</summary>
    public static MonoBitmap Get(string spec, ImageLibrary? images = null, long timeMs = 0)
    {
        spec = (spec ?? "").Trim();
        if (spec.StartsWith(ImagePrefix, StringComparison.OrdinalIgnoreCase))
            return images?.Get(spec[ImagePrefix.Length..])?.FrameAt(timeMs) ?? Placeholder();
        if (Art.TryGetValue(spec, out var rows)) return FromArt(rows);
        if (WeatherIcons.TryRender(spec, timeMs, out var anim)) return anim;
        // wechselnde Symbole in der Auswahl als Vorschau
        if (spec.Equals(WeatherIcons.Status8, StringComparison.OrdinalIgnoreCase)) return WeatherIcons.TryRender("cloud-sun-anim", timeMs, out var p8) ? p8 : Placeholder();
        if (spec.Equals(WeatherIcons.Status16, StringComparison.OrdinalIgnoreCase)) return WeatherIcons.TryRender("cloud-sun-anim-16", timeMs, out var p16) ? p16 : Placeholder();
        return ParseHex(spec);
    }

    /// <summary>Kompatibel zu älteren Versionen: Name oder Hex-Zeilen.</summary>
    public static MonoBitmap Parse(string spec) => Get(spec);

    public static MonoBitmap FromArt(string[] rows)
    {
        int w = rows.Max(r => r.Length);
        var bmp = new MonoBitmap(w, rows.Length);
        for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
                bmp[x, y] = rows[y][x] == '#';
        return bmp;
    }

    /// <summary>Hex-Zeilen: je Zeile 2 Hex-Ziffern pro 8 Pixel, linkes Pixel = höchstwertiges Bit.</summary>
    public static MonoBitmap ParseHex(string spec)
    {
        var parts = spec.Split(new[] { ' ', ',', ';', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Replace("0x", "", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (parts.Length == 0) return Placeholder();
        int w = Math.Clamp(parts.Max(p => p.Length) * 4, 1, 160);
        var bmp = new MonoBitmap(w, Math.Min(parts.Length, 32));
        for (int y = 0; y < bmp.Height; y++)
        {
            var row = parts[y];
            for (int i = 0; i < row.Length; i++)
            {
                int nibble = Uri.IsHexDigit(row[i]) ? Convert.ToInt32(row[i].ToString(), 16) : 0;
                for (int b = 0; b < 4; b++)
                    bmp[i * 4 + b, y] = (nibble & (0x8 >> b)) != 0;
            }
        }
        return bmp;
    }

    private static string RowHex(string row)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < row.Length; i += 4)
        {
            int n = 0;
            for (int b = 0; b < 4 && i + b < row.Length; b++) if (row[i + b] == '#') n |= 0x8 >> b;
            sb.Append(n.ToString("X"));
        }
        return sb.ToString();
    }

    private static MonoBitmap Placeholder()
    {
        var b = new MonoBitmap(8, 8);
        b.DrawRect(0, 0, 8, 8);
        b.DrawLine(0, 0, 7, 7);
        b.DrawLine(7, 0, 0, 7);
        return b;
    }
}
