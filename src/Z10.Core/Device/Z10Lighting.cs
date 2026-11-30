using static Z10.Core.Localization.Loc;
namespace Z10.Core.Device;

/// <summary>Beleuchtungseffekte, wie EVGA Unleash sie anbietet.</summary>
public enum LightingEffect
{
    /// <summary>Helligkeit 0.</summary>
    Off,
    /// <summary>Alle Tasten leuchten gleichmäßig.</summary>
    Static,
    /// <summary>Alle Tasten pulsieren.</summary>
    Breathing,
    /// <summary>Nur die ausgewählten Tasten leuchten (Maske).</summary>
    Customize,
    /// <summary>Gedrückte Taste leuchtet auf.</summary>
    Trigger,
    /// <summary>Licht breitet sich von der gedrückten Taste aus.</summary>
    Explosion,
}

/// <summary>Gewünschte Beleuchtung für das aktive Profil.</summary>
public sealed class LightingConfig
{
    public LightingEffect Effect { get; set; } = LightingEffect.Static;

    /// <summary>Helligkeit 1..10 (bei <see cref="LightingEffect.Off"/> wird 0 gesendet).</summary>
    public int Brightness { get; set; } = 5;

    /// <summary>Tastenpositionen (0..127) für <see cref="LightingEffect.Customize"/>.</summary>
    public List<int> Keys { get; set; } = new();

    /// <summary>
    /// Helligkeitsstufe einzelner Tasten 1..7 (1 = am dunkelsten); fehlende Tasten leuchten voll (Stufe 8).
    /// Wirkt nur bei <see cref="LightingEffect.Customize"/>.
    /// </summary>
    public Dictionary<int, int> KeyLevels { get; set; } = new();

    /// <summary>Stufe einer Taste: 0 = aus, 1..8 (8 = voll).</summary>
    public int LevelOf(int position) =>
        !Keys.Contains(position) ? 0 : KeyLevels.TryGetValue(position, out var l) && l is >= 1 and < Z10Lighting.FullLevel ? l : Z10Lighting.FullLevel;

    /// <summary>Stufe einer Taste setzen (0 = aus).</summary>
    public void SetLevel(int position, int level)
    {
        if (level <= 0)
        {
            Keys.Remove(position);
            KeyLevels.Remove(position);
            return;
        }
        if (!Keys.Contains(position)) { Keys.Add(position); Keys.Sort(); }
        if (level >= Z10Lighting.FullLevel) KeyLevels.Remove(position);
        else KeyLevels[position] = level;
    }

    /// <summary>Farbe der Displaybeleuchtung als "#RRGGBB"; null = unverändert lassen.</summary>
    public string? DisplayColor { get; set; }

    /// <summary>Displayfarbe in alle fünf Profile schreiben statt nur ins aktive.</summary>
    public bool ColorAllProfiles { get; set; }

    public LightingConfig Clone() => new()
    {
        Effect = Effect, Brightness = Brightness, Keys = Keys.ToList(), DisplayColor = DisplayColor,
        ColorAllProfiles = ColorAllProfiles, KeyLevels = new Dictionary<int, int>(KeyLevels),
    };
}

/// <summary>Was aus der Tastatur gelesen wurde.</summary>
public sealed class LightingState
{
    /// <summary>Aktives Profil 1..5.</summary>
    public int Profile { get; init; }

    /// <summary>Profilblöcke 1..5 (Index 0..4), jeweils 256 Byte ab Report-Byte 8.</summary>
    public byte[][] Blocks { get; init; } = Array.Empty<byte[]>();

    /// <summary>Tastenmaske des aktiven Profils (256 Byte, 01 = an).</summary>
    public byte[] Mask { get; init; } = Array.Empty<byte>();

    public byte[] ActiveBlock => Blocks[Profile - 1];
    public int Mode => ActiveBlock[Z10Lighting.BlockMode] & 0x7F;
    public int Brightness => ActiveBlock[Z10Lighting.BlockBrightness];
    public bool Breathing => ActiveBlock[Z10Lighting.BlockBreathing] != 0;
    public string DisplayColor => Z10Lighting.ColorOf(ActiveBlock);

