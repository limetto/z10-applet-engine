using static Z10.Core.Localization.Loc;
using Z10.Core.Device;
using Z10.Core.Model;
using Z10.Core.Rendering;
using Z10.Core.Sensors;
using Z10.Core.Storage;

namespace Z10.Core.Engine;

public enum EngineState { Searching, Connected, Conflict, Error }

/// <summary>
/// Steuert Rotation, Sensorabfrage, Rendering und das Senden an die Tastatur in einem Hintergrund-Thread.
/// </summary>
public sealed class AppletEngine : IDisposable
{
    private readonly ISensorSource _sensors;
    private readonly Func<IZ10Device?> _deviceFactory;
    private readonly Func<bool> _conflictCheck;
    private readonly AppletRenderer _renderer;
    private readonly SensorHistory _history = new();
    private readonly object _lock = new();

    private List<Applet> _applets = new();
    private AppSettings _settings;
    private Thread? _thread;
    private Thread? _sensorThread;
    private volatile bool _running;

    private Z10Display? _display;
    private DateTime _nextDeviceTry, _nextSensorUpdate, _nextRender, _switchAt;
    private string? _currentId;
    private Applet? _previewOverride;
    private Applet? _lastShown;
    private Framebuffer? _shownFrame;          // zuletzt angezeigtes Bild (Ausgangsbild für Übergänge)
    private Framebuffer? _transFrom;           // laufender Übergang: altes Bild
    private int _transDir;                     // +1 = neues Applet kommt von rechts, -1 = von links
    private DateTime _transStart;
    private bool _blink;
    private bool _backlightDirty = true;
    private DateTime _nextFullRefresh;
    private DateTime _forceFullUntil;
    private DateTime _deviceReadyAt;

    /// <summary>Pause zwischen letzter Displayseite und dem ersten Befehl eines Gerätebefehls.</summary>
    public TimeSpan JobStartDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Wartezeit nach dem Öffnen der Tastatur, bevor gesendet wird.</summary>
    public TimeSpan ConnectGrace { get; set; } = TimeSpan.FromMilliseconds(500);
    private bool _bootPending;
    private IReadOnlyList<Framebuffer>? _bootFrames;
    private DateTime _bootStart;
    private int _bootShown = -1;
    private bool _firstFrame;

    /// <summary>Pseudo-Applet, unter dem die Startanimation gemeldet wird.</summary>
    public static readonly Applet BootApplet = new() { Id = "boot", Name = L("Startanimation") };
    public static readonly Applet ScreensaverApplet = new() { Id = "screensaver", Name = L("Bildschirmschoner") };

    // ---- Bildschirmschoner ----
    private IScreensaver? _saver;
    private ScreensaverKind _saverKind;
    private DateTime _saverStart, _saverLast;
    private DateTime _saverPreviewUntil;
    private DateTime _lastActivity = DateTime.UtcNow;

    /// <summary>Zeit seit der letzten Eingabe (von der App, z. B. Tastatur-Hook). Null = nur E-Tasten zählen.</summary>
    public Func<TimeSpan>? IdleTime { get; set; }

    /// <summary>true, solange der Bildschirmschoner läuft.</summary>
    public bool ScreensaverActive { get { lock (_lock) return _saver is not null; } }

    /// <summary>Eingabe bemerkt (beendet den Bildschirmschoner).</summary>
    public void NotifyActivity()
    {
        lock (_lock) { _lastActivity = DateTime.UtcNow; _saverPreviewUntil = DateTime.MinValue; }
    }

    /// <summary>Bildschirmschoner zum Ausprobieren für einige Sekunden zeigen.</summary>
    public void PreviewScreensaver(TimeSpan duration)
    {
        lock (_lock)
        {
            _saverPreviewUntil = DateTime.UtcNow + duration;
            _saver = null;   // mit der aktuellen Auswahl neu starten
        }
    }

