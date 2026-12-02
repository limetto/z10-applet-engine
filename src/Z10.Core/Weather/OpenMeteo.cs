using System.Globalization;
using System.Text.Json;

namespace Z10.Core.Weather;

/// <summary>
/// Open-Meteo (open-meteo.com): weltweit, ohne API-Schlüssel, frei für nicht-kommerzielle Nutzung
/// (unter 10 000 Abrufen am Tag), Daten unter CC BY 4.0. Ortssuche über die Geocoding-API (GeoNames).
/// </summary>
public static class OpenMeteo
{
    public const string Attribution = "Weather data by Open-Meteo.com (CC BY 4.0)";

    public static string ForecastUrl(double lat, double lon) =>
        "https://api.open-meteo.com/v1/forecast?" + string.Join("&",
            "latitude=" + lat.ToString("0.####", CultureInfo.InvariantCulture),
            "longitude=" + lon.ToString("0.####", CultureInfo.InvariantCulture),
            "current=temperature_2m,apparent_temperature,relative_humidity_2m,is_day,precipitation,weather_code,cloud_cover,pressure_msl,wind_speed_10m,wind_direction_10m,wind_gusts_10m",
            "hourly=temperature_2m,precipitation_probability,weather_code",
            "daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max",
            "timezone=auto", "forecast_days=3");

    public static string GeocodeUrl(string name, string language) =>
        "https://geocoding-api.open-meteo.com/v1/search?name=" + Uri.EscapeDataString(name.Trim())
        + "&count=8&format=json&language=" + Uri.EscapeDataString(language.ToLowerInvariant());

    /// <summary>WMO-Wettercode → vereinfachte Wetterlage.</summary>
    public static WeatherCondition FromWmo(int code) => code switch
    {
        0 => WeatherCondition.Clear,
        1 or 2 => WeatherCondition.PartlyCloudy,
        3 => WeatherCondition.Cloudy,
        45 or 48 => WeatherCondition.Fog,
        >= 51 and <= 55 => WeatherCondition.Drizzle,
        56 or 57 or 66 or 67 => WeatherCondition.Sleet,
        >= 61 and <= 65 or >= 80 and <= 82 => WeatherCondition.Rain,
        >= 71 and <= 77 or 85 or 86 => WeatherCondition.Snow,
        96 or 99 => WeatherCondition.Thunderstorm,
        >= 95 => WeatherCondition.Thunderstorm,
        _ => WeatherCondition.Unknown,
    };

    public static WeatherReport Parse(string json, DateTimeOffset now)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var offset = TimeSpan.FromSeconds(Num(root, "utc_offset_seconds") ?? 0);
        DateTimeOffset Time(string s) =>
            new(DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.None), offset);

        var cur = root.GetProperty("current");
        var hours = new List<WeatherHour>();
        if (root.TryGetProperty("hourly", out var h) && h.TryGetProperty("time", out var ht))
        {
            var times = ht.EnumerateArray().Select(t => Time(t.GetString()!)).ToList();
            for (int i = 0; i < times.Count; i++)
            {
                if (times[i] <= now) continue;
                hours.Add(new WeatherHour(times[i], At(h, "temperature_2m", i), At(h, "precipitation_probability", i),
                    At(h, "weather_code", i) is double c ? FromWmo((int)c) : WeatherCondition.Unknown));
                if (hours.Count >= 24) break;
            }
        }
        var days = new List<WeatherDay>();
        if (root.TryGetProperty("daily", out var d) && d.TryGetProperty("time", out var dt))
        {
            int i = 0;
            foreach (var t in dt.EnumerateArray())
            {
                days.Add(new WeatherDay(DateOnly.Parse(t.GetString()!, CultureInfo.InvariantCulture),
                    At(d, "temperature_2m_max", i), At(d, "temperature_2m_min", i), At(d, "precipitation_probability_max", i),
                    At(d, "weather_code", i) is double c ? FromWmo((int)c) : WeatherCondition.Unknown));
                i++;
            }
        }
        return new WeatherReport
        {
            Source = "Open-Meteo",
            Time = cur.TryGetProperty("time", out var ct) && ct.GetString() is string cs ? Time(cs) : now,
            Temperature = Num(cur, "temperature_2m"),
            FeelsLike = Num(cur, "apparent_temperature"),
            Humidity = Num(cur, "relative_humidity_2m"),
            Precipitation = Num(cur, "precipitation"),
            CloudCover = Num(cur, "cloud_cover"),
            Pressure = Num(cur, "pressure_msl"),
            WindSpeed = Num(cur, "wind_speed_10m"),
            WindGust = Num(cur, "wind_gusts_10m"),
            WindDirection = Num(cur, "wind_direction_10m"),
            Condition = Num(cur, "weather_code") is double wc ? FromWmo((int)wc) : WeatherCondition.Unknown,
            IsDay = Num(cur, "is_day") != 0,
            Hours = hours,
            Days = days,
        };
    }

    public static List<WeatherPlace> ParseGeocode(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<WeatherPlace>();
        if (!doc.RootElement.TryGetProperty("results", out var results)) return list;
        foreach (var r in results.EnumerateArray())
        {
            if (Num(r, "latitude") is not double lat || Num(r, "longitude") is not double lon) continue;
            list.Add(new WeatherPlace(Str(r, "name"), Str(r, "admin1"), Str(r, "country"), lat, lon));
        }
        return list;
    }

    internal static double? Num(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    internal static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static double? At(JsonElement block, string name, int i)
    {
        if (!block.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array || i >= arr.GetArrayLength()) return null;
        var v = arr[i];
        return v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    }
}