    /// <summary>Übersetzt den gelesenen Zustand in die Einstellungen der Oberfläche.</summary>
    public LightingConfig ToConfig()
    {
        var keys = Enumerable.Range(0, Z10Lighting.Positions).Where(i => Z10Lighting.LevelOfMask(Mask[i]) > 0).ToList();
        var levels = keys.Select(i => (i, l: Z10Lighting.LevelOfMask(Mask[i]))).Where(x => x.l < Z10Lighting.FullLevel)
                         .ToDictionary(x => x.i, x => x.l);
        var effect = Brightness == 0 ? LightingEffect.Off : Mode switch
        {
            Z10Lighting.ModeCustomize => LightingEffect.Customize,
            Z10Lighting.ModeTrigger => LightingEffect.Trigger,
            Z10Lighting.ModeExplosion => LightingEffect.Explosion,
            _ => Breathing ? LightingEffect.Breathing : LightingEffect.Static,
        };
        return new LightingConfig
        {
            Effect = effect, Brightness = Brightness == 0 ? 5 : Brightness, Keys = keys, KeyLevels = levels, DisplayColor = DisplayColor,
        };
    }
}

/// <summary>
/// Tastenbeleuchtung der Z10 (Nicht-RGB). Abgeleitet aus USBPcap-Mitschnitten von EVGA Unleash.
///
/// Alle Befehle: Feature-Report 7 (264 Byte), Nutzdaten ab Byte 8. Unleash schreibt in dieser Reihenfolge:
///   81        Status lesen (GET)  → 07 81 &lt;aktives Profil&gt; 00 00 01
///   01 P      Profil P öffnen
///   10 P      Tastenmaske, 1 Byte pro Position (00/FF aus, 01..8F voll, 9x..Fx gedimmt)
///   82 n/02 n Profilblöcke 1..5 lesen (GET) und zurückschreiben
///   81 …      Status pollen, bis die Tastatur fertig ist
///   03 P      Tastenbelegung Position → HID-Code (immer dieselbe Tabelle)
///   12 P      speichern (Flash, dauert ~3 s)
///   90 P      Maske zurücklesen (GET)
/// Block: [1] Spielmodus Win-Taste, [3]=0x30 (ab Werk, ohne ihn wirkt die Tastenauswahl vermutlich nicht), [4]=0x80|Modus, [5]=Helligkeit 0..10, [6]=Atmen,
///        [7..9] Displayfarbe R G B, [10..15] Spielmodus Alt+F4, Alt+Tab, Menü, Tab, Shift links, Strg+Esc.
/// Unbekannte Bytes bleiben erhalten. Schon ein einzelnes 02 ohne 12 ändert die Farbe sofort und dauerhaft.
/// Die Änderungen landen im Flash der Tastatur: nur bei Bedarf schreiben, nicht laufend.
/// </summary>
public static class Z10Lighting
{
    public const int Positions = 128;
    public const int BlockFlags = 3;
    public const byte DefaultFlags = 0x30;
    public const int BlockMode = 4;
    public const int BlockBrightness = 5;
    public const int BlockBreathing = 6;
    public const int BlockColor = 7;
    public const int ModeAll = 0, ModeCustomize = 1, ModeTrigger = 2, ModeExplosion = 3;
    public const int MaxBrightness = 10;

    public const byte CmdOpen = 0x01, CmdWriteBlock = 0x02, CmdKeyTable = 0x03, CmdMask = 0x10, CmdSave = 0x12,
        CmdStatus = 0x81, CmdReadBlock = 0x82, CmdReadMask = 0x90;

    /// <summary>Tastenbelegung, wie Unleash sie mit Befehl 03 sendet: Position → HID-Usage. 0xD8 = E-Taste, 0xAD = Fn.</summary>
    public static readonly byte[] KeyTable = Convert.FromHexString(
        "48a5a7a8e4a6e03e142b04291d91351e1a3916641b8a3a1f083c073d06903b201517090a19052221181c0d0b101123240c300e3f36872e25" +
        "12400f8937654126132f333432382d2747d8d8e2d8e6d846d82a3144284542435f5c592c53514cbc605d5a62544f49bd615e5b6355564b4e" +
        "57855852bf504a4dade1e58be7d888d8000000000000000000000000000000c2000000000000a9c300000000000000c4000000000000c6c5" +
        "0000000000000000000000000000c0000000000000000000000000000000c100000000d600d600000000000000af0000000000000000000000" +
        "00000000be0000000000000000000000000000d7000000ad000000e7000000");

