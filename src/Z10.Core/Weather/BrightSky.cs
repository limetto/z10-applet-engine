using System.Globalization;
using System.Text.Json;
using static Z10.Core.Weather.OpenMeteo;

namespace Z10.Core.Weather;

/// <summary>
/// Bright Sky (brightsky.dev): Daten des Deutschen Wetterdienstes (DWD), nur Deutschland, ohne API-Schlüssel und
/// für alle Zwecke frei. Aktuelle Werte der nächsten Station, stündliche MOSMIX-Vorhersage und DWD-Warnungen.
/// </summary>
public static class BrightSky
{
    public const string Attribution = "Weather data: Deutscher Wetterdienst via Bright Sky (brightsky.dev)";
    private const string Base = "https://api.brightsky.dev";

    private static string LatLon(double lat, double lon) =>
        "lat=" + lat.ToString("0.####", CultureInfo.InvariantCulture) + "&lon=" + lon.ToString("0.####", CultureInfo.InvariantCulture);

    public static string CurrentUrl(double lat, double lon) => $"{Base}/current_weather?{LatLon(lat, lon)}";

    /// <summary>Stündliche Werte von heute 0 Uhr (Ortszeit) bis übermorgen.</summary>
    public static string HourlyUrl(double lat, double lon, DateTimeOffset now)
    {
        var midnight = new DateTimeOffset(now.Date, now.Offset);
        string Iso(DateTimeOffset t) => Uri.EscapeDataString(t.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture));
        return $"{Base}/weather?{LatLon(lat, lon)}&date={Iso(midnight)}&last_date={Iso(midnight.AddDays(2))}";
    }

    public static string AlertsUrl(double lat, double lon) => $"{Base}/alerts?{LatLon(lat, lon)}";

    public static WeatherCondition FromIcon(string? icon, string? condition)
    {
        var c = condition switch
        {
            "fog" => WeatherCondition.Fog,
            "rain" => WeatherCondition.Rain,
            "sleet" => WeatherCondition.Sleet,
            "snow" => WeatherCondition.Snow,
            "hail" => WeatherCondition.Hail,
            "thunderstorm" => WeatherCondition.Thunderstorm,
            _ => WeatherCondition.Unknown,
        };
        if (c != WeatherCondition.Unknown) return c;
        return icon switch
        {
            "clear-day" or "clear-night" => WeatherCondition.Clear,
            "partly-cloudy-day" or "partly-cloudy-night" => WeatherCondition.PartlyCloudy,
            "cloudy" => WeatherCondition.Cloudy,
            "fog" => WeatherCondition.Fog,
            "wind" => WeatherCondition.Wind,
            "rain" => WeatherCondition.Rain,
            "sleet" => WeatherCondition.Sleet,
            "snow" => WeatherCondition.Snow,
            "hail" => WeatherCondition.Hail,
            "thunderstorm" => WeatherCondition.Thunderstorm,
            _ => WeatherCondition.Unknown,
        };
    }

    public static int AlertLevel(string? severity) => severity switch
    {
        "minor" => 1,
        "moderate" => 2,
        "severe" => 3,
        "extreme" => 4,
        _ => 1,
    };

    /// <param name="currentJson">Antwort von /current_weather</param>
    /// <param name="hourlyJson">Antwort von /weather (optional)</param>
    /// <param name="alertsJson">Antwort von /alerts (optional)</param>
    /// <param name="german">Warntexte auf Deutsch statt Englisch</param>
    public static WeatherReport Parse(string currentJson, string? hourlyJson, string? alertsJson, DateTimeOffset now, bool german = true)
    {
        using var cur = JsonDocument.Parse(currentJson);
        var w = cur.RootElement.GetProperty("weather");
        string station = "";
        if (cur.RootElement.TryGetProperty("sources", out var src) && src.ValueKind == JsonValueKind.Array && src.GetArrayLength() > 0)
            station = Str(src[0], "station_name");
        var icon = Str(w, "icon");

        var hours = new List<WeatherHour>();
        var days = new List<WeatherDay>();
        if (!string.IsNullOrWhiteSpace(hourlyJson))
        {
            using var hd = JsonDocument.Parse(hourlyJson);
            var all = new List<WeatherHour>();
            foreach (var r in hd.RootElement.GetProperty("weather").EnumerateArray())
            {
                var t = DateTimeOffset.Parse(Str(r, "timestamp"), CultureInfo.InvariantCulture).ToOffset(now.Offset);
                all.Add(new WeatherHour(t, Num(r, "temperature"), Num(r, "precipitation_probability"),
                    FromIcon(Str(r, "icon"), Str(r, "condition"))));
            }
            hours.AddRange(all.Where(x => x.Time > now).Take(24));
            foreach (var g in all.GroupBy(x => DateOnly.FromDateTime(x.Time.DateTime)).OrderBy(g => g.Key).Take(3))
            {
                var temps = g.Select(x => x.Temperature).OfType<double>().ToList();
                var probs = g.Select(x => x.PrecipitationProbability).OfType<double>().ToList();
                // Tagessymbol: das „schlimmste“ Wetter tagsüber (8–20 Uhr)
                var daytime = g.Where(x => x.Time.Hour is >= 8 and <= 20).Select(x => x.Condition).ToList();
                days.Add(new WeatherDay(g.Key,
                    temps.Count > 0 ? temps.Max() : null, temps.Count > 0 ? temps.Min() : null,
                    probs.Count > 0 ? probs.Max() : null,
                    daytime.Count > 0 ? daytime.Max() : g.Max(x => x.Condition)));
            }
        }

        var alerts = new List<WeatherAlert>();
        if (!string.IsNullOrWhiteSpace(alertsJson))
        {
            using var ad = JsonDocument.Parse(alertsJson);
            if (ad.RootElement.TryGetProperty("alerts", out var list))
                foreach (var a in list.EnumerateArray())
                {
                    DateTimeOffset? Time(string n) => DateTimeOffset.TryParse(Str(a, n), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
                    var expires = Time("expires");
                    if (expires is { } e && e < now) continue;
                    alerts.Add(new WeatherAlert(
                        Str(a, german ? "event_de" : "event_en"), Str(a, german ? "headline_de" : "headline_en"),
                        AlertLevel(Str(a, "severity")), Time("onset"), expires));
                }
        }

        return new WeatherReport
        {
            Source = "DWD / Bright Sky",
            Station = station,
            Time = DateTimeOffset.TryParse(Str(w, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var ts) ? ts : now,
            Temperature = Num(w, "temperature"),
            Humidity = Num(w, "relative_humidity"),
            Precipitation = Num(w, "precipitation_60") ?? Num(w, "precipitation_30") ?? Num(w, "precipitation_10"),
            CloudCover = Num(w, "cloud_cover"),
            Pressure = Num(w, "pressure_msl"),
            WindSpeed = Num(w, "wind_speed_10") ?? Num(w, "wind_speed_30") ?? Num(w, "wind_speed_60"),
            WindGust = Num(w, "wind_gust_speed_10") ?? Num(w, "wind_gust_speed_30") ?? Num(w, "wind_gust_speed_60"),
            WindDirection = Num(w, "wind_direction_10") ?? Num(w, "wind_direction_30") ?? Num(w, "wind_direction_60"),
            FeelsLike = FeelsLike(Num(w, "temperature"), Num(w, "wind_speed_10") ?? Num(w, "wind_speed_30")),
            Condition = FromIcon(icon, Str(w, "condition")),
            IsDay = !icon.EndsWith("-night", StringComparison.Ordinal),
            Hours = hours,
            Days = days,
            Alerts = alerts,
        };
    }

    /// <summary>Gefühlte Temperatur (Windchill unter 10 °C), sonst die Lufttemperatur. Bright Sky liefert keine.</summary>
    public static double? FeelsLike(double? t, double? windKmh)
    {
        if (t is not double temp) return null;
        if (temp > 10 || windKmh is not double v || v < 5) return temp;
        var p = Math.Pow(v, 0.16);
        return Math.Round(13.12 + 0.6215 * temp - 11.37 * p + 0.3965 * temp * p, 1);
    }
}
