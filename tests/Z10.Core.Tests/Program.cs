using Z10.Core.Localization;
using System.Globalization;
using System.Text.Json;
using Z10.Core.Device;
using Z10.Core.Engine;
using Z10.Core.Media;
using Z10.Core.Updates;
using Z10.Core.Weather;
using Z10.Core.Model;
using Z10.Core.Rendering;
using Z10.Core.Sensors;
using Z10.Core.Storage;

// Kleiner Testlauf ohne externe Pakete. Rückgabewert != 0 bei Fehlern (für CI).
// "--dump <Ordner>" schreibt zusätzlich alle Vorlagen als PBM-Bilder (Vorschau ohne Tastatur).
if (args.Length == 2 && args[0] == "--boot")
{
    Directory.CreateDirectory(args[1]);
    int i = 0;
    foreach (var fb in BootAnimation.Frames())
    {
        var sb = new System.Text.StringBuilder($"P1\n{fb.Width} {fb.Height}\n");
        for (int y = 0; y < fb.Height; y++)
            sb.AppendLine(string.Join(" ", Enumerable.Range(0, fb.Width).Select(x => fb[x, y] ? "1" : "0")));
        File.WriteAllText(Path.Combine(args[1], $"f{i++:000}.pbm"), sb.ToString());
    }
    return 0;
}
if (args.Length == 2 && args[0] == "--dump")
{
    {
        // Schriftprobe: Vergrößerung 2–4, fein und blockig
        var sample = new MonoBitmap(160 * 2 + 8, 200);
        int sy = 0;
        foreach (var size in new[] { 2, 3, 4 })
        {
            foreach (var (font, ox) in new[] { ("pixel", 0), ("pixel-block", 168) })
            {
                var st = new TextStyle { Font = font, Size = size };
                sample.Blit(PixelTextRasterizer.Instance.Render(size == 4 ? "12:34" : "23°C 45%", st), ox, sy);
                sample.Blit(PixelTextRasterizer.Instance.Render(size == 4 ? "Wäg" : "Hallo Wäg", st), ox, sy + 8 * size);
            }
            sy += 16 * size + 4;
        }
        Directory.CreateDirectory(args[1]);
        File.WriteAllText(Path.Combine(args[1], "Schrift.pbm"), $"P1\n{sample.Width} {sample.Height}\n" +
            string.Join("\n", Enumerable.Range(0, sample.Height).Select(y => string.Join(" ", Enumerable.Range(0, sample.Width).Select(x => sample[x, y] ? "1" : "0")))));
        // Schneefall nach 1 s, 20 s, 60 s und 5 min
        {
            var saver = Screensavers.Create(ScreensaverKind.Snowfall, 7);
            var strip = new MonoBitmap(160, 4 * 34);
            double t = 0; int row = 0;
            foreach (var until in new[] { 1.0, 20, 60, 300 })
            {
                Framebuffer last = new();
                while (t < until) { last = new Framebuffer(); saver.Render(last, t, 0.1); t += 0.1; }
                strip.Blit(last, 0, row++ * 34);
            }
            Directory.CreateDirectory(args[1]);
            File.WriteAllText(Path.Combine(args[1], "Schneefall.pbm"), $"P1\n{strip.Width} {strip.Height}\n" +
                string.Join("\n", Enumerable.Range(0, strip.Height).Select(y => string.Join(" ", Enumerable.Range(0, strip.Width).Select(x => strip[x, y] ? "1" : "0")))));
        }
        // Bogen mit allen animierten Wettersymbolen: je Zeile ein Symbol, 8 Zeitpunkte
        var names = WeatherIcons.Kinds.SelectMany(k => new[] { k + WeatherIcons.Suffix8, k + WeatherIcons.Suffix16 }).ToList();
        var sheet = new MonoBitmap(8 * 20, names.Count * 18);
        for (int n = 0; n < names.Count; n++)
            for (int f = 0; f < 8; f++)
                sheet.Blit(Icons.Get(names[n], null, f * 130), f * 20, n * 18);
        Directory.CreateDirectory(args[1]);
        File.WriteAllText(Path.Combine(args[1], "WetterSymbole.pbm"), $"P1\n{sheet.Width} {sheet.Height}\n" +
            string.Join("\n", Enumerable.Range(0, sheet.Height).Select(y => string.Join(" ", Enumerable.Range(0, sheet.Width).Select(x => sheet[x, y] ? "1" : "0")))));
    }
    Directory.CreateDirectory(args[1]);
    var demoMedia = new StaticMediaProvider { Current = new MediaInfo("Bohemian Rhapsody", "Queen", "A Night at the Opera", "Spotify",
        MediaStatus.Playing, TimeSpan.FromSeconds(83), TimeSpan.FromSeconds(354), DateTime.UtcNow) };
    var demoWeather = new StaticWeatherSource { PlaceName = "Hannover", Current = new WeatherReport
    {
        Source = "Demo", Temperature = 4.6, Condition = WeatherCondition.Rain, IsDay = true,
        Days = new[] { new WeatherDay(DateOnly.FromDateTime(DateTime.Today), 6.1, 2.3, 80, WeatherCondition.Rain) },
    } };
    var demoHub = new SensorHub(StaticSensorSource.Demo(), new MediaSensorSource(demoMedia), new WeatherSensorSource(demoWeather));
    demoHub.Update();
    var rd = new AppletRenderer(PixelTextRasterizer.Instance, demoHub, new SensorHistory()) { Culture = CultureInfo.GetCultureInfo("de-DE"), Media = demoMedia, Weather = demoWeather };
    foreach (var a in DefaultApplets.Create().Append(DefaultApplets.WeatherApplet(9)))
    {
        var fb = new Framebuffer();
        rd.Render(a, fb, new DateTime(2026, 11, 20, 10, 42, 17));
        var sb = new System.Text.StringBuilder($"P1\n{fb.Width} {fb.Height}\n");
        for (int y = 0; y < fb.Height; y++)
            sb.AppendLine(string.Join(" ", Enumerable.Range(0, fb.Width).Select(x => fb[x, y] ? "1" : "0")));
        File.WriteAllText(Path.Combine(args[1], a.Name.Replace(' ', '_').Replace('&', '+') + ".pbm"), sb.ToString());
    }
    return 0;
}