    private bool ScreensaverDue(DateTime now)
    {
        if (now < _saverPreviewUntil) return true;
        if (!_settings.ScreensaverEnabled || _previewOverride is not null || _bootFrames is not null) return false;
        var idle = now - _lastActivity;
        if (IdleTime is not null)
        {
            var external = IdleTime();
            if (external < idle) idle = external;
        }
        return idle >= TimeSpan.FromMinutes(Math.Max(1, _settings.ScreensaverMinutes));
    }

    /// <returns>true, wenn der Bildschirmschoner gezeichnet hat (dann keine Applets).</returns>
    private bool HandleScreensaver(DateTime now)
    {
        if (!ScreensaverDue(now))
        {
            if (_saver is not null)
            {
                // Ende: Applet sofort und komplett zurück
                _saver = null;
                _transFrom = null;
                _display?.Invalidate();
                _nextRender = DateTime.MinValue;
                _switchAt = now.AddSeconds(CurrentDuration());
            }
            return false;
        }
        if (_saver is null || _saverKind != _settings.ScreensaverKind)
        {
            _saverKind = _settings.ScreensaverKind;
            _saver = Screensavers.Create(_saverKind);
            _saverStart = _saverLast = now;
            _transFrom = null;
        }
        if (now - _saverLast < TimeSpan.FromMilliseconds(ScreensaverFrameMs) && _saverLast != _saverStart) return true;
        double dt = Math.Clamp((now - _saverLast).TotalSeconds, 0, 0.25);
        _saverLast = now;
        var fb = new Framebuffer();
        _saver.Render(fb, (now - _saverStart).TotalSeconds, dt);
        _shownFrame = fb;
        FrameRendered?.Invoke(fb, ScreensaverApplet);
        if (_display is not null && Sending) TryDevice(() => ShowOnDevice(fb));
        return true;
    }

    /// <summary>Mindestabstand der Bildschirmschoner-Bilder (die Tastatur begrenzt zusätzlich).</summary>
    public int ScreensaverFrameMs { get; set; } = 40;

    /// <summary>
    /// Abstand, in dem alle Seiten neu gesendet werden, auch wenn sich nichts geändert hat. Fängt ab, dass die
    /// Tastatur ihren Displayspeicher verliert (Ruhezustand, Neuverbindung), ohne dass die Engine es bemerkt.
    /// </summary>
    public TimeSpan FullRefreshInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>So lange nach einem Gerätebefehl werden alle Bilder komplett gesendet.</summary>
    public TimeSpan AfterJobRefresh { get; set; } = TimeSpan.FromSeconds(4);

    public event Action<Framebuffer, Applet>? FrameRendered;
    public event Action? StatusChanged;

    /// <summary>Aktives Profil der Tastatur (1..5), null solange unbekannt.</summary>
    public int? ActiveProfile { get; private set; }

    /// <summary>Das aktive Profil hat sich geändert (aus beliebigem Thread).</summary>
    public event Action<int>? ProfileChanged;

    /// <summary>Neues aktives Profil bekannt geworden (Meldung der Tastatur, Lesen oder Wechsel).</summary>
    public void NotifyProfile(int profile)
    {
        if (profile is < 1 or > 5 || ActiveProfile == profile) return;
        ActiveProfile = profile;
        ProfileChanged?.Invoke(profile);
    }

    public EngineState State { get; private set; } = EngineState.Searching;
    public string StatusText { get; private set; } = L("Suche Tastatur …");
    public string? DeviceInfo { get; private set; }
    public SensorHistory History => _history;
    public AppletRenderer Renderer => _renderer;
    public ISensorSource Sensors => _sensors;

    public AppletEngine(ISensorSource sensors, ITextRasterizer text, Func<IZ10Device?> deviceFactory,
        Func<bool> conflictCheck, AppSettings settings)
    {
        _sensors = sensors;
        _deviceFactory = deviceFactory;
        _conflictCheck = conflictCheck;
        _settings = settings;
        _renderer = new AppletRenderer(text, sensors, _history);
        _history.IntervalMs = (int)SensorInterval.TotalMilliseconds;
    }

