using System;
using System.Threading.Tasks;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Z10.Core.Device;
using Z10.Core.Engine;
using Z10.Core.Model;
using Z10.Core.Rendering;
using Z10.Core.Sensors;
using Z10.Core.Weather;
using Z10.Core.Storage;
using static Z10.Core.Localization.Loc;

namespace Z10.App;

/// <summary>Gemeinsamer Zustand der Oberfläche: Applets, Einstellungen, Engine.</summary>
public sealed class AppState : IDisposable
{
    public AppStore Store { get; }
    public AppSettings Settings { get; }
    public ObservableCollection<Applet> Applets { get; }
    public SensorHub Sensors { get; }
    public LhmSensorSource Lhm { get; }
    public RtssSensorSource Rtss { get; }
    public AfterburnerSensorSource Afterburner { get; }
    public AudioSensorSource Audio { get; }
    public WindowsMediaProvider Media { get; }
    public MediaSensorSource MediaSensors { get; }
    public WeatherService Weather { get; }
    public Z10.Core.Updates.UpdateChecker Updates { get; }
    /// <summary>Gefundenes neueres Release (null = keins bzw. noch nicht geprüft).</summary>
    public Z10.Core.Updates.ReleaseInfo? AvailableUpdate { get; private set; }
    public string? UpdateError { get; private set; }
    /// <summary>Neues Release gefunden oder Prüfung beendet.</summary>
    public event Action? UpdateStateChanged;
    private System.Threading.Timer? _updateTimer;
    private bool _checkedThisRun;
    public WeatherSensorSource WeatherSensors { get; }
    public WpfTextRasterizer Text { get; } = new();
    public AppletEngine Engine { get; }
    public ImageLibrary Images { get; }
    public Z10KeyListener Keys { get; }

    public event Action? AppletsChanged;

    private bool _profileRead;

    /// <summary>Nach dem Verbinden einmal das aktive Profil lesen (mit etwas Abstand, damit der Start nicht stockt).</summary>
    private void OnEngineStatus()
    {
        if (Engine.State != EngineState.Connected) { _profileRead = false; return; }
        if (_profileRead) return;
        _profileRead = true;
        _ = ReadProfileLaterAsync();
    }