var tests = new List<(string Name, Action Body)>
{
    ("Bit 7 ist das oberste Pixel einer Seite", () =>
    {
        var fb = new Framebuffer();
        fb[0, 0] = true;      // Seite 0 oben, oberste Zeile
        fb[1, 7] = true;      // Seite 0, unterste Zeile
        fb[2, 8] = true;      // Seite 1, oberste Zeile
        var p = fb.ToPages();
        Eq(0x80, p[0][0]); Eq(0x01, p[0][1]); Eq(0x80, p[1][2]);
    }),
    ("Logische Seite 0 (oben) ist Geräteseite 3", () =>
    {
        Eq(3, Z10Protocol.ToDevicePage(0)); Eq(0, Z10Protocol.ToDevicePage(3));
    }),
    ("Report-Aufbau Seite und Freigabe", () =>
    {
        var cols = Enumerable.Range(0, 160).Select(i => (byte)i).ToArray();
        var r = Z10Protocol.BuildPageReport(2, cols);
        Eq(264, r.Length); Eq(0x07, r[0]); Eq(0x21, r[1]); Eq(2, r[2]); Eq(0, r[7]); Eq(0, r[8]); Eq(159, r[167]); Eq(0, r[168]);
        var rel = Z10Protocol.BuildReleaseReport();
        Eq(0xFE, rel[2]);
        var bl = Z10Protocol.BuildBacklightReport(5, 3);
        Eq(0x20, bl[1]); Eq(0x18, bl[2]); Eq(4, bl[3]);
    }),
    ("Display sendet 0,1,2,3 und Seite 3 immer zuletzt", () =>
    {
        var dev = new FakeDevice();
        var d = new Z10Display(dev);
        var fb = new Framebuffer();
        d.Show(fb);
        Seq(new[] { 0, 1, 2, 3 }, dev.Pages);
        dev.Pages.Clear();
        d.Show(fb);                       // nichts geändert → nur Seite 3
        Seq(new[] { 3 }, dev.Pages);
        dev.Pages.Clear();
        fb[0, 31] = true;                 // unterste Zeile = Geräteseite 0
        d.Show(fb);
        Seq(new[] { 0, 3 }, dev.Pages);
    }),
    ("Pixelschrift: Glyphen vollständig, Ziffern gleich breit", () =>
    {
        var f = PixelFont.Default;
        foreach (var c in Enumerable.Range(32, 95).Select(i => (char)i)) True(f.HasGlyph(c), $"Glyph fehlt: {c}");
        Eq(f.Measure("1"), f.Measure("8"));
        Eq(7, f.LineHeight()); Eq(21, f.LineHeight(3));
        var bmp = f.Render("_", 1);
        True(bmp[0, 6] && !bmp[0, 0], "Unterstrich unten");
        Eq(f.Measure("88", 2), 2 * f.Measure("88", 1));
    }),
    ("Formatierung von Sensorwerten", () =>
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        Eq("54°C", ValueFormatter.Format("{value:0}°C", 54.4, de));
        Eq("4,2 GHz", ValueFormatter.Format("{value/1000:0.0} GHz", 4210, de));
        Eq("Last 23%", ValueFormatter.Format("Last {value:0}%", 23.2, de));
        Eq("--°C", ValueFormatter.Format("{value:0}°C", null, de));
        Eq("80", ValueFormatter.Format("{value*8:0}", 10, de));
        Eq("ohne Wert", ValueFormatter.Format("ohne Wert", 1, de));
    }),
    ("Auto-Abfragen finden Sensoren in Reihenfolge", () =>
    {
        var s = new StaticSensorSource(new[]
        {
            new SensorInfo("/a/1", "CPU", "cpu", "Core Max", "Temperature", "°C", 70),
            new SensorInfo("/a/2", "CPU", "cpu", "Core (Tctl/Tdie)", "Temperature", "°C", 60),
        });
        Eq(60.0, s.GetValue(DefaultApplets.CpuTemp));
        Eq(null, s.GetValue("auto:gpu/Temperature/GPU Core"));
        Eq(70.0, s.GetValue("/a/1"));
    }),
    ("Applets: JSON hin und zurück", () =>
    {
        var list = DefaultApplets.Create();
        var json = JsonSerializer.Serialize(list, JsonDefaults.Options);
        True(json.Contains("\"type\": \"sensor\""), "Typfeld fehlt");
        var back = JsonSerializer.Deserialize<List<Applet>>(json, JsonDefaults.Options)!;
        Eq(list.Count, back.Count);
        Eq(list[0].Widgets.Count, back[0].Widgets.Count);
        True(back[0].Widgets[2] is SensorWidget { Style.Size: 3 }, "Stil geht verloren");
    }),
    ("Speicher legt Vorlagen an und lädt sie", () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "z10test-" + Guid.NewGuid().ToString("N"));
        var store = new AppStore(dir);
        var a = store.LoadApplets();
        Eq(DefaultApplets.Create().Count, a.Count);
        a[0].Name = "Geändert"; store.SaveApplet(a[0]);
        Eq("Geändert", new AppStore(dir).LoadApplets()[0].Name);
        Directory.Delete(dir, true);
    }),
    ("Alle Vorlagen rendern ohne Fehler und zeichnen etwas", () =>
    {
        var r = new AppletRenderer(PixelTextRasterizer.Instance, StaticSensorSource.Demo(), new SensorHistory());
        foreach (var a in DefaultApplets.Create())
        {
            var fb = new Framebuffer();
            r.Render(a, fb, new DateTime(2026, 11, 20, 10, 42, 17));
            True(fb.CountSet() > 20, $"{a.Name} ist leer");
        }
    }),
    ("Warnwert invertiert den Baustein", () =>
    {
        var src = new StaticSensorSource(new[] { new SensorInfo("/t", "x", "cpu", "T", "Temperature", "°C", 90) });
        var r = new AppletRenderer(PixelTextRasterizer.Instance, src, new SensorHistory());
        var a = new Applet { Widgets = { new BarWidget { X = 0, Y = 0, W = 10, H = 4, Sensor = "/t", Border = false, Warn = new WarnRule { Above = 85 } } } };
        var fb = new Framebuffer();
        r.Render(a, fb, DateTime.Now);
        True(r.HasWarning(a), "Warnung nicht erkannt");
        // 90 % gefüllt (9 Spalten) und dann invertiert → nur letzte Spalte an
        True(!fb[0, 0] && fb[9, 0], "Invertierung falsch");
    }),
    ("Verlauf zeichnet neuesten Wert rechts", () =>
    {
        var h = new SensorHistory();
        for (int i = 0; i < 10; i++) h.Record("/s", i == 9 ? 100 : 0);
        var r = new AppletRenderer(PixelTextRasterizer.Instance, StaticSensorSource.Demo(), h);
        var a = new Applet { Widgets = { new GraphWidget { X = 0, Y = 0, W = 20, H = 10, Sensor = "/s", Min = 0, Max = 100, Seconds = 10, Filled = true } } };
        var fb = new Framebuffer();
        r.Render(a, fb, DateTime.Now);
        True(fb[19, 0], "Spitze rechts oben fehlt");
        True(!fb[0, 0], "links oben darf nichts sein");
    }),
    ("Engine rotiert, sendet und gibt bei Unleash frei", () =>
    {
        var dev = new FakeDevice();
        bool conflict = false;
        var e = new AppletEngine(StaticSensorSource.Demo(), PixelTextRasterizer.Instance, () => dev, () => conflict, new AppSettings()) { ConnectGrace = TimeSpan.Zero };
        var apps = DefaultApplets.Create();
        e.SetApplets(apps);
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        e.Tick(t);
        Eq(EngineState.Connected, e.State);
        Eq("CPU", e.Current?.Name);
        True(dev.Reports.Any(r => r[1] == 0x20), "Helligkeit nicht gesetzt");
        True(dev.Pages.Count >= 4, "kein Bild gesendet");
        e.Tick(t.AddSeconds(9));
        Eq("GPU", e.Current?.Name);
        e.Previous(); e.Tick(t.AddSeconds(9.5));
        Eq("CPU", e.Current?.Name);
        conflict = true;
        e.Tick(t.AddSeconds(10));
        Eq(EngineState.Conflict, e.State);
        True(dev.Reports.Last()[2] == 0xFE, "nicht freigegeben");
    }),
    ("Tastaturbild: keine Überlappungen, E6/E7 neben Pfeil hoch", () =>
    {
        foreach (var l in Z10KeyLayout.Layouts)
        {
            var keys = Z10KeyLayout.For(l.Id).Keys;
            for (int i = 0; i < keys.Count; i++)
                for (int j = i + 1; j < keys.Count; j++)
                {
                    var (a, b) = (keys[i], keys[j]);
                    bool overlap = a.X < b.X + b.W - 0.01 && b.X < a.X + a.W - 0.01 && a.Y < b.Y + b.H - 0.01 && b.Y < a.Y + a.H - 0.01;
                    True(!overlap, $"{l.Id}: {a.Label} überlappt {b.Label}");
                }
            var up = keys.First(k => k.Position == Z10KeyLayout.PositionOf(0x52));
            var e6 = keys.First(k => k.Label == "E6");
            var e7 = keys.First(k => k.Label == "E7");
            Eq(up.Y, e6.Y); Eq(up.Y, e7.Y);
            True(e6.X < up.X && e7.X > up.X, "E6/E7 nicht links/rechts von Pfeil hoch");
            Eq(0.0, keys.Min(k => k.Y));
        }
    }),

    ("Ausblenden ohne Sensorwert", () =>
    {
        var src = new StaticSensorSource(new[] { new SensorInfo("/rtss/fps", "RTSS", "rtss", "Framerate", "Framerate", "FPS", null),
                                                 new SensorInfo("/cpu/load", "CPU", "cpu", "Last", "Load", "%", 42) });
        var r = new AppletRenderer(PixelTextRasterizer.Instance, src, new SensorHistory());
        var label = new TextWidget { Text = "FPS", X = 0, Y = 0, W = 20, VisibleIfSensor = "/rtss/fps" };
        var value = new SensorWidget { Sensor = "/rtss/fps", X = 30, Y = 0, W = 30, HideWhenUnavailable = true };
        var dashes = new SensorWidget { Sensor = "/rtss/fps", X = 0, Y = 10, W = 30 };
        var cpu = new SensorWidget { Sensor = "/cpu/load", X = 0, Y = 20, W = 30, HideWhenUnavailable = true, VisibleIfSensor = "/cpu/load" };
        var fb = new Framebuffer();
        r.Render(new Applet { Widgets = { label, value, dashes, cpu } }, fb, DateTime.Now);
        bool Any(int y0, int y1, int x0, int x1) { for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) if (fb[x, y]) return true; return false; }
        False(Any(0, 8, 0, 160), "FPS-Zeile sollte leer sein");
        True(Any(10, 18, 0, 30), "ohne Option bleibt „--“");
        True(Any(20, 28, 0, 30), "CPU mit Wert sollte sichtbar sein");
        False(r.IsVisible(value), "IsVisible");
        True(r.IsVisible(cpu), "IsVisible CPU");
    }),

    ("Wetter: Open-Meteo lesen", () =>
    {
        var json = """
        {"latitude":52.38,"longitude":9.73,"utc_offset_seconds":3600,"timezone":"Europe/Berlin",
         "current":{"time":"2026-12-02T15:45","interval":900,"temperature_2m":4.6,"apparent_temperature":1.2,"relative_humidity_2m":87,
                    "is_day":1,"precipitation":0.2,"weather_code":61,"cloud_cover":100,"pressure_msl":1012.3,
                    "wind_speed_10m":14.8,"wind_direction_10m":225,"wind_gusts_10m":33.1},
         "hourly":{"time":["2026-12-02T15:00","2026-12-02T16:00","2026-12-02T17:00"],"temperature_2m":[4.8,4.4,null],
                   "precipitation_probability":[80,60,40],"weather_code":[61,3,0]},
         "daily":{"time":["2026-12-02","2026-12-03"],"weather_code":[63,2],"temperature_2m_max":[6.1,5.0],
                  "temperature_2m_min":[2.3,-0.4],"precipitation_probability_max":[90,15]}}
        """;
        var now = new DateTimeOffset(2026, 12, 2, 15, 50, 0, TimeSpan.FromHours(1));
        var r = OpenMeteo.Parse(json, now);
        Eq(4.6, r.Temperature); Eq(1.2, r.FeelsLike); Eq(87.0, r.Humidity); Eq(14.8, r.WindSpeed);
        Eq(WeatherCondition.Rain, r.Condition);
        True(r.IsDay, "Tag");
        Eq(2, r.Hours.Count);                                       // 15:00 ist vorbei
        Eq(4.4, r.Hours[0].Temperature); Eq(null, r.Hours[1].Temperature);
        Eq(WeatherCondition.Cloudy, r.Hours[0].Condition);
        Eq(6.1, r.Today!.Max); Eq(-0.4, r.Tomorrow!.Min); Eq(WeatherCondition.PartlyCloudy, r.Tomorrow.Condition);
        Eq(WeatherCondition.Thunderstorm, OpenMeteo.FromWmo(95));
        Eq(WeatherCondition.Snow, OpenMeteo.FromWmo(86));
        Eq(WeatherCondition.Sleet, OpenMeteo.FromWmo(67));

        var de = CultureInfo.GetCultureInfo("de-DE");
        Eq("5° Regen", WeatherText.Get(r, WeatherField.Summary, "Hannover", de));
        Eq("6° / 2° · 90 %", WeatherText.Get(r, WeatherField.TodayRange, "", de));
        Eq("Hannover", WeatherText.Get(r, WeatherField.PlaceOrAlert, "Hannover", de));
        Eq("15 km/h SW Böen 33", WeatherText.Get(r, WeatherField.Wind, "", de));
        Eq("", WeatherText.Get(null, WeatherField.Summary, "", de));

        var places = OpenMeteo.ParseGeocode("""{"results":[{"name":"Hannover","latitude":52.37,"longitude":9.73,"country":"Deutschland","admin1":"Niedersachsen"},{"name":"kaputt"}]}""");
        Eq(1, places.Count);
        Eq("Hannover, Niedersachsen, Deutschland", places[0].Display);
        Eq(0, OpenMeteo.ParseGeocode("{\"generationtime_ms\":0.5}").Count);
        True(OpenMeteo.ForecastUrl(52.3759, 9.732).Contains("latitude=52.3759&longitude=9.732"), "URL mit Punkt statt Komma");
    }),
    ("Wetter: Bright Sky lesen, Warnungen, Sensoren, Symbol", () =>
    {
        var current = """
        {"weather":{"timestamp":"2026-12-02T14:30:00+00:00","source_id":1,"cloud_cover":75,"condition":"dry","icon":"partly-cloudy-night",
                    "pressure_msl":1010.1,"relative_humidity":80,"temperature":3.0,"precipitation_10":0,"precipitation_60":0.4,
                    "wind_speed_10":20.0,"wind_direction_10":90,"wind_gust_speed_10":41.0},
         "sources":[{"id":1,"station_name":"Hannover","distance":4000}]}
        """;
        var hourly = """
        {"weather":[
          {"timestamp":"2026-12-02T08:00:00+01:00","temperature":1.0,"icon":"cloudy","condition":"dry","precipitation_probability":null},
          {"timestamp":"2026-12-02T13:00:00+01:00","temperature":5.5,"icon":"rain","condition":"rain","precipitation_probability":70},
          {"timestamp":"2026-12-02T16:00:00+01:00","temperature":3.2,"icon":"cloudy","condition":"dry","precipitation_probability":30},
          {"timestamp":"2026-12-02T17:00:00+01:00","temperature":2.8,"icon":"clear-night","condition":"dry","precipitation_probability":10},
          {"timestamp":"2026-12-03T12:00:00+01:00","temperature":7.0,"icon":"partly-cloudy-day","condition":"dry","precipitation_probability":5},
          {"timestamp":"2026-12-03T23:00:00+01:00","temperature":-1.0,"icon":"snow","condition":"snow","precipitation_probability":60}]}
        """;
        var alerts = """
        {"alerts":[
          {"event_de":"STURMBÖEN","event_en":"GALE-FORCE GUSTS","headline_de":"Amtliche WARNUNG vor STURMBÖEN","headline_en":"Official WARNING of GALE-FORCE GUSTS",
           "severity":"moderate","onset":"2026-12-02T15:00:00+01:00","expires":"2026-12-03T06:00:00+01:00"},
          {"event_de":"FROST","headline_de":"Frost","severity":"minor","expires":"2026-12-01T06:00:00+01:00"},
          {"event_de":"GLÄTTE","headline_de":"Amtliche WARNUNG vor GLÄTTE","severity":"minor","onset":"2026-12-02T20:00:00+01:00","expires":"2026-12-03T10:00:00+01:00"},
          {"event_de":"STURMBÖEN","headline_de":"Amtliche WARNUNG vor STURMBÖEN","severity":"minor","onset":"2026-12-03T00:00:00+01:00","expires":"2026-12-03T08:00:00+01:00"}],
         "location":{"name":"Region Hannover"}}
        """;
        var now = new DateTimeOffset(2026, 12, 2, 15, 50, 0, TimeSpan.FromHours(1));
        var r = BrightSky.Parse(current, hourly, alerts, now);
        Eq("Hannover", r.Station); Eq(3.0, r.Temperature); Eq(0.4, r.Precipitation); Eq(41.0, r.WindGust);
        Eq(WeatherCondition.PartlyCloudy, r.Condition);
        False(r.IsDay, "Nachtsymbol → Nacht");
        True(r.FeelsLike < 0, "Windchill");
        Eq(4, r.Hours.Count);
        Eq(3.2, r.Hours[0].Temperature);
        Eq(5.5, r.Today!.Max); Eq(1.0, r.Today.Min); Eq(70.0, r.Today.PrecipitationProbability);
        Eq(WeatherCondition.Rain, r.Today.Condition);                 // schlimmstes tagsüber
        Eq(WeatherCondition.PartlyCloudy, r.Tomorrow!.Condition);     // Schnee um 23 Uhr zählt nicht für das Tagessymbol
        Eq(3, r.Alerts.Count);                                        // abgelaufene Warnung weg
        Eq(2, r.WorstAlert!.Level);
        Eq(2, r.DistinctAlerts.Count);                                // STURMBÖEN doppelt → einmal (die schwerere)
        var de = CultureInfo.GetCultureInfo("de-DE");
        Eq("STURMBÖEN · GLÄTTE", WeatherText.Get(r, WeatherField.PlaceOrAlert, "", de));
        Eq("Amtliche WARNUNG vor STURMBÖEN +++ Amtliche WARNUNG vor GLÄTTE", WeatherText.Get(r, WeatherField.Alert, "", de));
        Eq("Hannover", WeatherText.Get(r, WeatherField.Place, "", de));
        Eq(WeatherCondition.Thunderstorm, BrightSky.FromIcon("rain", "thunderstorm"));
        Eq(WeatherCondition.Wind, BrightSky.FromIcon("wind", "dry"));
        True(BrightSky.HourlyUrl(52.37, 9.73, now).Contains("date=2026-12-02T00%3A00%3A00%2B01%3A00"), "Datum im URL");

        var ws = new StaticWeatherSource { Current = r, PlaceName = "Hannover" };
        var src = new WeatherSensorSource(ws);
        src.Update();
        Eq(3.0, src.GetValue(WeatherSensorSource.Temperature));
        Eq(2.0, src.GetValue(WeatherSensorSource.AlertLevel));
        Eq(3.2, src.GetValue(WeatherSensorSource.HourTemperature(1)));
        Eq(null, src.GetValue(WeatherSensorSource.HourTemperature(5)));
        ws.Current = BrightSky.Parse(current, null, null, now);
        src.Update();
        Eq(null, src.GetValue(WeatherSensorSource.AlertLevel));       // ohne Warnung kein Wert
        ws.Current = null;
        src.Update();
        Eq(null, src.GetValue(WeatherSensorSource.Temperature));

        // Symbol „weather“ und Text-Baustein
        ws.Current = r;
        var rd = new AppletRenderer(PixelTextRasterizer.Instance, src, new SensorHistory()) { Weather = ws, Culture = de };
        var fb = new Framebuffer();
        rd.Render(new Applet { Widgets = { new IconWidget { W = 8, H = 8, Icon = Icons.WeatherStatus } } }, fb, DateTime.Now);
        var moon = new Framebuffer(); moon.Blit(Icons.Get("cloud-moon"), 0, 0);
        True(fb.Same(moon), "Symbol nachts teils bewölkt");
        Eq("STURMBÖEN · GLÄTTE", rd.WeatherTextOf(new WeatherWidget { Field = WeatherField.PlaceOrAlert }));
        ws.Current = null;
        Eq("Kein Wetter", rd.WeatherTextOf(new WeatherWidget { Field = WeatherField.Condition, Placeholder = "Kein Wetter" }));

        var settings = new AppSettings();
        var list = new List<Applet>();
        Eq(null, DefaultApplets.AddWeatherAppletOnce(list, settings));   // noch kein Dienst eingestellt
        settings.WeatherProvider = WeatherProviderKind.OpenMeteo;
        True(DefaultApplets.AddWeatherAppletOnce(list, settings) is not null, "Wetter-Applet nicht ergänzt");
        list.Clear();
        Eq(null, DefaultApplets.AddWeatherAppletOnce(list, settings));
    }),

    ("Pixelschrift: feine Vergrößerung, gleiche Maße wie blockig", () =>
    {
        foreach (var size in new[] { 2, 3, 4 })
        {
            var fine = PixelTextRasterizer.Instance.Render("23°C 45% Wäg:", new TextStyle { Size = size });
            var block = PixelTextRasterizer.Instance.Render("23°C 45% Wäg:", new TextStyle { Font = TextStyle.BlockFont, Size = size });
            Eq(block.Width, fine.Width); Eq(block.Height, fine.Height);
            True(fine.CountSet() < block.CountSet() * 0.8, $"Größe {size} nicht feiner");
            True(fine.CountSet() > block.CountSet() * 0.2, $"Größe {size} fast leer");
        }
        // Größe 1 bleibt unverändert
        True(PixelTextRasterizer.Instance.Render("Abc", new TextStyle()).Same(PixelFont.Default.Render("Abc")), "Größe 1 verändert");
        // „1“ fein: senkrechter Strich durchgehend (keine Lücken zwischen den Rasterpunkten)
        var one = PixelFont.Default.RenderFine("1", 3);
        int col = Enumerable.Range(0, one.Width).OrderByDescending(x => Enumerable.Range(0, one.Height).Count(y => one[x, y])).First();
        int run = 0, best = 0;
        for (int y = 0; y < one.Height; y++) { run = one[col, y] ? run + 1 : 0; best = Math.Max(best, run); }
        True(best >= 6 * 3 - 1, "Strich der 1 unterbrochen");
    }),

    ("Update-Prüfung: Versionen lesen und vergleichen", () =>
    {
        Eq(new Version(1, 2, 3), UpdateChecker.ParseVersion("v1.2.3"));
        Eq(new Version(1, 2, 0), UpdateChecker.ParseVersion("1.2"));
        Eq(new Version(2, 0, 0), UpdateChecker.ParseVersion("Version 2"));
        Eq(new Version(1, 4, 0), UpdateChecker.ParseVersion("v1.4.0-beta.2"));
        Eq(null, UpdateChecker.ParseVersion("latest"));
        True(UpdateChecker.IsNewer(new Version(1, 0, 1), new Version(1, 0, 0, 0)), "1.0.1 > 1.0.0.0");
        False(UpdateChecker.IsNewer(new Version(1, 0, 0), new Version(1, 0, 0, 5)), "Revision zählt nicht");
        False(UpdateChecker.IsNewer(new Version(0, 9, 9), new Version(1, 0, 0)), "älter");
        var json = """
        {"tag_name":"v1.3.0","name":"Z10 Applet Engine 1.3.0","html_url":"https://github.com/limetto/z10-applet-engine/releases/tag/v1.3.0",
         "draft":false,"prerelease":false,"published_at":"2026-12-01T10:00:00Z",
         "assets":[{"name":"checksums.txt","browser_download_url":"https://x/c"},
                   {"name":"Z10AppletEngine-1.3.0-win-x64.zip","browser_download_url":"https://x/z.zip"}]}
        """;
        var r = UpdateChecker.Parse(json)!;
        Eq(new Version(1, 3, 0), r.Version);
        Eq("https://x/z.zip", r.DownloadUrl);
        True(r.PageUrl.EndsWith("/v1.3.0"), "Seite");
        Eq(null, UpdateChecker.Parse(json.Replace("\"prerelease\":false", "\"prerelease\":true")));
    }),

    ("Herunterfahren/Energiesparen: Display zurückgeben und wieder übernehmen", () =>
    {
        var dev = new FakeDevice();
        var e = new AppletEngine(StaticSensorSource.Demo(), PixelTextRasterizer.Instance, () => dev, () => false,
                                 new AppSettings { BootAnimation = false }) { ConnectGrace = TimeSpan.Zero };
        e.SetApplets(DefaultApplets.Create().Take(1).ToList());
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 5; i++) e.Tick(t.AddSeconds(i));
        True(dev.Reports.Any(r => r[1] == 0x21 && r[2] != 0xFE), "keine Bilder gesendet");
        dev.Reports.Clear();
        e.Halt(true);
        True(dev.Reports.Any(r => r[1] == 0x21 && r[2] == 0xFE), "Display nicht freigegeben");
        True(e.Halted, "Halted");
        dev.Reports.Clear();
        for (int i = 5; i < 10; i++) e.Tick(t.AddSeconds(i));
        False(dev.Reports.Any(r => r[1] == 0x21 || r[1] == 0x20), "trotz Halt gesendet");
        e.Halt(false);
        for (int i = 10; i < 13; i++) e.Tick(t.AddSeconds(i));
        True(dev.Reports.Any(r => r[1] == 0x21 && r[2] != 0xFE), "nach dem Aufwachen keine Bilder");
    }),

    ("Medien: Position hochzählen, Texte, App-Namen", () =>
    {
        var t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var m = new MediaInfo("Song", "Band", "Album", "Spotify", MediaStatus.Playing, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(225), t0);
        Eq(TimeSpan.FromSeconds(70), m.PositionAt(t0.AddSeconds(10)));
        Eq(TimeSpan.FromSeconds(225), m.PositionAt(t0.AddMinutes(30)));            // nicht über die Dauer hinaus
        Eq(TimeSpan.FromSeconds(60), (m with { Status = MediaStatus.Paused }).PositionAt(t0.AddSeconds(10)));
        Eq("Band – Song", MediaText.Get(m, MediaField.ArtistTitle, t0));
        Eq("Song", MediaText.Get(m with { Artist = "" }, MediaField.ArtistTitle, t0));
        Eq("1:10 / 3:45", MediaText.Get(m, MediaField.Time, t0.AddSeconds(10)));
        Eq("-2:35", MediaText.Get(m, MediaField.Remaining, t0.AddSeconds(10)));
        Eq("1:02:03", MediaText.FormatTime(new TimeSpan(1, 2, 3)));
        Eq("", MediaText.Get(null, MediaField.Title, t0));
        Eq("Spotify", MediaText.FriendlyApp("Spotify.exe"));
        Eq("Edge", MediaText.FriendlyApp("MSEdge"));
        Eq("", MediaText.FriendlyApp("308046B0AF4A39CB"));                     // Firefox-Hash ausblenden
        Eq("Media Player", MediaText.FriendlyApp("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic"));
        var src = new MediaSensorSource(new StaticMediaProvider { Current = m }) { UtcNow = () => t0.AddSeconds(52.5) };
        src.Update();
        Eq(50.0, src.GetValue(MediaSensorSource.ProgressId));
        Eq(1.0, src.GetValue(MediaSensorSource.PlayingId));
        Eq(112.5, src.GetValue(MediaSensorSource.RemainingId));
    }),
    ("Medien-Baustein: Lauftext, Platzhalter, Statussymbol", () =>
    {
        var t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var media = new StaticMediaProvider();
        var r = new AppletRenderer(PixelTextRasterizer.Instance, StaticSensorSource.Demo(), new SensorHistory()) { Media = media };
        var w = new MediaWidget { X = 0, Y = 0, W = 40, H = 7, Field = MediaField.Title, Placeholder = "nix" };
        var a = new Applet { Widgets = { w } };
        MonoBitmap Frame(DateTime t) { var fb = new Framebuffer(); r.Render(a, fb, t); return fb; }

        var ph = new Framebuffer(); ph.Blit(PixelTextRasterizer.Instance.Render("nix", new TextStyle()), 0, 0);
        True(Frame(t0).Same(ph), "Platzhalter fehlt");
        False(r.NeedsFastRefresh(a, t0), "Platzhalter braucht keinen Lauftext");

        media.Current = new MediaInfo("Ein sehr langer Titel der nicht passt", "", "", "App", MediaStatus.Playing, null, null, t0);
        True(r.NeedsFastRefresh(a, t0), "langer Titel sollte laufen");
        var f1 = Frame(t0);
        True(Frame(t0.AddSeconds(1)).Same(f1), "in der Pause am Anfang steht der Text");
        False(Frame(t0.AddSeconds(3)).Same(f1), "Text läuft nicht");
        // Editor schickt jede Sekunde eine Kopie: Lauftext darf dadurch nicht neu starten
        a.Id = "fest";
        MonoBitmap FrameOfCopy(DateTime t) { var fb = new Framebuffer(); var copy = new Applet { Id = a.Id, Widgets = { w.Clone() } }; r.Render(copy, fb, t); return fb; }
        var c0 = FrameOfCopy(t0.AddSeconds(10));
        False(FrameOfCopy(t0.AddSeconds(13)).Same(c0), "Lauftext startet bei Kopien neu");
        for (int x = 40; x < 160; x++) for (int y = 0; y < 32; y++) if (Frame(t0.AddSeconds(3))[x, y]) throw new Exception("Lauftext ragt über den Rahmen");

        var icon = new Applet { Widgets = { new IconWidget { W = 8, H = 8, Icon = Icons.MediaStatus } } };
        var fbIcon = new Framebuffer(); r.Render(icon, fbIcon, t0);
        var play = new Framebuffer(); play.Blit(Icons.Get("play"), 0, 0);
        True(fbIcon.Same(play), "Statussymbol nicht Play");
        media.Current = media.Current with { Status = MediaStatus.Paused };
        fbIcon = new Framebuffer(); r.Render(icon, fbIcon, t0);
        var pause = new Framebuffer(); pause.Blit(Icons.Get("pause"), 0, 0);
        True(fbIcon.Same(pause), "Statussymbol nicht Pause");

        True(PixelFont.Default.Render("é–").Same(PixelFont.Default.Render("e-")), "Ersatzzeichen fehlen");

        var json = JsonSerializer.Serialize<Widget>(new MediaWidget { Field = MediaField.Remaining, ScrollSpeed = 33 }, JsonDefaults.Options);
        var back = (MediaWidget)JsonSerializer.Deserialize<Widget>(json, JsonDefaults.Options)!;
        Eq(MediaField.Remaining, back.Field);
        Eq(33, back.ScrollSpeed);
    }),
    ("Wiedergabe-Applet: nur bei Wiedergabe, einmalig ergänzt", () =>
    {
        var dev = new FakeDevice();
        var media = new StaticMediaProvider();
        var e = new AppletEngine(StaticSensorSource.Demo(), PixelTextRasterizer.Instance, () => dev, () => false, new AppSettings()) { ConnectGrace = TimeSpan.Zero };
        e.Renderer.Media = media;
        var apps = DefaultApplets.Create().Where(a => a.Enabled).ToList();
        foreach (var a in apps) a.DurationSeconds = 5;
        e.SetApplets(apps);
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var seen = new List<string?>();
        for (int i = 0; i < 12; i++) { e.Tick(t.AddSeconds(i * 5.5)); seen.Add(e.Current?.Name); }
        False(seen.Contains("Wiedergabe"), "Wiedergabe-Applet ohne Wiedergabe gezeigt");
        media.Current = new MediaInfo("Song", "Band", "", "App", MediaStatus.Playing, TimeSpan.Zero, TimeSpan.FromMinutes(3), t);
        seen.Clear();
        for (int i = 12; i < 24; i++) { e.Tick(t.AddSeconds(i * 5.5)); seen.Add(e.Current?.Name); }
        True(seen.Contains("Wiedergabe"), "Wiedergabe-Applet bei Wiedergabe nicht gezeigt");

        var settings = new AppSettings();
        var list = DefaultApplets.Create().Where(a => a.Widgets.All(w => w is not MediaWidget)).ToList();
        var added = DefaultApplets.AddMediaAppletOnce(list, settings);
        True(added is not null && list.Contains(added), "nicht ergänzt");
        list.Remove(added!);
        Eq(null, DefaultApplets.AddMediaAppletOnce(list, settings));            // gelöscht bleibt gelöscht
        var fresh = new AppSettings();
        Eq(null, DefaultApplets.AddMediaAppletOnce(DefaultApplets.Create(), fresh));
        True(fresh.MediaAppletAdded, "Merker fehlt");
    }),

    ("Formeln: Rechnen, Funktionen, fehlende Sensoren", () =>
    {
        double? L(string id) => id switch { "a" => 10, "b" => 4, "auto:cpu/Load/*" => 50, _ => null };
        Eq(14.0, Formula.Parse("[a] + [b]").Evaluate(L));
        Eq(18.0, Formula.Parse("([a] - 1) * 2").Evaluate(L));
        Eq(1024.0, Formula.Parse("2^10").Evaluate(L));
        Eq(-6.0, Formula.Parse("-[a] + [b]").Evaluate(L));
        Eq(50.0, Formula.Parse("max([a], [auto:cpu/Load/*], [fehlt])").Evaluate(L));
        Eq(7.0, Formula.Parse("avg([a], [b], [fehlt])").Evaluate(L));
        Eq(null, Formula.Parse("[a] + [fehlt]").Evaluate(L));
        Eq(null, Formula.Parse("[a] / 0").Evaluate(L));
        Eq(3.3, Formula.Parse("round(3.333, 1)").Evaluate(L));
        Eq(5.0, Formula.Parse("clamp([a], 0, 5)").Evaluate(L));
        Seq2(new[] { "a", "b" }, Formula.Parse("[a]*[b]+[a]").SensorRefs);
        foreach (var bad in new[] { "", "[a] +", "foo([a])", "([a]", "[a", "round(1,2,3)", "1,5 + 2" })
            True(!Formula.TryParse(bad, out _, out var err) && err is not null, $"Fehler nicht erkannt: {bad}");
    }),
    ("Sensor-Hub: Quellen zusammenführen und eigene Sensoren berechnen", () =>
    {
        var cpu = new StaticSensorSource(new[] { new SensorInfo("/c/t", "CPU", "cpu", "CPU Package", "Temperature", "°C", 60) });
        var gpu = new StaticSensorSource(new[] { new SensorInfo("/g/t", "GPU", "gpu", "GPU Core", "Temperature", "°C", 70) });
        var hub = new SensorHub(cpu, gpu);
        hub.SetCustomSensors(new[]
        {
            new CustomSensor { Key = "hot", Name = "Heißester Chip", Formula = "max([auto:cpu/Temperature/*], [/g/t])", Unit = "°C" },
            new CustomSensor { Key = "diff", Formula = "[custom:hot] - [/c/t]" },
            new CustomSensor { Key = "kaputt", Formula = "[a] +" },
        });
        hub.Update();
        Eq(70.0, hub.GetValue("custom:hot"));
        Eq(10.0, hub.GetValue("custom:diff"));
        Eq(null, hub.GetValue("custom:kaputt"));
        True(hub.CustomErrors.ContainsKey("kaputt"), "Formelfehler fehlt");
        Eq(60.0, hub.GetValue(DefaultApplets.CpuTemp));
        True(hub.Sensors.Any(s => s.Id == "custom:hot" && s.HardwareKind == "custom"), "eigener Sensor nicht gelistet");
    }),
    ("Glättung: Mittelwert und Median", () =>
    {
        var h = new SensorHistory();
        foreach (var v in new double?[] { 10, 10, 100, 10, 10 }) h.Record("/s", v);
        Eq(28.0, h.Smoothed("/s", SmoothingMode.Average, 5));
        Eq(10.0, h.Smoothed("/s", SmoothingMode.Median, 5));
        Eq(10.0, h.Smoothed("/s", SmoothingMode.Average, 2));
        var src = new StaticSensorSource(new[] { new SensorInfo("/s", "x", "cpu", "S", "Load", "%", 10) });
        var r = new AppletRenderer(PixelTextRasterizer.Instance, src, h);
        Eq(28.0, r.ValueOf(new SensorWidget { Sensor = "/s", Smoothing = SmoothingMode.Average, SmoothingSeconds = 5 }));
        Eq(10.0, r.ValueOf(new SensorWidget { Sensor = "/s" }));
        Eq(10.0, r.ValueOf(new SensorWidget { Sensor = "/neu", Smoothing = SmoothingMode.Average }) ?? 10.0);
    }),
    ("RTSS: Shared Memory auslesen", () =>
    {
        const int entrySize = 0x1000, arrOffset = 0x100;
        var mem = new byte[arrOffset + 3 * entrySize];
        void U(int o, uint v) => System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(mem.AsSpan(o, 4), v);
        U(0, RtssReader.Signature); U(4, 0x00020013); U(8, entrySize); U(12, arrOffset); U(16, 3);
        void Entry(int i, uint pid, string name, uint t0, uint t1, uint frames, uint ftUs)
        {
            int e = arrOffset + i * entrySize;
            U(e, pid);
            System.Text.Encoding.ASCII.GetBytes(name).CopyTo(mem, e + 4);
            U(e + 268, t0); U(e + 272, t1); U(e + 276, frames); U(e + 280, ftUs);
        }
        Entry(0, 100, @"C:\Games\alt.exe", 1000, 2000, 60, 16000);     // veraltet
        Entry(1, 200, @"C:\Games\Cyberpunk2077.exe", 9000, 9500, 72, 6900);
        Entry(2, 0, "leer", 0, 0, 0, 0);
        var r = RtssReader.Parse(mem, 10_000);
        True(r is not null, "nichts gefunden");
        Eq("Cyberpunk2077", r!.App);
        Eq(144.0, r.Fps);
        Eq(6.9, r.FrametimeMs);
        Eq(null, RtssReader.Parse(mem, 20_000));                          // alles veraltet
        mem[0] = 0; Eq(null, RtssReader.Parse(mem, 10_000));              // falsche Signatur
    }),
    ("Doppelte Sensor-Ids werden eindeutig (NVIDIA load/3)", () =>
    {
        var src = new StaticSensorSource(new[]
        {
            new SensorInfo("/gpu-nvidia/0/load/3", "RTX", "gpu", "GPU Bus", "Load", "%", 5),
            new SensorInfo("/gpu-nvidia/0/load/3", "RTX", "gpu", "GPU Memory", "Load", "%", 40),
            new SensorInfo("/gpu-nvidia/0/load/0", "RTX", "gpu", "GPU Core", "Load", "%", 90),
        });
        Eq(5.0, src.GetValue("/gpu-nvidia/0/load/3#gpu-bus"));
        Eq(40.0, src.GetValue("/gpu-nvidia/0/load/3#gpu-memory"));
        Eq(5.0, src.GetValue("/gpu-nvidia/0/load/3"));          // alte Id: erster Sensor, wie bisher
        Eq(90.0, src.GetValue("/gpu-nvidia/0/load/0"));
        Eq(3, src.Sensors.Select(x => x.Id).Distinct().Count());
        var hub = new SensorHub(src);
        hub.SetCustomSensors(new[] { new CustomSensor { Key = "m", Formula = "[/gpu-nvidia/0/load/3#gpu-memory] * 2" } });
        hub.Update();
        Eq(80.0, hub.GetValue("custom:m"));
        Eq(40.0, hub.GetValue("auto:gpu/Load/GPU Memory"));
    }),
    ("Verlauf mit Rahmen: Minimum liegt auf der Rahmenlinie", () =>
    {
        var h = new SensorHistory();
        for (int i = 0; i < 10; i++) h.Record("/s", i == 9 ? 100 : 0);
        var r = new AppletRenderer(PixelTextRasterizer.Instance, StaticSensorSource.Demo(), h);
        foreach (var filled in new[] { true, false })
        {
            var a = new Applet { Widgets = { new GraphWidget { X = 0, Y = 0, W = 20, H = 10, Sensor = "/s", Min = 0, Max = 100, Seconds = 10, Filled = filled, Border = true } } };
            var fb = new Framebuffer();
            r.Render(a, fb, DateTime.Now);
            // Zeile direkt über dem unteren Rahmen (y = 8) bleibt bei Wert 0 leer
            True(!fb[5, 8], $"Linie über dem Rahmen (gefüllt={filled})");
            True(fb[5, 9], "Rahmen unten fehlt");
            True(fb[18, 1], $"Spitze fehlt (gefüllt={filled})");
        }
    }),
    ("Afterburner: Shared Memory auslesen", () =>
    {
        const int header = 32, entry = 1324;
        var mem = new byte[header + 3 * entry];
        void U(int o, uint v) => System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(mem.AsSpan(o, 4), v);
        void F(int o, float v) => System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(mem.AsSpan(o, 4), v);
        void S(int o, string v) => System.Text.Encoding.Latin1.GetBytes(v).CopyTo(mem, o);
        U(0, MahmReader.Signature); U(4, 0x00020000); U(8, header); U(12, 3); U(16, entry);
        void E(int i, string name, string units, string loc, float val, uint gpu)
        {
            int e = header + i * entry;
            S(e, name); S(e + 260, units); S(e + 520, loc); F(e + 1300, val); U(e + 1316, gpu);
        }
        E(0, "GPU temperature", "°C", "GPU-Temperatur", 61.5f, 0);
        E(1, "Framerate", "FPS", "Framerate", float.MaxValue, uint.MaxValue);   // kein RTSS → ungültig
        E(2, "CPU usage", "%", "", 23f, uint.MaxValue);
        var list = MahmReader.Parse(mem)!;
        Eq(3, list.Count);
        Eq("/afterburner/gpu0/gpu-temperature", list[0].Id);
        Eq("GPU-Temperatur", list[0].Name);
        Eq("Temperature", list[0].Type);
        Eq(61.5, list[0].Value);
        Eq(null, list[1].Value);
        Eq("Framerate", list[1].Type);
        Eq("CPU usage", list[2].Name);
        mem[0] = 0; Eq(null, MahmReader.Parse(mem));
    }),
    ("Format für Stummschaltung", () =>
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        Eq("STUMM", ValueFormatter.Format("{value:STUMM;;laut}", 1, de));
        Eq("laut", ValueFormatter.Format("{value:STUMM;;laut}", 0, de));
    }),
    ("Engine sendet regelmäßig und nach InvalidateDisplay alle Seiten neu", () =>
    {
        var dev = new FakeDevice();
        var e = new AppletEngine(StaticSensorSource.Demo(), PixelTextRasterizer.Instance, () => dev, () => false, new AppSettings()) { ConnectGrace = TimeSpan.Zero };
        e.SetApplets(new[] { new Applet { Name = "Statisch", DurationSeconds = 0, Widgets = { new TextWidget { Text = "FEST", W = 60 } } } });
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        e.Tick(t);
        Seq(new[] { 0, 1, 2, 3, 0, 1, 2, 3 }, dev.Pages);    // erstes Bild: schnell + nochmal normal
        dev.Pages.Clear(); e.Tick(t.AddSeconds(1.1));
        Seq(new[] { 3 }, dev.Pages);                    // unverändert → nur Abschlussseite
        dev.Pages.Clear(); e.Tick(t.AddSeconds(6));
        Seq(new[] { 0, 1, 2, 3 }, dev.Pages);           // regelmäßige Vollauffrischung
        dev.Pages.Clear(); dev.Reports.Clear();
        e.InvalidateDisplay(); e.Tick(t.AddSeconds(6.2));
        Seq(new[] { 0, 1, 2, 3 }, dev.Pages);           // nach Aufwachen sofort komplett
        True(dev.Reports.Any(r => r[1] == 0x20), "Helligkeit nicht neu gesetzt");
    }),
    ("Überlagerung: Schrift auf vollem Balken bleibt sichtbar", () =>
    {
        var src = new StaticSensorSource(new[] { new SensorInfo("/l", "x", "cpu", "L", "Load", "%", 100) });
        var r = new AppletRenderer(PixelTextRasterizer.Instance, src, new SensorHistory());
        Framebuffer Draw(BlendMode mode)
        {
            var a = new Applet { Widgets =
            {
                new BarWidget { X = 0, Y = 0, W = 40, H = 9, Sensor = "/l", Border = false },
                new TextWidget { X = 1, Y = 1, W = 38, H = 7, Text = "I", Blend = mode },
            } };
            var fb = new Framebuffer();
            r.Render(a, fb, DateTime.Now);
            return fb;
        }
        // "I" (beschnitten auf 3 Spalten): mittlere Spalte x = 1 + 1 ist in Zeile 1..7 gesetzt
        True(Draw(BlendMode.Normal)[2, 4], "Normal: Balken voll");
        True(!Draw(BlendMode.Invert)[2, 4], "Invertieren: Buchstabe muss ausgespart sein");
        True(Draw(BlendMode.Invert)[20, 4], "Invertieren: Balken daneben bleibt");
        True(!Draw(BlendMode.Erase)[2, 4], "Ausstanzen: Buchstabe gelöscht");
        // Invertieren über leerem Grund zeichnet die Schrift normal
        var empty = new Framebuffer();
        var layer = new Framebuffer();
        layer.Blit(PixelFont.Default.Render("I"), 0, 0);
        empty.Combine(layer, BlendMode.Invert);
        True(empty.CountSet() > 0, "Invertieren auf leerem Grund");
    }),
    ("Startanimation: läuft einmal nach dem Verbinden, danach Applets", () =>
    {
        var frames = BootAnimation.Frames();
        True(frames.Count is > 30 and < 80, "unerwartete Länge");
        True(frames[^1].CountSet() > 200, "Logo zu leer");
        True(frames[0].CountSet() < frames[^1].CountSet(), "Animation baut nicht auf");

        var dev = new FakeDevice();
        var e = new AppletEngine(StaticSensorSource.Demo(), PixelTextRasterizer.Instance, () => dev, () => false, new AppSettings()) { ConnectGrace = TimeSpan.Zero };
        e.SetApplets(DefaultApplets.Create());
        var shown = new List<string>();
        e.FrameRendered += (_, a) => shown.Add(a.Name);
        typeof(AppletEngine).GetField("_bootPending", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(e, true);
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int ms = 0; ms <= frames.Count * BootAnimation.FrameMs + 200; ms += 50) e.Tick(t.AddMilliseconds(ms));
        True(shown.Count(n => n == "Startanimation") >= frames.Count - 2, "Animation unvollständig");
        Eq("CPU", shown[^1]);
        True(shown.IndexOf("CPU") > shown.LastIndexOf("Startanimation"), "Applet vor Ende der Animation");

        // Langsamer erster Takt (z. B. Treiberstart): Animation darf trotzdem nicht übersprungen werden
        var dev2 = new FakeDevice();
        var e2 = new AppletEngine(new SlowSource(), PixelTextRasterizer.Instance, () => dev2, () => false, new AppSettings()) { ConnectGrace = TimeSpan.Zero };
        e2.SetApplets(DefaultApplets.Create());
        var shown2 = new List<string>();
        e2.FrameRendered += (_, a) => shown2.Add(a.Name);
        typeof(AppletEngine).GetField("_bootPending", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(e2, true);
        e2.Tick(t);
        e2.Tick(t.AddMilliseconds(100));
        Eq("Startanimation", shown2[^1]);
    }),
    ("Freigeben leert vorher den Speicher der Tastatur", () =>
    {
        var dev = new FakeDevice();
        var d = new Z10Display(dev);
        var fb = new Framebuffer(); fb.FillRect(0, 0, 160, 32);
        d.Show(fb);
        dev.Reports.Clear();
        d.Release();
        var pages = dev.Reports.Where(r => r[1] == 0x21 && r[2] < 4).ToList();
        Eq(4, pages.Count);
        True(pages.All(r => r.Skip(8).Take(160).All(b => b == 0)), "nicht leer");
        Eq(0xFE, dev.Reports.Last()[2]);
    }),
    ("Symbole: Bibliothek vollständig, Hex-Zeilen in 8 und 16 px", () =>
    {
        foreach (var (cat, names) in Icons.Categories)
            foreach (var n in names)
            {
                True(Icons.IsBuiltIn(n), $"{cat}: {n} fehlt");
                var b = Icons.Get(n);
                True((b.Width == 8 && b.Height == 8) || (b.Width == 16 && b.Height == 16), $"{n}: {b.Width}x{b.Height}");
                True(b.CountSet() > 4, $"{n} ist leer");
            }
        True(Icons.Categories.Sum(c => c.Names.Length) >= 50, "zu wenige Symbole");
        // animierte Wettersymbole: verschiedene Bilder über die Zeit, 8 bzw. 16 px, Renderer zeichnet schneller
        foreach (var k in WeatherIcons.Kinds)
            foreach (var (suffix, size) in new[] { (WeatherIcons.Suffix8, 8), (WeatherIcons.Suffix16, 16) })
            {
                var frames = Enumerable.Range(0, 30).Select(i => Icons.Get(k + suffix, null, i * 100)).ToList();
                Eq(size, frames[0].Width);
                True(frames.Skip(1).Any(f => !f.Same(frames[0])), $"{k}{suffix} bewegt sich nicht");
            }
        // nichts am Rand abgeschnitten: in jedem Bild liegt jeder gesetzte Randpixel nicht auf einer waagrechten
        // bzw. senkrechten Linie, die über den Rand hinausläuft (Prüfung: die Wolke berührt den Rand nicht flächig)
        for (int f = 0; f < 20; f++)
        {
            var c16 = Icons.Get("cloud" + WeatherIcons.Suffix16, null, f * 100);
            int rightCol = Enumerable.Range(0, 16).Count(y => c16[15, y]);
            int leftCol = Enumerable.Range(0, 16).Count(y => c16[0, y]);
            True(rightCol <= 3 && leftCol <= 3, $"cloud-anim-16 am Rand abgeschnitten (Bild {f})");
        }
        var animRenderer = new AppletRenderer(PixelTextRasterizer.Instance, StaticSensorSource.Demo(), new SensorHistory());
        True(animRenderer.IsAnimated(new Applet { Widgets = { new IconWidget { Icon = WeatherIcons.Status16, W = 16, H = 16 } } }), "nicht als animiert erkannt");
        False(animRenderer.IsAnimated(new Applet { Widgets = { new IconWidget { Icon = "sun" } } }), "statisches Symbol als animiert erkannt");
        var heart = Icons.Get("18 3C 7E FF FF 7E 3C 18");
        Eq(8, heart.Width); True(heart[3, 0] && heart[4, 0] && !heart[2, 0], "Hex 8 px falsch");
        var wide = Icons.Get("8001 FFFF");
        Eq(16, wide.Width); True(wide[0, 0] && wide[15, 0] && !wide[1, 0] && wide[7, 1], "Hex 16 px falsch");
        Eq(Icons.Get("cpu").CountSet(), Icons.Parse("cpu").CountSet());
        True(Icons.Get("img:fehlt").Width == 8, "Ersatzsymbol fehlt");
    }),
    ("Importierte Grafiken: speichern, laden, Animation nach Zeit", () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "z10img-" + Guid.NewGuid().ToString("N"));
        var lib = new ImageLibrary(dir);
        MonoBitmap Dot(int x) { var b = new MonoBitmap(12, 5); b[x, 2] = true; return b; }
        lib.Save(ImageAsset.FromBitmaps("Mein Bild!", new[] { (Dot(0), 100), (Dot(5), 200), (Dot(11), 100) }));
        var loaded = new ImageLibrary(dir).Get("Mein-Bild")!;
        if (loaded is null) throw new Exception("nicht gespeichert");
        Eq(12, loaded.Width); Eq(3, loaded.Frames.Count); True(loaded.IsAnimated, "nicht animiert");
        True(loaded.FrameAt(50)[0, 2], "Bild 1");
        True(loaded.FrameAt(150)[5, 2], "Bild 2");
        True(loaded.FrameAt(350)[11, 2], "Bild 3");
        True(loaded.FrameAt(450)[0, 2], "Schleife");

        var r = new AppletRenderer(PixelTextRasterizer.Instance, StaticSensorSource.Demo(), new SensorHistory()) { Images = lib };
        var a = new Applet { Widgets = { new IconWidget { X = 10, Y = 0, W = 12, H = 5, Icon = "img:Mein-Bild" } } };
        True(r.IsAnimated(a), "Animation nicht erkannt");
        var t0 = DateTimeOffset.FromUnixTimeMilliseconds(400_000 + 150).LocalDateTime;   // 400000 ist Vielfaches von 400 ms
        var fb = new Framebuffer(); r.Render(a, fb, t0);
        True(fb[15, 2] && !fb[10, 2], "falsches Animationsbild");
        lib.Delete("Mein-Bild");
        Eq(null, new ImageLibrary(dir).Get("Mein-Bild"));
        Directory.Delete(dir, true);
    }),
    ("E-Tasten: Reports auswerten und Aktionen ausführen", () =>
    {
        byte[] R(params int[] b) => b.Select(x => (byte)x).ToArray();
        var e6 = Z10Keys.Parse(R(0x09, 0xE2, 0x0F, 0x05, 0x03, 0x01, 0, 0, 0));
        Eq(Z10Keys.E6, e6?.Code); Eq(true, e6?.Pressed); Eq("E6", e6?.Name);
        var e7up = Z10Keys.Parse(R(0x09, 0xE2, 0x0F, 0x07, 0x03, 0x00, 0, 0, 0));
        Eq(Z10Keys.E7, e7up?.Code); Eq(false, e7up?.Pressed);
        Eq(null, Z10Keys.Parse(R(0x09, 0x00, 0x00, 0x21, 0, 0, 0, 0, 0)));   // Quittung für Display-Seiten
        // Normale Tasten mit derselben Spalte (Pfeil rechts 0C/05, Taste 7 05/07) sind keine E-Tasten
        var right = Z10Keys.Parse(R(0x09, 0xE2, 0x0C, 0x05, 0x03, 0x01, 0, 0, 0));
        Eq((byte)101, right?.Code); Eq(false, right?.IsEKey);
        var seven = Z10Keys.Parse(R(0x09, 0xE2, 0x05, 0x07, 0x03, 0x01, 0, 0, 0));
        Eq(false, seven?.IsEKey);
        Eq("E1", Z10Keys.KeyName(73));
        Eq(null, Z10Keys.Parse(R(0x01, 0, 0, 0, 0, 0, 0, 0)));

        var dev = new FakeDevice();
        var settings = new AppSettings();
        var e = new AppletEngine(StaticSensorSource.Demo(), PixelTextRasterizer.Instance, () => dev, () => false, settings) { ConnectGrace = TimeSpan.Zero };
        e.SetApplets(DefaultApplets.Create());
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        e.Tick(t);
        Eq("CPU", e.Current?.Name);
        e.HandleKey(e7up!.Value with { Pressed = true }); e.Tick(t.AddSeconds(0.2));
        Eq("GPU", e.Current?.Name);
        e.HandleKey(e7up!.Value); e.Tick(t.AddSeconds(0.4));                // Loslassen: nichts
        Eq("GPU", e.Current?.Name);
        e.HandleKey(e6!.Value); e.Tick(t.AddSeconds(0.6));
        Eq("CPU", e.Current?.Name);
        Eq("E6", e.LastKey);
        var before = e.Current?.Name;
        e.HandleKey(Z10Keys.Parse(R(0x09, 0xE2, 0x0C, 0x05, 0x03, 0x01, 0, 0, 0))!.Value);   // Pfeil rechts
        Eq(before, e.Current?.Name);
        Eq("E6", e.LastKey);
        settings.E6Action = KeyAction.TogglePause;
        e.HandleKey(e6!.Value);
        True(e.Paused, "Pause nicht umgeschaltet");
        settings.KeysEnabled = false;
        e.HandleKey(e6!.Value);
        True(e.Paused, "Tasten trotz Abschaltung ausgewertet");
    }),

    ("Engine wartet nach dem Verbinden kurz, bevor sie sendet", () =>
    {
        var dev = new FakeDevice();
        var e = new AppletEngine(StaticSensorSource.Demo(), PixelTextRasterizer.Instance, () => dev, () => false,
            new AppSettings { BootAnimation = false });
        e.SetApplets(new[] { new Applet { Name = "A", Widgets = { new TextWidget { Text = "x", W = 20, H = 7 } } } });
        var t0 = DateTime.UtcNow;
        e.Tick(t0);
        e.Tick(t0.AddMilliseconds(200));
        Eq(0, dev.Reports.Count);
        e.Tick(t0.AddMilliseconds(600));
        True(dev.Pages.Count >= 4, "nach der Wartezeit nichts gesendet");
    }),

    ("Bildschirmschoner: alle Arten zeichnen etwas und bleiben im Bild", () =>
    {
        foreach (var kind in Enum.GetValues<ScreensaverKind>())
        {
            var saver = Screensavers.Create(kind, seed: 1);
            int lit = 0;
            for (int i = 0; i < 60; i++)
            {
                var fb = new Framebuffer();
                saver.Render(fb, i * 0.05, 0.05);
                for (int y = 0; y < fb.Height; y++) for (int x = 0; x < fb.Width; x++) if (fb[x, y]) lit++;
            }
            True(lit > 60 * 20, $"{kind}: zu wenig gezeichnet ({lit})");
        }
    }),

    ("Bildschirmschoner: startet nach Leerlauf, Taste weckt nur auf", () =>
    {
        var idle = TimeSpan.Zero;
        var frames = new List<Applet>();
        var e = new AppletEngine(StaticSensorSource.Demo(), PixelTextRasterizer.Instance, () => null, () => false,
            new AppSettings { BootAnimation = false, ScreensaverEnabled = true, ScreensaverMinutes = 2 })
        { ConnectGrace = TimeSpan.Zero, IdleTime = () => idle };
        var a1 = new Applet { Name = "A", Order = 0, Widgets = { new TextWidget { Text = "A", W = 20, H = 7 } } };
        var a2 = new Applet { Name = "B", Order = 1, Widgets = { new TextWidget { Text = "B", W = 20, H = 7 } } };
        e.SetApplets(new[] { a1, a2 });
        e.FrameRendered += (_, a) => frames.Add(a);
        var t = DateTime.UtcNow;
        e.Tick(t);
        True(!e.ScreensaverActive, "zu früh aktiv");
        idle = TimeSpan.FromMinutes(1);
        e.Tick(t.AddSeconds(1));
        True(!e.ScreensaverActive, "nach 1 min schon aktiv");
        // E-Tasten-Aktivität liegt 0 s zurück → interner Zähler muss ebenfalls ablaufen: Zeit des Ticks vorspulen
        idle = TimeSpan.FromMinutes(3);
        e.Tick(DateTime.UtcNow.AddMinutes(3));
        True(e.ScreensaverActive, "nach 3 min nicht aktiv");
        Eq("Bildschirmschoner", frames[^1].Name);
        var current = e.Current?.Name;
        e.HandleKey(Z10Keys.Parse(new byte[] { 0x09, 0xE2, 0x0F, 0x07, 0x03, 0x01, 0, 0, 0 })!.Value);   // E7
        Eq(current, e.Current?.Name);                       // erster Druck schaltet nicht weiter
        idle = TimeSpan.Zero;
        e.Tick(DateTime.UtcNow.AddSeconds(1));
        True(!e.ScreensaverActive, "nach Taste noch aktiv");

        e.PreviewScreensaver(TimeSpan.FromSeconds(5));
        e.Tick(DateTime.UtcNow);
        True(e.ScreensaverActive, "Vorschau startet nicht");
    }),

    ("Abfrageintervall: Verlauf und Glättung rechnen in Sekunden", () =>
    {
        var h = new SensorHistory { IntervalMs = 250 };
        Eq(4, h.SamplesFor(1));
        Eq(240, h.SamplesFor(60));
        Eq(2400, h.Capacity);                                  // weiterhin 10 Minuten
        for (int i = 0; i < 8; i++) h.Record("/s", i < 4 ? 0 : 100);
        Eq(100.0, h.Smoothed("/s", SmoothingMode.Average, 1));  // letzte Sekunde = letzte 4 Werte
        Eq(50.0, h.Smoothed("/s", SmoothingMode.Average, 2));
        h.IntervalMs = 500;
        Eq(0, h.Last("/s", 10).Length);                         // Umstellen beginnt neu

        // Engine reicht gebrauchte Sensoren inkl. Eingängen eigener Sensoren an die Quellen weiter
        var src = new WantedSpy();
        var hub = new SensorHub(src);
        hub.SetCustomSensors(new[] { new CustomSensor { Key = "sum", Formula = "[/a/0/x] + [/b/0/y]" } });
        var e = new AppletEngine(hub, PixelTextRasterizer.Instance, () => null, () => false,
            new AppSettings { BootAnimation = false, SensorIntervalMs = 500 }) { ConnectGrace = TimeSpan.Zero };
        e.SetApplets(new[] { new Applet { Widgets = { new SensorWidget { Sensor = "custom:sum" } } } });
        Eq(500, e.History.IntervalMs);
        e.Tick(DateTime.UtcNow);
        True(src.Wanted.Contains("/a/0/x") && src.Wanted.Contains("/b/0/y") && src.Wanted.Contains("custom:sum"),
            "Eingänge des eigenen Sensors fehlen: " + string.Join(", ", src.Wanted));
    }),

    ("Grundformen: Linie, Rechteck, Oval zeichnen und speichern", () =>
    {
        var applet = new Applet { Widgets = {
            new ShapeWidget { Shape = ShapeKind.Line, X = 0, Y = 0, W = 10, H = 1 },
            new ShapeWidget { Shape = ShapeKind.Line, X = 0, Y = 10, W = 10, H = 10, Direction = LineDirection.Rising },
            new ShapeWidget { Shape = ShapeKind.Rectangle, X = 20, Y = 0, W = 10, H = 8 },
            new ShapeWidget { Shape = ShapeKind.Rectangle, X = 40, Y = 0, W = 10, H = 8, Filled = true, Radius = 3 },
            new ShapeWidget { Shape = ShapeKind.Ellipse, X = 60, Y = 0, W = 12, H = 12 },
            new ShapeWidget { Shape = ShapeKind.Ellipse, X = 80, Y = 0, W = 12, H = 12, Filled = true },
        } };
        var fb = new Framebuffer();
        new AppletRenderer(PixelTextRasterizer.Instance, StaticSensorSource.Demo(), new SensorHistory()).Render(applet, fb, DateTime.Now);
        for (int x = 0; x < 10; x++) True(fb[x, 0], "waagerechte Linie lückenhaft");
        True(fb[0, 19] && fb[9, 10] && !fb[0, 10], "steigende Linie falsch");
        True(fb[20, 0] && fb[29, 7] && !fb[25, 4], "leeres Rechteck falsch");
        True(fb[45, 4] && !fb[40, 0], "gefülltes Rechteck mit runden Ecken falsch");
        True(fb[66, 0] && !fb[66, 6] && !fb[60, 0], "leeres Oval falsch");
        True(fb[86, 6] && !fb[80, 0], "gefülltes Oval falsch");

        var json = JsonSerializer.Serialize(applet, JsonDefaults.Options);
        var back = JsonSerializer.Deserialize<Applet>(json, JsonDefaults.Options)!;
        var sh = back.Widgets.OfType<ShapeWidget>().ToList();
        Eq(6, sh.Count);
        Eq(LineDirection.Rising, sh[1].Direction);
        Eq(3, sh[3].Radius);
        Eq("Oval", sh[4].KindName);
    }),

    ("Übergang: Verschieben beim Applet-Wechsel", () =>
    {
        var from = new Framebuffer(); from.FillRect(0, 0, 10, 32);          // linker Balken
        var to = new Framebuffer(); to.FillRect(150, 0, 10, 32);            // rechter Balken
        True(AppletEngine.ComposeSlide(from, to, 1, 0).Same(from), "t=0 ≠ altes Bild");
        True(AppletEngine.ComposeSlide(from, to, 1, 1).Same(to), "t=1 ≠ neues Bild");
        True(AppletEngine.ComposeSlide(from, to, -1, 1).Same(to), "t=1 (links) ≠ neues Bild");
        var mid = AppletEngine.ComposeSlide(from, to, 1, 0.5);
        True(!mid[5, 0], "altes Bild nicht nach links geschoben");

        var frames = new List<Framebuffer>();
        var e = new AppletEngine(StaticSensorSource.Demo(), PixelTextRasterizer.Instance, () => null, () => false,
            new AppSettings { BootAnimation = false, TransitionEnabled = true, TransitionMs = 400 }) { ConnectGrace = TimeSpan.Zero };
        var a1 = new Applet { Name = "A", Order = 0, Widgets = { new TextWidget { Text = "AAAA", X = 0, W = 40, H = 7 } } };
        var a2 = new Applet { Name = "B", Order = 1, Widgets = { new TextWidget { Text = "BBBB", X = 0, W = 40, H = 7 } } };
        e.SetApplets(new[] { a1, a2 });
        e.FrameRendered += (fb, _) => frames.Add(fb.Clone());
        var t0 = DateTime.UtcNow;
        e.Tick(t0);
        var first = frames[^1];
        e.Next();
        True(e.InTransition, "kein Übergang gestartet");
        e.Tick(t0.AddMilliseconds(10));
        e.Tick(t0.AddMilliseconds(150));
        var during = frames[^1];
        True(!during.Same(first), "Übergangsbild = altes Bild");
        e.Tick(t0.AddMilliseconds(500));
        True(!e.InTransition, "Übergang endet nicht");

        var plain = new AppletEngine(StaticSensorSource.Demo(), PixelTextRasterizer.Instance, () => null, () => false,
            new AppSettings { BootAnimation = false }) { ConnectGrace = TimeSpan.Zero };
        plain.SetApplets(new[] { a1, a2 });
        plain.Tick(t0);
        plain.Next();
        True(!plain.InTransition, "Übergang trotz Abschaltung");
    }),

    ("Sprachen: Englisch deckt alle Texte ab, Fallback auf Deutsch", () =>
    {
        // Quelltexte durchsuchen: jedes L("…") und jeder Text in XAML braucht eine englische Übersetzung
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src"))) dir = dir.Parent;
        True(dir is not null, "Quellordner nicht gefunden");
        var en = Loc.Embedded("en");
        var missing = new List<string>();
        void Need(string text)
        {
            text = text.Trim();
            if (text.Length == 0 || !System.Text.RegularExpressions.Regex.IsMatch(text, "[A-Za-zÄÖÜäöüß]")) return;
            if (text.StartsWith("3842:2601")) return;
            if (!en.ContainsKey(text) && !missing.Contains(text)) missing.Add(text);
        }
        foreach (var f in Directory.GetFiles(Path.Combine(dir!.FullName, "src"), "*.cs", SearchOption.AllDirectories))
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "\\b(?:L|AddText|AddLabel|AddCheck|AddHint|AddCombo)\\(\\s*\"((?:[^\"\\\\]|\\\\.)*)\""))
                Need(System.Text.RegularExpressions.Regex.Unescape(m.Groups[1].Value));
        foreach (var f in Directory.GetFiles(Path.Combine(dir.FullName, "src"), "*.xaml", SearchOption.AllDirectories))
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "\\b(Text|Content|ToolTip|Header|Title)=\"([^\"{][^\"]*)\""))
                Need(System.Net.WebUtility.HtmlDecode(m.Groups[2].Value));
        True(missing.Count == 0, "ohne englische Übersetzung: " + string.Join(" | ", missing));

        try
        {
            Loc.Use("en");
            Eq("Save", Loc.L("Speichern"));
            Eq("Level 3 of 5", Loc.L("Stufe {0} von 5", 3));
            Eq("Gibt es nicht", Loc.L("Gibt es nicht"));     // ohne Übersetzung: Deutsch
            Loc.Use("xx");                                    // unbekannte Sprache → Englisch
            Eq("en", Loc.Current);
        }
        finally { Loc.Use("de"); }
        Eq("Speichern", Loc.L("Speichern"));
    }),

    ("Tastenlayouts: US (ANSI) und AZERTY", () =>
    {
        var (us, usGroups) = Z10KeyLayout.For("us");
        Eq(us.Count, us.Select(k => k.Position).Distinct().Count());
        True(us.Any(k => k.Position == 82 && k.Label == "\\"), "US-Backslash fehlt");
        True(!us.Any(k => k.Position == 19 || k.Position == 68), "ISO-Tasten im US-Layout");
        Eq(111, usGroups[0].Positions.Count);                         // wie „Alle“ in Unleash
        Eq("WASD", usGroups[1].Name);
        Eq("Ctrl", us.First(k => k.Position == Z10KeyLayout.PositionOf(0xE0)).Label);
        var (fr, frGroups) = Z10KeyLayout.For("fr");
        Eq("ZQSD", frGroups[1].Name);
        Eq("AZER", frGroups[2].Name);
        Eq("us", Z10KeyLayout.FromCulture("en-US"));
        Eq("uk", Z10KeyLayout.FromCulture("en-GB"));
        Eq("de", Z10KeyLayout.FromCulture("de-AT"));
        Eq("nordic", Z10KeyLayout.FromCulture("sv-SE"));
    }),

    ("Tastenlayout: Positionen passen zu den Mitschnitten", () =>
    {
        Z10KeyLayout.Use("de");
        Eq(256, Z10Lighting.KeyTable.Length);
        var all = Z10KeyLayout.Keys;
        Eq(all.Count, all.Select(k => k.Position).Distinct().Count());
        Eq(8, all.Single(k => k.Label == "Q").Position);
        Seq(new[] { 10, 16, 18, 26 }, Z10KeyLayout.Groups.Single(g => g.Name == "WASD").Positions.OrderBy(p => p).ToList());
        Eq(120, all.Single(k => k.Label == "Fn").Position);
        Eq(19, all.Single(k => k.Label == "<").Position);
        Eq(68, all.Single(k => k.Label == "#").Position);
        // "Alle an" von Unleash (US) = unsere beleuchteten Tasten + US-Backslash (82)
        int[] unleashAll = { 0, 4, 6, 7, 8, 9, 10, 11, 12, 14, 15, 16, 17, 18, 20, 22, 23, 24, 25, 26, 27, 28, 30, 31, 32, 33, 34,
            35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 54, 55, 56, 57, 58, 60, 61, 62, 63, 64, 65, 66,
            67, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94, 96, 97, 98,
            99, 100, 101, 102, 104, 105, 106, 107, 108, 109, 110, 111, 112, 114, 115, 117, 118, 119, 120, 121, 122, 124, 125, 127 };
        Seq(unleashAll.Where(p => p != 82).ToArray(), Z10KeyLayout.AllLit.ToList());
        Eq(110, Z10KeyLayout.Groups.Single(g => g.Name == "Alle").Positions.Count);
        Eq(17, Z10KeyLayout.Groups.Single(g => g.Name == "Ziffernblock").Positions.Count);
    }),

    ("Beleuchtung schreiben: Sequenz wie Unleash, unbekannte Bytes bleiben", () =>
    {
        Z10Lighting.CommandDelay = TimeSpan.Zero;
        Z10Lighting.ReadDelay = TimeSpan.Zero;
        Z10Lighting.SaveDelay = TimeSpan.Zero;
        var dev = new FakeDevice();
        var kb = new FakeLightingKeyboard(dev);
        var cfg = new LightingConfig { Effect = LightingEffect.Customize, Brightness = 7, Keys = new() { 8, 10, 16, 18, 26 } };
        var state = Z10Lighting.Write(dev, cfg);
        var cmds = dev.Reports.Select(r => r[1]).Where(c => c is not 0x81 and not 0x82 and not 0x90).ToList();
        Seq(new[] { 0x01, 0x10, 0x02, 0x02, 0x02, 0x02, 0x02, 0x03, 0x12 }, cmds.Select(c => (int)c).ToList());
        var b1 = kb.Blocks[0];
        Eq((byte)0x30, b1[3]); Eq((byte)0x81, b1[4]); Eq((byte)7, b1[5]); Eq((byte)0, b1[6]); Eq((byte)0xFF, b1[7]);
        Eq((byte)7, kb.Blocks[4][5]);            // Helligkeit in allen Blöcken
        Eq((byte)0x00, kb.Blocks[4][4]);         // fremder Block behält seinen Modus
        Eq((byte)0x00, kb.Blocks[4][3]);         // … und sein Byte 3
        Eq((byte)0x42, kb.Blocks[0][100]);       // unbekannte Bytes bleiben
        Eq(LightingEffect.Customize, state.ToConfig().Effect);
        Seq(new[] { 8, 10, 16, 18, 26 }, state.ToConfig().Keys);

        Z10Lighting.Write(dev, new LightingConfig { Effect = LightingEffect.Breathing, Brightness = 3 });
        Eq((byte)0x80, kb.Blocks[0][4]); Eq((byte)1, kb.Blocks[0][6]);
        Eq(LightingEffect.Breathing, Z10Lighting.Read(dev).ToConfig().Effect);
        Z10Lighting.Write(dev, new LightingConfig { Effect = LightingEffect.Off });
        Eq((byte)0, kb.Blocks[0][5]);
        Eq(LightingEffect.Off, Z10Lighting.Read(dev).ToConfig().Effect);
        Eq((byte)0xFF, kb.Blocks[0][7]);         // ohne DisplayColor bleibt die Farbe

        // Farbkorrektur: Grün und Blau werden mit halber Stärke gesendet
        SeqB(new byte[] { 0xFF, 0x7F, 0x7F }, Z10Lighting.ToDevice(new byte[] { 255, 255, 255 }));

        // Helligkeit pro Taste
        Eq((byte)0x01, Z10Lighting.MaskValue(8));
        Eq((byte)0x90, Z10Lighting.MaskValue(7));
        Eq((byte)0xF0, Z10Lighting.MaskValue(1));
        Eq((byte)0x00, Z10Lighting.MaskValue(0));
        for (int l = 0; l <= 8; l++) Eq(l, Z10Lighting.LevelOfMask(Z10Lighting.MaskValue(l)));
        Eq(0, Z10Lighting.LevelOfMask(0xFF));
        Eq(8, Z10Lighting.LevelOfMask(0x0F));
        Eq(1, Z10Lighting.LevelOfMask(0xFA));
        var lv = new LightingConfig { Effect = LightingEffect.Customize, Brightness = 5 };
        lv.SetLevel(8, 8); lv.SetLevel(10, 3); lv.SetLevel(16, 1);
        var written = Z10Lighting.Write(dev, lv);
        Eq((byte)0x01, written.Mask[8]); Eq((byte)0xD0, written.Mask[10]); Eq((byte)0xF0, written.Mask[16]);
        var back = written.ToConfig();
        Eq(3, back.LevelOf(10)); Eq(8, back.LevelOf(8)); Eq(1, back.LevelOf(16)); Eq(0, back.LevelOf(18));
        back.SetLevel(10, 0);
        Eq(0, back.LevelOf(10)); False(back.KeyLevels.ContainsKey(10), "Stufe bleibt nach Ausschalten stehen");
        SeqB(new byte[] { 0xFF, 0x7F, 0x00 }, Z10Lighting.ToDevice(new byte[] { 255, 255, 0 }));
        SeqB(new byte[] { 255, 255, 255 }, Z10Lighting.FromDevice(new byte[] { 0xFF, 0x7F, 0x7F }));

        // Displayfarbe nur im aktiven Profil
        Z10Lighting.Write(dev, new LightingConfig { DisplayColor = "#00FFFF" });
        SeqB(new byte[] { 0x00, 0x7F, 0x7F }, kb.Blocks[0][7..10]);
        SeqB(new byte[] { 0, 0, 0 }, kb.Blocks[1][7..10]);
        Eq("#00FFFF", Z10Lighting.Read(dev).DisplayColor);
        // in allen Profilen
        Z10Lighting.Write(dev, new LightingConfig { DisplayColor = "ff7f00", ColorAllProfiles = true });
        for (int i = 0; i < 5; i++) SeqB(new byte[] { 0xFF, 0x3F, 0x00 }, kb.Blocks[i][7..10]);

        // Vorschau: nur Status, Block lesen, Block schreiben – kein Speichern
        dev.Reports.Clear();
        Z10Lighting.PreviewColor(dev, "#00FF00");
        Seq(new[] { 0x81, 0x82, 0x02 }, dev.Reports.Select(r => (int)r[1]).ToList());
        SeqB(new byte[] { 0x00, 0x7F, 0x00 }, kb.Blocks[0][7..10]);
        Eq((byte)0x42, kb.Blocks[0][100]);

        // Profil ohne 0x30 in Byte 3: beim Schreiben wiederherstellen
        kb.Active = 2;
        Eq((byte)0x00, kb.Blocks[1][3]);
        Z10Lighting.Write(dev, new LightingConfig { Effect = LightingEffect.Customize, Brightness = 5, Keys = new() { 8 } });
        Eq((byte)0x30, kb.Blocks[1][3]);
        Eq((byte)0x81, kb.Blocks[1][4]);
    }),

    ("Beleuchtung: falsche Antworten werden erneut abgeholt", () =>
    {
        Z10Lighting.CommandDelay = TimeSpan.Zero;
        Z10Lighting.ReadDelay = TimeSpan.Zero;
        Z10Lighting.PollDelay = TimeSpan.Zero;
        var dev = new FakeDevice();
        var kb = new FakeLightingKeyboard(dev);
        int wrong = 2;
        var inner = dev.OnGet!;
        dev.OnGet = () =>
        {
            var r = inner();
            if (r[1] == 0x82 && wrong-- > 0) r[2] = (byte)(r[2] + 1);   // erst zweimal die Antwort für den nächsten Block
            return r;
        };
        var state = Z10Lighting.Read(dev);
        Eq(5, state.Blocks.Length);
        for (int i = 0; i < 5; i++) Eq((byte)0x42, state.Blocks[i][100]);
        Eq((byte)0x30, state.Blocks[0][3]);
        Eq((byte)0x00, state.Blocks[1][3]);   // Block 2 nicht mit Block 3 verwechselt
        wrong = 1000;
        True(Throws<IOException>(() => Z10Lighting.Read(dev)), "dauerhaft falsche Antwort nicht erkannt");
    }),

    ("Profil: lesen, wechseln, Meldung der Tastatur", () =>
    {
        Z10Lighting.CommandDelay = TimeSpan.Zero;
        Z10Lighting.ReadDelay = TimeSpan.Zero;
        Z10Lighting.ProfileSwitchDelay = TimeSpan.Zero;
        var dev = new FakeDevice();
        var kb = new FakeLightingKeyboard(dev);
        Eq(1, Z10Lighting.ReadActiveProfile(dev));
        dev.Reports.Clear();
        Eq(3, Z10Lighting.SwitchProfile(dev, 3));
        Seq(new[] { 0x01, 0x81 }, dev.Reports.Select(r => (int)r[1]).ToList());
        Eq((byte)3, dev.Reports[0][2]);
        kb.IgnoreSwitch = true;
        True(Throws<IOException>(() => Z10Lighting.SwitchProfile(dev, 5)), "fehlender Wechsel nicht erkannt");

        Eq(4, Z10Keys.ParseProfileChange(new byte[] { 0x09, 0x00, 0x01, 0x00, 0x04, 0, 0, 0, 0 }));
        Eq(null, Z10Keys.ParseProfileChange(new byte[] { 0x09, 0x00, 0x00, 0x21, 0x00, 0, 0, 0, 0 }));   // Quittung
        Eq(null, Z10Keys.ParseProfileChange(new byte[] { 0x09, 0x00, 0x01, 0x02, 0x00, 0, 0, 0, 0 }));   // anderer Zustand

        var e = new AppletEngine(StaticSensorSource.Demo(), PixelTextRasterizer.Instance, () => null, () => false, new AppSettings()) { ConnectGrace = TimeSpan.Zero };
        int changed = 0;
        e.ProfileChanged += _ => changed++;
        e.NotifyProfile(2); e.NotifyProfile(2); e.NotifyProfile(9);
        Eq(2, e.ActiveProfile);
        Eq(1, changed);
    }),

    ("Engine: Gerätebefehl hält die Anzeige an und meldet Fehler ohne Tastatur", () =>
    {
        var e = new AppletEngine(StaticSensorSource.Demo(), PixelTextRasterizer.Instance, () => null, () => false, new AppSettings()) { ConnectGrace = TimeSpan.Zero };
        e.Tick(DateTime.UtcNow);
        var t = e.RunDeviceJob(d => 1, "Test");
        True(t.IsFaulted && t.Exception!.InnerException is IOException, "Fehler ohne Tastatur erwartet");

        var dev = new FakeDevice();
        var e2 = new AppletEngine(StaticSensorSource.Demo(), PixelTextRasterizer.Instance, () => dev, () => false,
            new AppSettings { BootAnimation = false }) { ConnectGrace = TimeSpan.Zero };
        e2.Tick(DateTime.UtcNow);
        dev.Reports.Clear();
        var r = e2.RunDeviceJob(d => { d.SendFeature(new byte[264]); return 42; }, "Beleuchtung wird\ngespeichert …");
        Eq(42, r.Result);
        True(dev.Pages.Count == 4, "Meldung nicht auf dem LCD angezeigt");
        True(!e2.DeviceBusy, "Gerät bleibt belegt");

        // Danach mehrere Bilder komplett senden (Tastatur verwirft nach dem Speichern noch Seiten)
        var t0 = DateTime.UtcNow;
        e2.SetApplets(new[] { new Applet { Name = "Fest", RefreshMs = 1000, Widgets = { new TextWidget { Text = "x", W = 20, H = 7 } } } });
        e2.Tick(t0);
        dev.Pages.Clear();
        e2.Tick(t0.AddMilliseconds(300));
        e2.Tick(t0.AddMilliseconds(600));
        True(dev.Pages.Count >= 8, $"nach dem Gerätebefehl nicht komplett neu gesendet ({dev.Pages.Count} Seiten)");
    }),
};

