using System.Text.Json;
using System.Text.Json.Serialization;
using Z10.Core.Model;
using Z10.Core.Sensors;

namespace Z10.Core.Storage;

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

public enum KeyAction { None, Previous, Next, TogglePause, ToggleDisplay }

public sealed class AppSettings
{
    public int Brightness { get; set; } = 5;
    public int Contrast { get; set; } = 3;
    public int PageDelayMs { get; set; } = 20;
    public bool ReleaseOnExit { get; set; } = true;
    public bool RotationPaused { get; set; }
    public bool StartMinimized { get; set; } = true;

    /// <summary>Höhere Priorität für Programm und Anzeige-Threads, damit das Display auch bei voller CPU-Last läuft.</summary>
    public bool HighPriority { get; set; } = true;

    /// <summary>Stand der Autostart-Aufgabe (ältere Aufgaben werden beim Start einmal neu angelegt).</summary>
    public int AutoStartTaskVersion { get; set; }
    /// <summary>Startanimation auf der Tastatur und im Startfenster.</summary>
    public bool BootAnimation { get; set; } = true;

    /// <summary>Sprache der Oberfläche: "auto", "de", "en" oder Code einer Sprachdatei.</summary>
    public string Language { get; set; } = "auto";

    /// <summary>Tastaturlayout für die Beleuchtungsgrafik: "auto", "us", "de", "uk", "fr", "nordic".</summary>
    public string KeyboardLayout { get; set; } = "auto";

    /// <summary>Abfrageintervall der Sensoren in ms (250, 500, 1000, 2000).</summary>
    public int SensorIntervalMs { get; set; } = 1000;

    /// <summary>Bildschirmschoner nach Inaktivität.</summary>
    public bool ScreensaverEnabled { get; set; }

    /// <summary>Minuten ohne Eingabe bis zum Bildschirmschoner.</summary>
    public int ScreensaverMinutes { get; set; } = 5;

    public Rendering.ScreensaverKind ScreensaverKind { get; set; } = Rendering.ScreensaverKind.Starfield;

    /// <summary>Auch Mausbewegungen zählen als Eingabe (sonst nur die Tastatur).</summary>
    public bool ScreensaverIncludeMouse { get; set; }

    /// <summary>Verschiebeanimation beim Applet-Wechsel.</summary>
    public bool TransitionEnabled { get; set; }

    /// <summary>Dauer der Verschiebeanimation in ms.</summary>
    public int TransitionMs { get; set; } = 400;

    /// <summary>E-Tasten der Tastatur auswerten.</summary>
    public bool KeysEnabled { get; set; } = true;
    public KeyAction E6Action { get; set; } = KeyAction.Previous;
    public KeyAction E7Action { get; set; } = KeyAction.Next;
    public bool RtssEnabled { get; set; } = true;
    public bool AfterburnerEnabled { get; set; } = true;
    public bool AudioEnabled { get; set; } = true;

    /// <summary>Medienwiedergabe (Titel, Fortschritt) von Windows auslesen.</summary>
    public bool MediaEnabled { get; set; } = true;

    /// <summary>Wiedergabe-Applet wurde bereits einmal ergänzt (nicht erneut anlegen, wenn gelöscht).</summary>
    public bool MediaAppletAdded { get; set; }

    /// <summary>Täglich auf GitHub nach neuen Versionen suchen; null = noch nicht gefragt (dann wird nicht gesucht).</summary>
    public bool? UpdateCheck { get; set; }
    public DateTimeOffset? LastUpdateCheck { get; set; }

    /// <summary>Version, zu der nicht mehr erinnert werden soll („Überspringen“).</summary>
    public string SkippedVersion { get; set; } = "";

    /// <summary>Wetterdienst: aus, Open-Meteo (weltweit) oder Bright Sky (DWD, nur Deutschland).</summary>
    public Weather.WeatherProviderKind WeatherProvider { get; set; }
    public double WeatherLatitude { get; set; }
    public double WeatherLongitude { get; set; }
    public string WeatherPlace { get; set; } = "";
    public int WeatherIntervalMinutes { get; set; } = 15;
    public bool WeatherAppletAdded { get; set; }
    public List<CustomSensor> CustomSensors { get; set; } = new();

    /// <summary>Zuletzt bearbeitete Tastenbeleuchtung (wird nur auf Knopfdruck an die Tastatur geschrieben).</summary>
    public Device.LightingConfig? Lighting { get; set; }
}

/// <summary>Speichert Applets als einzelne JSON-Dateien und die Einstellungen in settings.json.</summary>
public sealed class AppStore
{
    public string Root { get; }
    public string AppletDir => Path.Combine(Root, "applets");
    private string SettingsPath => Path.Combine(Root, "settings.json");

    public AppStore(string? root = null)
    {
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Z10AppletEngine");
        Directory.CreateDirectory(AppletDir);
    }

    public List<Applet> LoadApplets()
    {
        var list = new List<Applet>();
        foreach (var file in Directory.EnumerateFiles(AppletDir, "*.json"))
        {
            try
            {
                var a = JsonSerializer.Deserialize<Applet>(File.ReadAllText(file), JsonDefaults.Options);
                if (a is not null) list.Add(a);
            }
            catch (JsonException)
            {
                // kaputte Datei überspringen, nicht die ganze App lahmlegen
            }
        }
        if (list.Count == 0)
        {
            list = DefaultApplets.Create();
            foreach (var a in list) SaveApplet(a);
        }
        return list.OrderBy(a => a.Order).ThenBy(a => a.Name).ToList();
    }

    public void SaveApplet(Applet applet)
    {
        var path = Path.Combine(AppletDir, applet.Id + ".json");
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(applet, JsonDefaults.Options));
        File.Move(tmp, path, overwrite: true);
    }

    public void DeleteApplet(Applet applet)
    {
        var path = Path.Combine(AppletDir, applet.Id + ".json");
        if (File.Exists(path)) File.Delete(path);
    }

    public AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonDefaults.Options) ?? new();
        }
        catch (JsonException) { }
        return new AppSettings();
    }

    public void SaveSettings(AppSettings s) =>
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(s, JsonDefaults.Options));
}