    private async Task ReadProfileLaterAsync()
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            await Task.Delay(TimeSpan.FromSeconds(3));
            try { await RefreshProfileAsync(); return; }
            catch (InvalidOperationException) { }          // gerade läuft ein anderer Gerätebefehl → später nochmal
            catch (Exception) { return; }
        }
    }

    /// <summary>Aktives Profil von der Tastatur lesen.</summary>
    public async Task<int> RefreshProfileAsync()
    {
        int p = await Engine.RunDeviceJob(Z10Lighting.ReadActiveProfile, null);
        Engine.NotifyProfile(p);
        return p;
    }

    /// <summary>Aktives Profil wechseln (1..5).</summary>
    public async Task SwitchProfileAsync(int profile)
    {
        int now = await Engine.RunDeviceJob(d => Z10Lighting.SwitchProfile(d, profile), null);
        Engine.NotifyProfile(now);
    }

    /// <summary>Das Tastaturlayout für die Beleuchtungsgrafik wurde geändert.</summary>
    public event Action? KeyboardLayoutChanged;

    /// <summary>Layout aus den Einstellungen übernehmen ("auto" = aktuelles Windows-Eingabegebietsschema).</summary>
    public void ApplyKeyboardLayout()
    {
        var id = Settings.KeyboardLayout;
        if (string.IsNullOrWhiteSpace(id) || id == "auto")
        {
            string? culture = null;
            try { culture = System.Windows.Forms.InputLanguage.CurrentInputLanguage?.Culture?.Name; } catch (Exception) { }
            id = Z10KeyLayout.FromCulture(culture ?? System.Globalization.CultureInfo.CurrentCulture.Name);
        }
        Z10KeyLayout.Use(id);
        KeyboardLayoutChanged?.Invoke();
    }

    public AppState()
    {
        Store = new AppStore();
        Settings = Store.LoadSettings();
        // Sprache vor allem anderen wählen (Standard-Applets werden in der aktiven Sprache angelegt)
        Z10.Core.Localization.Loc.UserFolder = System.IO.Path.Combine(Store.Root, "lang");
        Z10.Core.Localization.Loc.Use(Settings.Language);
        ApplyKeyboardLayout();
        var applets = Store.LoadApplets();
        // Wiedergabe-Applet für bestehende Installationen einmalig ergänzen
        if (!Settings.MediaAppletAdded)
        {
            if (DefaultApplets.AddMediaAppletOnce(applets, Settings) is Applet added) Store.SaveApplet(added);
            Store.SaveSettings(Settings);
        }
        Applets = new ObservableCollection<Applet>(applets);
        Lhm = new LhmSensorSource();
        Rtss = new RtssSensorSource { Enabled = Settings.RtssEnabled };
        Afterburner = new AfterburnerSensorSource { Enabled = Settings.AfterburnerEnabled };
        Audio = new AudioSensorSource { Enabled = Settings.AudioEnabled };
        Media = new WindowsMediaProvider { Enabled = Settings.MediaEnabled };
        MediaSensors = new MediaSensorSource(Media) { Enabled = Settings.MediaEnabled };
        var version = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0";
        Weather = new WeatherService($"Z10AppletEngine/{version} (+https://github.com/limetto/z10-applet-engine)");
        Updates = new Z10.Core.Updates.UpdateChecker(System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(1, 0, 0));
        // erste Prüfung kurz nach dem Start, danach stündlich nachsehen, ob 24 Stunden um sind
        _updateTimer = new System.Threading.Timer(_ => _ = CheckForUpdatesAsync(manual: false), null, TimeSpan.FromSeconds(20), TimeSpan.FromHours(1));
        WeatherSensors = new WeatherSensorSource(Weather);
        Sensors = new SensorHub(Lhm, Rtss, Afterburner, Audio, MediaSensors, WeatherSensors);
        Sensors.SetCustomSensors(Settings.CustomSensors);
        Images = new ImageLibrary(System.IO.Path.Combine(Store.Root, "images"));
        Engine = new AppletEngine(Sensors, Text, () => Z10HidDevice.TryOpen(), UnleashDetector.IsRunning, Settings);
        Engine.Renderer.Images = Images;
        Engine.Renderer.Media = Media;
        Engine.Renderer.Weather = Weather;
        ConfigureWeather();
        Engine.SetApplets(Applets);
        Keys = new Z10KeyListener();
        Keys.KeyEvent += Engine.HandleKey;
        Keys.ProfileChanged += Engine.NotifyProfile;
        Engine.StatusChanged += OnEngineStatus;
    }

    public void SaveApplet(Applet applet)
    {
        int idx = IndexOf(applet.Id);
        if (idx < 0) Applets.Add(applet);
        else if (!ReferenceEquals(Applets[idx], applet)) Applets[idx] = applet;
        Store.SaveApplet(applet);
        Publish();
    }

    public Applet AddApplet(string name)
    {
        var a = new Applet { Name = name, Order = Applets.Count == 0 ? 0 : Applets.Max(x => x.Order) + 1 };
        a.Widgets.Add(new TextWidget { Name = "Text", X = 0, Y = 0, W = 160, H = 7, Text = name });
        SaveApplet(a);
        return a;
    }

    public Applet Duplicate(Applet src)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(src, JsonDefaults.Options);
        var copy = System.Text.Json.JsonSerializer.Deserialize<Applet>(json, JsonDefaults.Options)!;
        copy.Id = Guid.NewGuid().ToString("N")[..8];
        copy.Name = src.Name + " " + L("(Kopie)");
        copy.Order = Applets.Max(x => x.Order) + 1;
        SaveApplet(copy);
        return copy;
    }

    public void Delete(Applet applet)
    {
        Store.DeleteApplet(applet);
        int idx = IndexOf(applet.Id);
        if (idx >= 0) Applets.RemoveAt(idx);
        Publish();
    }

    public void Move(Applet applet, int delta)
    {
        int idx = IndexOf(applet.Id), target = idx + delta;
        if (idx < 0 || target < 0 || target >= Applets.Count) return;
        Applets.Move(idx, target);
        for (int i = 0; i < Applets.Count; i++)
        {
            if (Applets[i].Order == i) continue;
            Applets[i].Order = i;
            Store.SaveApplet(Applets[i]);
        }
        Publish();
    }

    public void SaveSettings()
    {
        Rtss.Enabled = Settings.RtssEnabled;
        Afterburner.Enabled = Settings.AfterburnerEnabled;
        Audio.Enabled = Settings.AudioEnabled;
        Media.Enabled = MediaSensors.Enabled = Settings.MediaEnabled;
        ConfigureWeather();
        // Wetter-Applet einmalig ergänzen, sobald ein Wetterdienst eingestellt ist
        if (DefaultApplets.AddWeatherAppletOnce(Applets.ToList(), Settings) is Applet weather) SaveApplet(weather);
        Sensors.SetCustomSensors(Settings.CustomSensors);
        Store.SaveSettings(Settings);
        Engine.UpdateSettings(Settings);
    }

    /// <summary>
    /// Auf GitHub nach einer neueren Version suchen. Automatisch nur, wenn erlaubt und die letzte Prüfung über
    /// 24 Stunden her ist; <paramref name="manual"/> prüft sofort.
    /// </summary>
    public async Task CheckForUpdatesAsync(bool manual)
    {
        if (!manual)
        {
            if (Settings.UpdateCheck != true) return;
            // einmal je Programmstart, danach höchstens alle 24 Stunden
            bool recent = Settings.LastUpdateCheck is { } last && DateTimeOffset.Now - last < TimeSpan.FromHours(24);
            if (_checkedThisRun && recent) return;
        }
        _checkedThisRun = true;
        try
        {
            var found = await Updates.CheckAsync();
            UpdateError = null;
            AvailableUpdate = found;
            Settings.LastUpdateCheck = DateTimeOffset.Now;
            Store.SaveSettings(Settings);
        }
        catch (Exception ex)
        {
            UpdateError = ex.Message;
        }
        UpdateStateChanged?.Invoke();
    }

    /// <summary>Soll das gefundene Update angezeigt werden (nicht übersprungen)?</summary>
    public bool ShowUpdate => AvailableUpdate is { } u && !string.Equals(Settings.SkippedVersion, u.Version.ToString(3), StringComparison.Ordinal);

    /// <summary>Priorität von Prozess und Anzeige-Threads nach der Einstellung setzen.</summary>
    public void ApplyPriority()
    {
        try
        {
            Process.GetCurrentProcess().PriorityClass =
                Settings.HighPriority ? ProcessPriorityClass.AboveNormal : ProcessPriorityClass.Normal;
        }
        catch (Exception) { /* z. B. ohne Rechte – dann bleibt es bei der bisherigen */ }
        Engine.HighPriority = Settings.HighPriority;
    }

    /// <summary>Autostart-Aufgabe aus älteren Versionen (Priorität „niedriger als normal“, 3-Tage-Limit) einmal erneuern.</summary>
    public void UpgradeAutoStartTask()
    {
        if (Settings.AutoStartTaskVersion >= AutoStart.TaskVersion) return;
        Task.Run(() =>
        {
            if (!AutoStart.IsEnabled() || AutoStart.Set(true))
            {
                Settings.AutoStartTaskVersion = AutoStart.TaskVersion;
                Store.SaveSettings(Settings);
            }
        });
    }

    private void ConfigureWeather() =>
        Weather.Configure(Settings.WeatherProvider, Settings.WeatherLatitude, Settings.WeatherLongitude,
                          Settings.WeatherPlace, Settings.WeatherIntervalMinutes);

    public Applet? Find(string id) => Applets.FirstOrDefault(a => a.Id == id);

    private int IndexOf(string id)
    {
        for (int i = 0; i < Applets.Count; i++) if (Applets[i].Id == id) return i;
        return -1;
    }

    private void Publish()
    {
        Engine.SetApplets(Applets.ToList());
        AppletsChanged?.Invoke();
    }

    public void Dispose()
    {
        Keys.Dispose();
        Engine.Dispose();
        Sensors.Dispose();
        Media.Dispose();
        Weather.Dispose();
        _updateTimer?.Dispose();
        Updates.Dispose();
    }
}