int failed = 0;
foreach (var (name, body) in tests)
{
    try { body(); Console.WriteLine($"  ok    {name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"  FEHLER {name}: {ex.Message}"); }
}
Console.WriteLine(failed == 0 ? $"Alle {tests.Count} Tests bestanden." : $"{failed} von {tests.Count} Tests fehlgeschlagen.");
return failed == 0 ? 0 : 1;

static void Eq<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"erwartet {expected}, war {actual}");
}

static void Seq(int[] expected, List<int> actual)
{
    if (!expected.SequenceEqual(actual))
        throw new Exception($"erwartet [{string.Join(",", expected)}], war [{string.Join(",", actual)}]");
}

static bool Throws<T>(Action a) where T : Exception
{
    try { a(); return false; }
    catch (T) { return true; }
}

static void SeqB(byte[] expected, byte[] actual)
{
    if (!expected.SequenceEqual(actual))
        throw new Exception($"erwartet [{Convert.ToHexString(expected)}], war [{Convert.ToHexString(actual)}]");
}

static void Seq2(string[] expected, IReadOnlyList<string> actual)
{
    if (!expected.SequenceEqual(actual))
        throw new Exception($"erwartet [{string.Join(",", expected)}], war [{string.Join(",", actual)}]");
}

static void False(bool cond, string msg) => True(!cond, msg);