    /// <summary>
    /// Pausen wie in Unleash (hid.exe): nach jedem SET 50 ms, nach jedem GET 500 ms. Ohne die lange Pause nach dem
    /// Lesen hat sich die Firmware mindestens einmal aufgehängt. In Tests auf 0 setzen.
    /// </summary>
    public static TimeSpan CommandDelay { get; set; } = TimeSpan.FromMilliseconds(50);
    public static TimeSpan ReadDelay { get; set; } = TimeSpan.FromMilliseconds(500);
    public static TimeSpan SaveDelay { get; set; } = TimeSpan.FromSeconds(3);
    public static int StatusPolls { get; set; } = 9;

    public static LightingState Read(IZ10Device dev)
    {
        var status = Query(dev, CmdStatus, 0);
        int profile = status[2] is >= 1 and <= 5 ? status[2] : 1;
        var blocks = new byte[5][];
        for (int n = 1; n <= 5; n++) blocks[n - 1] = ReadBlock(dev, n);
        var mask = Query(dev, CmdReadMask, (byte)profile)[Z10Protocol.PayloadOffset..(Z10Protocol.PayloadOffset + 256)];
        return new LightingState { Profile = profile, Blocks = blocks, Mask = mask };
    }

    /// <summary>
    /// Schreibt die Beleuchtung ins aktive Profil – Sequenz wie Unleash, unbekannte Bytes werden aus der Tastatur
    /// übernommen. Gibt den danach gelesenen Zustand zurück. Dauert ca. 10–15 s.
    /// </summary>
    public static LightingState Write(IZ10Device dev, LightingConfig config, IProgress<string>? progress = null)
    {
        progress?.Report(L("Lese Profil …"));
        var status = Query(dev, CmdStatus, 0);
        byte profile = (byte)(status[2] is >= 1 and <= 5 ? status[2] : 1);
        var mask = BuildMask(config);
        int brightness = config.Effect == LightingEffect.Off ? 0 : Math.Clamp(config.Brightness, 1, MaxBrightness);
        int mode = config.Effect switch
        {
            LightingEffect.Customize => ModeCustomize,
            LightingEffect.Trigger => ModeTrigger,
            LightingEffect.Explosion => ModeExplosion,
            _ => ModeAll,
        };

        progress?.Report(L("Schreibe Profil {0} …", profile));
        Send(dev, CmdOpen, profile);
        Send(dev, CmdMask, profile, mask);
        for (int n = 1; n <= 5; n++)
        {
            var block = ReadBlock(dev, n);
            block[BlockBrightness] = (byte)brightness;          // Unleash setzt die Helligkeit in allen Blöcken
            if (n == profile)
            {
                // Byte 3 war in allen Profilen ab Werk 0x30 und ist bei einigen Profilen verloren gegangen (Abstürze
                // von Unleash). Ohne den Wert wirkt die Tastenauswahl in diesem Profil nicht – also wiederherstellen.
                if (block[BlockFlags] == 0) block[BlockFlags] = DefaultFlags;
                block[BlockMode] = (byte)(0x80 | mode);
                block[BlockBreathing] = (byte)(config.Effect == LightingEffect.Breathing ? 1 : 0);
            }
            if (TryParseColor(config.DisplayColor, out var rgb) && (n == profile || config.ColorAllProfiles))
                ToDevice(rgb).CopyTo(block, BlockColor);
            Send(dev, CmdWriteBlock, (byte)n, block);
        }

        progress?.Report(L("Warte auf die Tastatur …"));
        for (int i = 0; i < StatusPolls; i++) Query(dev, CmdStatus, 0);   // ~0,55 s je Abfrage wie Unleash

        progress?.Report(L("Speichere …"));
        Send(dev, CmdKeyTable, profile, KeyTable);
        Send(dev, CmdSave, profile);
        Sleep(SaveDelay);

        progress?.Report(L("Prüfe …"));
        var state = Read(dev);
        if (!Enumerable.Range(0, Positions).All(i => LevelOfMask(state.Mask[i]) == LevelOfMask(mask[i])))
            throw new IOException(L("Die Tastatur hat die Tastenauswahl nicht übernommen."));
        return state;
    }