/// <summary>Autostart über die Aufgabenplanung, damit beim Anmelden keine UAC-Abfrage kommt.</summary>
public static class AutoStart
{
    private const string TaskName = "Z10 Applet Engine";

    public static bool IsEnabled() => Run($"/Query /TN \"{TaskName}\"") == 0;

    /// <summary>Aktueller Stand der Aufgabe; ältere werden beim Start einmal neu angelegt.</summary>
    public const int TaskVersion = 2;

    /// <summary>
    /// Aufgabe anlegen bzw. löschen. Angelegt wird sie per XML, weil „schtasks /SC ONLOGON“ sonst Vorgaben setzt,
    /// die hier stören: Priorität 7 (niedriger als normal – bei voller CPU-Last stockt dann die Anzeige),
    /// Abbruch nach 3 Tagen Laufzeit und kein Start im Akkubetrieb.
    /// </summary>
    public static bool Set(bool enabled)
    {
        if (!enabled) return Run($"/Delete /TN \"{TaskName}\" /F") == 0;
        var exe = Environment.ProcessPath ?? "";
        string user = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
        string Esc(string s) => System.Security.SecurityElement.Escape(s) ?? "";
        var xml = $$"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Z10 Applet Engine</Description></RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{{Esc(user)}}</UserId></LogonTrigger></Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{{Esc(user)}}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec><Command>{{Esc(exe)}}</Command><Arguments>--autostart</Arguments></Exec>
              </Actions>
            </Task>
            """;
        var file = Path.Combine(Path.GetTempPath(), "z10-autostart.xml");
        try
        {
            File.WriteAllText(file, xml, System.Text.Encoding.Unicode);
            return Run($"/Create /TN \"{TaskName}\" /XML \"{file}\" /F") == 0;
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    private static int Run(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("schtasks.exe", args)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (p is null) return -1;
            p.WaitForExit(10_000);
            return p.ExitCode;
        }
        catch (Exception)
        {
            return -1;
        }
    }
}