static void True(bool cond, string msg)
{
    if (!cond) throw new Exception(msg);
}

sealed class SlowSource : SensorSourceBase
{
    protected override IReadOnlyList<SensorInfo> ReadSensors() { Thread.Sleep(10); return Array.Empty<SensorInfo>(); }
}

sealed class FakeDevice : IZ10Device
{
    public List<byte[]> Reports { get; } = new();
    public List<int> Pages { get; } = new();
    public bool IsOpen => true;
    public string Description => "Testgerät";
    public TimeSpan PageDelay { get; set; } = TimeSpan.Zero;
    public Action<byte[]>? OnSend { get; set; }
    public void SendFeature(byte[] report)
    {
        Reports.Add(report);
        OnSend?.Invoke(report);
        if (report[1] == 0x21 && report[2] < 4) Pages.Add(report[2]);
    }
    public Func<byte[]>? OnGet { get; set; }
    public byte[] GetFeature() => OnGet?.Invoke() ?? throw new IOException("kein GET");
    public void Dispose() { }
}

/// <summary>Simuliert die Beleuchtungsbefehle der Tastatur.</summary>
sealed class FakeLightingKeyboard
{
    public byte[][] Blocks { get; } = new byte[5][];
    public byte[] Mask { get; } = new byte[256];
    public byte Active { get; set; } = 1;
    public bool IgnoreSwitch { get; set; }
    private byte[]? _pendingMask;
    private byte _lastCmd, _lastArg;