    /// <summary>Volle Helligkeit einer Taste; darunter 7 Dimmstufen.</summary>
    public const int FullLevel = 8;

    /// <summary>
    /// Maskenwert einer Stufe. Am Gerät ermittelt (Unleash schreibt nur 01): 00 und FF = aus, 01..8F = voll,
    /// danach zählt das obere Halbbyte: 9x am hellsten … Fx am dunkelsten.
    /// </summary>
    public static byte MaskValue(int level) => level switch
    {
        <= 0 => 0,
        >= FullLevel => 1,
        _ => (byte)((8 + FullLevel - level) << 4),   // 7 → 0x90, 1 → 0xF0
    };

    /// <summary>Stufe eines Maskenwerts: 0 = aus, 1..8.</summary>
    public static int LevelOfMask(byte v) => v switch
    {
        0 or 0xFF => 0,
        < 0x90 => FullLevel,
        _ => FullLevel - ((v >> 4) - 8),
    };

    /// <summary>Aktives Profil (1..5) aus dem Status lesen. Dauert ca. 0,55 s.</summary>
    public static int ReadActiveProfile(IZ10Device dev)
    {
        var status = Query(dev, CmdStatus, 0);
        return status[2] is >= 1 and <= 5 ? status[2] : throw new IOException(L("Unerwartete Antwort auf Befehl 0x{0:X2}.", CmdStatus));
    }

    /// <summary>
    /// Aktives Profil wechseln: „01 P“ wie der Profilwechsel im Infobereich von Unleash, danach Kontrolle über den Status.
    /// Die Tastatur merkt sich das aktive Profil auch nach dem Abstecken. Dauert ca. 1 s.
    /// </summary>
    public static int SwitchProfile(IZ10Device dev, int profile)
    {
        if (profile is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(profile));
        Send(dev, CmdOpen, (byte)profile);
        Sleep(ProfileSwitchDelay);
        int now = ReadActiveProfile(dev);
        if (now != profile) throw new IOException(L("Die Tastatur hat den Profilwechsel nicht bestätigt (aktiv: Profil {0}).", now));
        return now;
    }