    public bool Paused
    {
        get => _settings.RotationPaused;
        set { _settings.RotationPaused = value; lock (_lock) _switchAt = DateTime.UtcNow.AddSeconds(CurrentDuration()); }
    }

    public Applet? Current
    {
        get { lock (_lock) return _lastShown; }
    }

    public void SetApplets(IEnumerable<Applet> applets)
    {
        lock (_lock)
        {
            _applets = applets.OrderBy(a => a.Order).ToList();
            _nextRender = DateTime.MinValue;
        }
    }

    public void UpdateSettings(AppSettings settings)
    {
        lock (_lock)
        {
            _settings = settings;
            _history.IntervalMs = (int)SensorInterval.TotalMilliseconds;
            _backlightDirty = true;
            if (_display is not null) _display.Device.PageDelay = TimeSpan.FromMilliseconds(Math.Max(10, settings.PageDelayMs));
        }
    }

    private string[] _extraSensors = Array.Empty<string>();

    /// <summary>Zusätzliche Sensoren, deren Verlauf aufgezeichnet wird (z. B. aus dem Layout-Editor ohne Live-Anzeige).</summary>
    public void TrackSensors(IEnumerable<string> ids)
    {
        var arr = ids.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct().ToArray();
        lock (_lock) _extraSensors = arr;
    }

    /// <summary>Zeigt ein (noch nicht gespeichertes) Applet dauerhaft an, z. B. aus dem Layout-Editor. null = zurück zur Rotation.</summary>
    public void SetPreview(Applet? applet)
    {
        lock (_lock) { _previewOverride = applet; _nextRender = DateTime.MinValue; }
    }

    public void Show(string appletId)
    {
        lock (_lock)
        {
            _currentId = appletId;
            _switchAt = DateTime.UtcNow.AddSeconds(CurrentDuration());
            _nextRender = DateTime.MinValue;
        }
    }

    /// <summary>Führt die eingestellte Aktion einer E-Taste aus (nur beim Drücken, nicht beim Loslassen).</summary>
    public void HandleKey(Device.Z10Keys.KeyEvent key)
    {
        // Jede gemeldete Taste zählt als Aktivität (beendet den Bildschirmschoner) …
        if (key.Pressed)
        {
            bool wasSaving;
            lock (_lock) wasSaving = _saver is not null;
            NotifyActivity();
            if (wasSaving) return;   // erster Druck weckt nur auf
        }
        // … ausgewertet und angezeigt werden aber nur die E-Tasten
        if (!key.Pressed || !key.IsEKey || !_settings.KeysEnabled) return;
        var action = key.Code switch
        {
            Device.Z10Keys.E6 => _settings.E6Action,
            Device.Z10Keys.E7 => _settings.E7Action,
            _ => KeyAction.None,
        };
        LastKey = key.Name;
        switch (action)
        {
            case KeyAction.Previous: Previous(); break;
            case KeyAction.Next: Next(); break;
            case KeyAction.TogglePause: Paused = !Paused; break;
            case KeyAction.ToggleDisplay: SetSuspended(!Suspended); break;
        }
        KeyPressed?.Invoke(key, action);
    }

    /// <summary>Zuletzt gedrückte E-Taste (für die Anzeige in den Einstellungen).</summary>
    public string? LastKey { get; private set; }

    public event Action<Device.Z10Keys.KeyEvent, KeyAction>? KeyPressed;

    public void Next() => Step(+1);
    public void Previous() => Step(-1);

    private void Step(int dir)
    {
        lock (_lock)
        {
            var enabled = RotationList();
            if (enabled.Count == 0) return;
            int idx = enabled.FindIndex(a => a.Id == _currentId);
            idx = idx < 0 ? 0 : (idx + dir + enabled.Count) % enabled.Count;
            if (enabled[idx].Id != _currentId) StartTransition(dir);
            _currentId = enabled[idx].Id;
            _switchAt = DateTime.UtcNow.AddSeconds(CurrentDuration());
            _nextRender = DateTime.MinValue;
        }
    }