    public FakeLightingKeyboard(FakeDevice dev)
    {
        for (int i = 0; i < 5; i++)
        {
            Blocks[i] = new byte[256];
            Blocks[i][4] = (byte)(i == 4 ? 0x00 : 0x80);
            Blocks[i][5] = 5;
            Blocks[i][100] = 0x42;
        }
        Blocks[0][3] = 0x30; Blocks[0][7] = 0xFF;
        dev.OnSend = r =>
        {
            _lastCmd = r[1]; _lastArg = r[2];
            var payload = r[8..];
            if (r[1] == 0x10) _pendingMask = payload;
            if (r[1] == 0x02) Blocks[r[2] - 1] = payload;
            if (r[1] == 0x12 && _pendingMask is not null) _pendingMask.CopyTo(Mask, 0);
            if (r[1] == 0x01 && r[2] is >= 1 and <= 5 && !IgnoreSwitch) Active = r[2];
        };
        dev.OnGet = () =>
        {
            var r = new byte[264];
            r[0] = 7; r[1] = _lastCmd; r[2] = _lastArg;
            if (_lastCmd == 0x81) { r[2] = Active; r[5] = 1; }
            if (_lastCmd == 0x82) Blocks[_lastArg - 1].CopyTo(r, 8);
            if (_lastCmd == 0x90) Mask.CopyTo(r, 8);
            return r;
        };
    }
}

static class ImageCompare
{
    public static bool Same(this MonoBitmap a, MonoBitmap b)
    {
        if (a.Width != b.Width || a.Height != b.Height) return false;
        for (int y = 0; y < a.Height; y++)
            for (int x = 0; x < a.Width; x++)
                if (a[x, y] != b[x, y]) return false;
        return true;
    }
}

sealed class WantedSpy : SensorSourceBase, IWantedSensors
{
    public IReadOnlyCollection<string> Wanted { get; private set; } = Array.Empty<string>();
    public void SetWanted(IReadOnlyCollection<string> ids) => Wanted = ids;
    protected override IReadOnlyList<SensorInfo> ReadSensors() => Array.Empty<SensorInfo>();
}