    public static TimeSpan ProfileSwitchDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Ändert nur die Displayfarbe des aktiven Profils, ohne die komplette Speichersequenz (wie die Blink-Funktion
    /// von Unleash). Sofort sichtbar und – am Gerät geprüft – auch nach dem Abstecken noch da, landet also im
    /// nichtflüchtigen Speicher: nicht für laufende Farbwechsel verwenden. Dauert ca. 0,1 s.
    /// </summary>
    public static void PreviewColor(IZ10Device dev, string color)
    {
        if (!TryParseColor(color, out var rgb)) throw new ArgumentException(L("Ungültige Farbe:") + " " + color);
        var status = Query(dev, CmdStatus, 0);
        byte profile = (byte)(status[2] is >= 1 and <= 5 ? status[2] : 1);
        var block = ReadBlock(dev, profile);
        ToDevice(rgb).CopyTo(block, BlockColor);
        Send(dev, CmdWriteBlock, profile, block);
    }

    /// <summary>
    /// Grüne und blaue LED der Displaybeleuchtung sind etwa doppelt so hell wie die rote (am Gerät ermittelt:
    /// Weiß ≈ FF 7F 7F, Gelb ≈ FF 7F 00). Höchstwert, der für volle Helligkeit je Kanal gesendet wird.
    /// </summary>
    public static readonly int[] ColorMax = { 255, 127, 127 };

    /// <summary>Wahrgenommene Farbe (0..255 je Kanal) → Werte für die Tastatur.</summary>
    public static byte[] ToDevice(byte[] rgb) =>
        Enumerable.Range(0, 3).Select(i => (byte)Math.Round(rgb[i] * ColorMax[i] / 255.0)).ToArray();

    /// <summary>Werte aus der Tastatur → wahrgenommene Farbe.</summary>
    public static byte[] FromDevice(ReadOnlySpan<byte> dev)
    {
        var rgb = new byte[3];
        for (int i = 0; i < 3; i++) rgb[i] = (byte)Math.Min(255, Math.Round(dev[i] * 255.0 / ColorMax[i]));
        return rgb;
    }

    /// <summary>Displayfarbe eines Blocks als wahrgenommene Farbe "#RRGGBB".</summary>
    public static string ColorOf(byte[] block)
    {
        var rgb = FromDevice(block.AsSpan(BlockColor, 3));
        return $"#{rgb[0]:X2}{rgb[1]:X2}{rgb[2]:X2}";
    }

    public static bool TryParseColor(string? text, out byte[] rgb)
    {
        rgb = new byte[3];
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim().TrimStart('#');
        if (t.Length != 6) return false;
        try { rgb = Convert.FromHexString(t); return true; }
        catch (FormatException) { return false; }
    }

    public static byte[] BuildMask(LightingConfig config)
    {
        var mask = new byte[256];
        foreach (var p in config.Keys)
            if (p is >= 0 and < Positions) mask[p] = MaskValue(config.LevelOf(p));
        return mask;
    }

    private static byte[] ReadBlock(IZ10Device dev, int n)
    {
        var r = Query(dev, CmdReadBlock, (byte)n, checkArg: true);
        return r[Z10Protocol.PayloadOffset..(Z10Protocol.PayloadOffset + 256)];
    }

    /// <summary>Versuche, bis eine passende Antwort kommt (je Versuch: neu anfragen, dann mehrmals abholen).</summary>
    public static int QueryAttempts { get; set; } = 3;
    public static int QueryPolls { get; set; } = 5;
    public static TimeSpan PollDelay { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Befehl senden und Antwort abholen. Am Gerät beobachtet: Direkt nach Schreibbefehlen liefert die Tastatur
    /// manchmal noch eine Antwort für einen anderen Block oder einen Zwischenstand. Deshalb wird geprüft, ob die
    /// Antwort zum Befehl (und bei <paramref name="checkArg"/> zum Argument) passt, und sonst erneut abgeholt bzw.
    /// neu angefragt.
    /// </summary>
    private static byte[] Query(IZ10Device dev, byte cmd, byte arg, bool checkArg = false)
    {
        byte[]? last = null;
        for (int attempt = 0; attempt < Math.Max(1, QueryAttempts); attempt++)
        {
            Send(dev, cmd, arg);
            for (int poll = 0; poll < Math.Max(1, QueryPolls); poll++)
            {
                if (poll > 0) Sleep(PollDelay);
                var r = dev.GetFeature();
                last = r;
                if (r.Length >= Z10Protocol.ReportLength && r[1] == cmd && (!checkArg || r[2] == arg))
                {
                    Sleep(ReadDelay);
                    return r;
                }
            }
            Sleep(ReadDelay);
        }
        throw new IOException(L("Unerwartete Antwort auf Befehl 0x{0:X2}.", cmd)
            + (last is null ? "" : " (" + Convert.ToHexString(last.AsSpan(0, Math.Min(16, last.Length))) + ")"));
    }

    private static void Send(IZ10Device dev, byte cmd, byte arg, ReadOnlySpan<byte> payload = default)
    {
        var buf = new byte[Z10Protocol.ReportLength];
        buf[0] = Z10Protocol.ReportId;
        buf[1] = cmd;
        buf[2] = arg;
        payload.CopyTo(buf.AsSpan(Z10Protocol.PayloadOffset));
        dev.SendFeature(buf);
        Sleep(CommandDelay);
    }

    private static void Sleep(TimeSpan t)
    {
        if (t > TimeSpan.Zero) Thread.Sleep(t);
    }
}