    /// <summary>true, solange eine Übergangsanimation läuft.</summary>
    public bool InTransition { get { lock (_lock) return _transFrom is not null; } }

    private void StartTransition(int dir)
    {
        if (!_settings.TransitionEnabled || _settings.TransitionMs <= 0 || _shownFrame is null
            || _previewOverride is not null || _bootFrames is not null)
        {
            _transFrom = null;
            return;
        }
        _transFrom = _shownFrame.Clone();
        _transDir = dir >= 0 ? 1 : -1;
        _transStart = DateTime.MinValue;   // Uhr startet mit dem ersten Übergangsbild
    }

    /// <summary>Setzt altes und neues Bild für Fortschritt <paramref name="t"/> (0..1) nebeneinander.</summary>
    public static Framebuffer ComposeSlide(MonoBitmap from, MonoBitmap to, int dir, double t)
    {
        double eased = 1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 3);   // ease-out
        int w = Z10Protocol.Width;
        int offset = (int)Math.Round(eased * w);
        var fb = new Framebuffer();
        if (dir >= 0)
        {
            fb.Blit(from, -offset, 0);
            fb.Blit(to, w - offset, 0);
        }
        else
        {
            fb.Blit(from, offset, 0);
            fb.Blit(to, offset - w, 0);
        }
        return fb;
    }

    /// <summary>Läuft gerade eine Medienwiedergabe (für Applets „nur bei Wiedergabe“)?</summary>
    public bool MediaPlaying => _renderer.Media?.Current?.IsPlaying == true;

    /// <summary>
    /// Applets in der Rotation: aktivierte, ohne die „nur bei Wiedergabe“-Applets, solange nichts läuft.
    /// Bleibt dabei nichts übrig, alle aktivierten (das Display soll nicht leer sein).
    /// </summary>
    private List<Applet> RotationList()
    {
        var enabled = _applets.Where(a => a.Enabled).ToList();
        if (MediaPlaying) return enabled;
        var visible = enabled.Where(a => !a.OnlyWhenMediaPlaying).ToList();
        return visible.Count > 0 ? visible : enabled;
    }

    private int CurrentDuration()
    {
        var a = _applets.FirstOrDefault(x => x.Id == _currentId);
        return a is null || a.DurationSeconds <= 0 ? int.MaxValue / 4 : a.DurationSeconds;
    }

    private bool _highPriority;

    /// <summary>
    /// Anzeige- und Sensor-Thread mit erhöhter Priorität laufen lassen. Beide schlafen fast immer; bei 100 % CPU-Last
    /// sorgt das dafür, dass das Display trotzdem pünktlich aktualisiert wird.
    /// </summary>
    public bool HighPriority
    {
        get => _highPriority;
        set
        {
            _highPriority = value;
            var p = value ? ThreadPriority.AboveNormal : ThreadPriority.Normal;
            try
            {
                if (_thread is { IsAlive: true }) _thread.Priority = p;
                if (_sensorThread is { IsAlive: true }) _sensorThread.Priority = p;
            }
            catch (ThreadStateException) { }
        }
    }

    public void Start()
    {
        if (_running) return;
        _running = true;
        _bootPending = _settings.BootAnimation;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Z10 Engine",
                                     Priority = _highPriority ? ThreadPriority.AboveNormal : ThreadPriority.Normal };
        // STA, damit die App Systemschriften mit WPF rendern kann.
        if (OperatingSystem.IsWindows()) _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        // Sensoren in eigenem Thread lesen: Das erste Öffnen von LibreHardwareMonitor dauert mehrere Sekunden
        // und ein Durchlauf oft einige 100 ms – das soll die Anzeige (und die Startanimation) nicht ausbremsen.
        _sensorThread = new Thread(SensorLoop) { IsBackground = true, Name = "Z10 Sensoren",
                                                 Priority = _highPriority ? ThreadPriority.AboveNormal : ThreadPriority.Normal };
        _sensorThread.Start();
    }

    public void Stop()
    {
        _running = false;
        // Ein laufender Beleuchtungs-Schreibvorgang darf nicht abgebrochen werden (Flash)
        _thread?.Join(DeviceBusy ? TimeSpan.FromSeconds(30) : TimeSpan.FromSeconds(3));
        _thread = null;
        _sensorThread?.Join(TimeSpan.FromSeconds(3));
        _sensorThread = null;
        lock (_lock)
        {
            if (_display is not null)
            {
                try { if (_settings.ReleaseOnExit) _display.Release(); } catch (IOException) { }
                _display.Device.Dispose();
                _display = null;
            }
        }
    }

    /// <summary>true = Display an die Tastatur-Firmware zurückgegeben, die Engine sendet nichts mehr.</summary>
    public bool Suspended { get; private set; }

    /// <summary>Wegen Herunterfahren, Abmelden oder Energiesparen angehalten (unabhängig von <see cref="Suspended"/>).</summary>
    public bool Halted { get; private set; }

    private bool Sending => !Suspended && !Halted;

    /// <summary>
    /// Beim Herunterfahren, Abmelden oder Energiesparen: sofort aufhören zu senden und das Display an die Tastatur
    /// zurückgeben, damit dort nicht das letzte Bild stehen bleibt, sondern wieder die EVGA-Anzeige erscheint.
    /// Mit <c>false</c> (nach dem Aufwachen) übernimmt die Engine das Display wieder.
    /// Ein laufender Beleuchtungs-Schreibvorgang wird abgewartet (höchstens <paramref name="waitForJob"/>).
    /// </summary>
    public void Halt(bool halt, TimeSpan? waitForJob = null)
    {
        if (halt && DeviceBusy)
        {
            var until = DateTime.UtcNow + (waitForJob ?? TimeSpan.FromSeconds(3));
            while (DeviceBusy && DateTime.UtcNow < until) Thread.Sleep(50);
        }
        lock (_lock)
        {
            if (Halted == halt) return;
            Halted = halt;
            if (halt)
            {
                if (!Suspended) { try { _display?.Release(); } catch (IOException) { } }
            }
            else if (!Suspended)
            {
                _display?.Invalidate();
                _backlightDirty = true;
                _firstFrame = true;
                _nextRender = DateTime.MinValue;
                _nextDeviceTry = DateTime.MinValue;
            }
        }
        StatusChanged?.Invoke();
    }

    /// <summary>Nach Ruhezustand o. Ä.: alle Seiten und Helligkeit/Kontrast sofort neu senden.</summary>
    public void InvalidateDisplay()
    {
        lock (_lock)
        {
            _display?.Invalidate();
            _backlightDirty = true;
            _nextRender = DateTime.MinValue;
            _nextDeviceTry = DateTime.MinValue;
        }
    }

    public void SetSuspended(bool suspended)
    {
        lock (_lock)
        {
            if (Suspended == suspended) return;
            Suspended = suspended;
            if (suspended && DeviceBusy) _releaseAfterJob = true;
            else if (suspended) { try { _display?.Release(); } catch (IOException) { } }
            else { _display?.Invalidate(); _firstFrame = true; _nextRender = DateTime.MinValue; }
        }
        StatusChanged?.Invoke();
    }

    public void Dispose() => Stop();

    private readonly object _jobLock = new();
    private (Func<IZ10Device, object?> Run, string? Message, TaskCompletionSource<object?> Done)? _job;
    private bool _releaseAfterJob;

    /// <summary>true, solange ein Gerätebefehl (z. B. Beleuchtung schreiben) läuft. Die Anzeige steht so lange.</summary>
    public bool DeviceBusy { get; private set; }

    /// <summary>
    /// Führt einen längeren Gerätebefehl im Engine-Thread aus. Die Anzeige wird währenddessen angehalten und zeigt
    /// <paramref name="lcdMessage"/> (null = Anzeige bleibt, für kurze Befehle). Schlägt mit IOException fehl, wenn die Tastatur nicht verbunden ist.
    /// </summary>
    public async Task<T> RunDeviceJob<T>(Func<IZ10Device, T> job, string? lcdMessage)
    {
        var done = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_jobLock)
        {
            if (_job is not null || DeviceBusy) throw new InvalidOperationException(L("Es läuft bereits ein Gerätebefehl."));
            _job = (d => job(d), lcdMessage, done);
        }
        if (_thread is null) RunPendingJob();     // ohne Start() (Tests)
        return (T)(await done.Task)!;
    }

    private void RunPendingJob()
    {
        (Func<IZ10Device, object?> Run, string? Message, TaskCompletionSource<object?> Done) job;
        lock (_jobLock)
        {
            if (_job is null) return;
            job = _job.Value;
            _job = null;
            DeviceBusy = true;
        }

        Z10Display? display;
        string oldText;
        lock (_lock)
        {
            display = _display;
            oldText = StatusText;
            if (display is not null && Sending && job.Message is not null)
                TryDevice(() => display.Show(MessageFrame(job.Message)));
            if (display is not null) Thread.Sleep(JobStartDelay);   // Tastatur nach den Displayseiten kurz Luft lassen
            display = _display;
        }

        try
        {
            if (display is null) throw new IOException(L("Die Tastatur ist nicht verbunden."));
            if (job.Message is not null) SetStatus(State, job.Message);
            job.Done.SetResult(job.Run(display.Device));
        }
        catch (Exception ex)
        {
            job.Done.SetException(ex);
        }
        finally
        {
            lock (_lock)
            {
                DeviceBusy = false;
                if (_display is not null)
                {
                    if (job.Message is not null)
                    {
                        _display.Invalidate();
                        _backlightDirty = true;
                        _firstFrame = true;
                    }
                    // Nach dem Speichern ins Flash verwirft die Tastatur noch eine Weile Display-Seiten. Solange
                    // jedes Bild komplett senden, sonst bleibt die Meldung in unveränderten Zeilen stehen.
                    if (job.Message is not null) _forceFullUntil = DateTime.UtcNow + AfterJobRefresh;
                    if (_releaseAfterJob && Suspended) { try { _display.Release(); } catch (IOException) { } }
                }
                _releaseAfterJob = false;
                _nextRender = DateTime.MinValue;
            }
            if (job.Message is not null && StatusText == job.Message) SetStatus(State, oldText);
        }
    }

    private static Framebuffer MessageFrame(string message)
    {
        var fb = new Framebuffer();
        var font = PixelFont.Default;
        var lines = message.Split('\n');
        int y = (Z10Protocol.Height - lines.Length * 9 + 2) / 2;
        foreach (var line in lines)
        {
            var bmp = font.Render(line);
            fb.Blit(bmp, (Z10Protocol.Width - bmp.Width) / 2, y);
            y += 9;
        }
        return fb;
    }

    /// <summary>Ein Durchlauf der Schleife. Öffentlich für Tests.</summary>
    public void Tick(DateTime utcNow)
    {
        lock (_lock)
        {
            HandleDevice(utcNow);
            if (_sensorThread is null) HandleSensors(utcNow);   // ohne Start() (Tests): direkt im Takt
            if (_display is not null && utcNow < _deviceReadyAt) return;   // Tastatur gerade erst geöffnet
            if (HandleScreensaver(utcNow)) return;
            HandleRotation(utcNow);
            HandleRender(utcNow);
        }
    }

    private void Loop()
    {
        while (_running)
        {
            RunPendingJob();
            try { Tick(DateTime.UtcNow); }
            catch (Exception ex) { SetStatus(EngineState.Error, L("Fehler:") + " " + ex.Message); }
            Thread.Sleep(_transFrom is not null || _saver is not null ? 5 : 50);   // Übergang so flüssig wie die Tastatur erlaubt
        }
    }

    private void HandleDevice(DateTime now)
    {
        if (_conflictCheck())
        {
            if (_display is not null)
            {
                try { _display.Release(); } catch (IOException) { }
                _display.Device.Dispose();
                _display = null;
            }
            SetStatus(EngineState.Conflict, L("EVGA Unleash läuft – Display freigegeben"));
            return;
        }

        if (_display is null && now >= _nextDeviceTry)
        {
            _nextDeviceTry = now.AddSeconds(3);
            var dev = _deviceFactory();
            if (dev is null)
            {
                SetStatus(EngineState.Searching, L("Tastatur nicht gefunden – suche weiter …"));
                return;
            }
            dev.PageDelay = TimeSpan.FromMilliseconds(Math.Max(10, _settings.PageDelayMs));
            _display = new Z10Display(dev);
            _backlightDirty = true;
            // Nach dem Öffnen (Programmstart, Aufwachen, Einstecken) der Tastatur kurz Zeit lassen,
            // bevor die ersten Befehle kommen
            _deviceReadyAt = now + ConnectGrace;
            _nextRender = DateTime.MinValue;
            DeviceInfo = dev.Description;
            _firstFrame = true;
            SetStatus(EngineState.Connected, L("Z10 verbunden"));
            if (_bootPending)
            {
                // Startanimation einmal pro Programmstart, sobald die Tastatur da ist
                _bootPending = false;
                _bootFrames = BootAnimation.Frames();
                _bootStart = now;
                _bootShown = -1;
            }
        }

        if (_display is not null && now < _deviceReadyAt) return;

        if (_display is not null && _backlightDirty && Sending)
        {
            _backlightDirty = false;
            TryDevice(() => _display.SetBacklight(_settings.Brightness, _settings.Contrast));
        }
    }

    /// <summary>Abfrageintervall der Sensoren (aus den Einstellungen, 100 ms … 10 s).</summary>
    public TimeSpan SensorInterval => TimeSpan.FromMilliseconds(Math.Clamp(_settings.SensorIntervalMs, 100, 10_000));

    private void HandleSensors(DateTime now)
    {
        if (now < _nextSensorUpdate) return;
        _nextSensorUpdate = now + SensorInterval;
        UpdateSensors();
    }

    private void SensorLoop()
    {
        while (_running)
        {
            var start = DateTime.UtcNow;
            try { UpdateSensors(); }
            catch (Exception) { /* Fehler stehen in _sensors.Error */ }
            var wait = SensorInterval - (DateTime.UtcNow - start);
            Thread.Sleep(wait > TimeSpan.FromMilliseconds(20) ? wait : TimeSpan.FromMilliseconds(20));
        }
    }

    private void UpdateSensors()
    {
        List<string> used;
        lock (_lock)
        {
            used = _applets.Append(_previewOverride).Where(a => a is not null)
                .SelectMany(a => a!.SensorIds).Concat(_extraSensors).Distinct().ToList();
        }
        // Quellen dürfen sich auf die gebrauchten Sensoren beschränken, der Rest wird seltener aufgefrischt
        (_sensors as IWantedSensors)?.SetWanted(used);
        _sensors.Update();
        // Verlauf für alle verwendeten Sensoren aufzeichnen (Verlaufs-Bausteine und Glättung)
        foreach (var id in used) _history.Record(id, _sensors.GetValue(id));
    }

    private void HandleRotation(DateTime now)
    {
        if (_previewOverride is not null) return;
        // Ein von Hand gezeigtes „nur bei Wiedergabe“-Applet bleibt seine Anzeigedauer lang stehen
        var enabled = _applets.Where(a => a.Enabled).ToList();
        if (enabled.Count == 0) { _currentId = null; return; }
        if (_currentId is null || enabled.All(a => a.Id != _currentId))
        {
            _currentId = RotationList()[0].Id;
            _switchAt = now.AddSeconds(CurrentDuration());
            _nextRender = DateTime.MinValue;
        }
        else if (!Paused && now >= _switchAt)
        {
            Step(+1);
            _switchAt = now.AddSeconds(CurrentDuration());
        }
    }

    private void HandleRender(DateTime now)
    {
        if (_bootFrames is not null && _previewOverride is null)
        {
            // Uhr der Animation startet erst mit dem ersten wirklich gezeigten Bild
            if (_bootShown < 0) _bootStart = now;
            int idx = (int)((now - _bootStart).TotalMilliseconds / BootAnimation.FrameMs);
            if (idx < _bootFrames.Count)
            {
                if (idx != _bootShown)
                {
                    _bootShown = idx;
                    var frame = _bootFrames[idx];
                    FrameRendered?.Invoke(frame, BootApplet);
                    if (_display is not null && Sending) TryDevice(() => ShowOnDevice(frame));
                }
                return;
            }
            _bootFrames = null;
            _nextRender = DateTime.MinValue;
        }

        var applet = _previewOverride
                     ?? _applets.FirstOrDefault(a => a.Enabled && a.ShowOnWarning && _renderer.HasWarning(a))
                     ?? _applets.FirstOrDefault(a => a.Id == _currentId);
        if (applet is null) return;

        if (_transFrom is not null)
        {
            if (_previewOverride is not null || applet.Id != _currentId) _transFrom = null;   // Warnung/Editor hat Vorrang
            else
            {
                if (_transStart == DateTime.MinValue) _transStart = now;
                double t = (now - _transStart).TotalMilliseconds / Math.Max(1, _settings.TransitionMs);
                if (t < 1)
                {
                    var target = new Framebuffer();
                    _renderer.Render(applet, target, DateTime.Now, _blink);
                    var slide = ComposeSlide(_transFrom, target, _transDir, t);
                    _lastShown = applet;
                    _shownFrame = slide;     // erneuter Wechsel mitten im Übergang startet vom aktuellen Bild
                    FrameRendered?.Invoke(slide, applet);
                    if (_display is not null && Sending) TryDevice(() => ShowOnDevice(slide));
                    return;
                }
                _transFrom = null;
                _nextRender = DateTime.MinValue;
            }
        }

        if (!ReferenceEquals(applet, _lastShown)) _nextRender = DateTime.MinValue;
        if (now < _nextRender) return;
        int refresh = Math.Max(100, applet.RefreshMs);
        if (now < _forceFullUntil) refresh = Math.Min(refresh, 250);   // nach Gerätebefehl schnell nachziehen
        if (_renderer.NeedsFastRefresh(applet, DateTime.Now)) refresh = Math.Min(refresh, 100);   // Animationen/Lauftext flüssig halten
        _nextRender = now.AddMilliseconds(refresh);
        if (now >= _nextFullRefresh || now < _forceFullUntil)
        {
            _display?.Invalidate();
            _nextFullRefresh = now + FullRefreshInterval;
        }
        _blink = !_blink;

        var fb = new Framebuffer();
        _renderer.Render(applet, fb, DateTime.Now, _blink);
        _lastShown = applet;
        _shownFrame = fb;
        FrameRendered?.Invoke(fb, applet);
        if (_display is not null && Sending) TryDevice(() => ShowOnDevice(fb));
    }

    private void ShowOnDevice(Framebuffer fb)
    {
        if (_display is null) return;
        if (_firstFrame)
        {
            _firstFrame = false;
            _display.ShowFirst(fb);
        }
        else
        {
            _display.Show(fb);
        }
    }

    private void TryDevice(Action action)
    {
        try
        {
            action();
        }
        catch (IOException ex)
        {
            _display?.Device.Dispose();
            _display = null;
            _nextDeviceTry = DateTime.UtcNow.AddSeconds(3);
            SetStatus(EngineState.Error, L("Verbindung verloren:") + " " + ex.Message);
        }
    }

    private void SetStatus(EngineState state, string text)
    {
        if (State == state && StatusText == text) return;
        State = state;
        StatusText = text;
        StatusChanged?.Invoke();
    }
}
