using System.Globalization;
using static Z10.Core.Localization.Loc;

namespace Z10.Core.Weather;

public enum WeatherProviderKind { None, OpenMeteo, BrightSky }

/// <summary>Vereinfachte Wetterlage, aus der Symbol und Text entstehen. Reihenfolge = „wie schlimm“.</summary>
public enum WeatherCondition { Unknown, Clear, PartlyCloudy, Cloudy, Wind, Fog, Drizzle, Rain, Sleet, Snow, Hail, Thunderstorm }

public sealed record WeatherHour(DateTimeOffset Time, double? Temperature, double? PrecipitationProbability, WeatherCondition Condition);

public sealed record WeatherDay(DateOnly Date, double? Max, double? Min, double? PrecipitationProbability, WeatherCondition Condition);

/// <summary>Unwetterwarnung; Level 1 = gering … 4 = extrem (wie DWD).</summary>
public sealed record WeatherAlert(string Event, string Headline, int Level, DateTimeOffset? Onset, DateTimeOffset? Expires);

/// <summary>Ort aus der Ortssuche.</summary>
public sealed record WeatherPlace(string Name, string Region, string Country, double Latitude, double Longitude)
{
    public string Display => string.Join(", ", new[] { Name, Region, Country }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
}

/// <summary>Aktuelles Wetter mit Vorhersage. Einheiten: °C, %, mm, hPa, km/h, Grad.</summary>
public sealed class WeatherReport
{
    public string Source { get; init; } = "";
    /// <summary>Wetterstation bzw. Ort, falls die Quelle einen liefert.</summary>
    public string Station { get; init; } = "";
    public DateTimeOffset Time { get; init; }
    public double? Temperature { get; init; }
    public double? FeelsLike { get; init; }
    public double? Humidity { get; init; }
    public double? Precipitation { get; init; }
    public double? CloudCover { get; init; }
    public double? Pressure { get; init; }
    public double? WindSpeed { get; init; }
    public double? WindGust { get; init; }
    public double? WindDirection { get; init; }
    public WeatherCondition Condition { get; init; }
    public bool IsDay { get; init; } = true;
    /// <summary>Kommende Stunden, beginnend mit der nächsten vollen Stunde.</summary>
    public IReadOnlyList<WeatherHour> Hours { get; init; } = Array.Empty<WeatherHour>();
    /// <summary>Tage ab heute.</summary>
    public IReadOnlyList<WeatherDay> Days { get; init; } = Array.Empty<WeatherDay>();
    public IReadOnlyList<WeatherAlert> Alerts { get; init; } = Array.Empty<WeatherAlert>();

    public WeatherDay? Today => Days.Count > 0 ? Days[0] : null;
    public WeatherDay? Tomorrow => Days.Count > 1 ? Days[1] : null;
    public WeatherAlert? WorstAlert => Alerts.OrderByDescending(a => a.Level).FirstOrDefault();

    /// <summary>
    /// Warnungen ohne Doppelte (der DWD meldet dasselbe Ereignis oft mehrfach, z. B. für mehrere Zeiträume),
    /// schwerste zuerst, bei gleicher Stufe die früher beginnende.
    /// </summary>
    public IReadOnlyList<WeatherAlert> DistinctAlerts => Alerts
        .GroupBy(a => a.Event.Trim().ToUpperInvariant())
        .Select(g => g.OrderByDescending(a => a.Level).ThenBy(a => a.Onset ?? DateTimeOffset.MinValue).First())
        .OrderByDescending(a => a.Level).ThenBy(a => a.Onset ?? DateTimeOffset.MinValue)
        .ToList();
}

/// <summary>Liefert den zuletzt abgerufenen Wetterbericht (null = noch keiner / ausgeschaltet).</summary>
public interface IWeatherSource
{
    WeatherReport? Current { get; }
    string PlaceName { get; }
}

public sealed class StaticWeatherSource : IWeatherSource
{
    public WeatherReport? Current { get; set; }
    public string PlaceName { get; set; } = "";
}

public enum WeatherField
{
    Summary, Condition, Temperature, FeelsLike, Place, PlaceOrAlert, Alert, TodayRange, Tomorrow, Wind, Humidity, Updated, Source,
}

public static class WeatherText
{
    public static string ConditionName(WeatherCondition c, bool isDay = true) => c switch
    {
        WeatherCondition.Clear => isDay ? L("Sonnig") : L("Klar"),
        WeatherCondition.PartlyCloudy => L("Teils bewölkt"),
        WeatherCondition.Cloudy => L("Bewölkt"),
        WeatherCondition.Wind => L("Windig"),
        WeatherCondition.Fog => L("Nebel"),
        WeatherCondition.Drizzle => L("Nieselregen"),
        WeatherCondition.Rain => L("Regen"),
        WeatherCondition.Sleet => L("Schneeregen"),
        WeatherCondition.Snow => L("Schnee"),
        WeatherCondition.Hail => L("Hagel"),
        WeatherCondition.Thunderstorm => L("Gewitter"),
        _ => "",
    };

    /// <summary>Himmelsrichtung (N, NO, O …) aus Grad.</summary>
    public static string Compass(double? degrees)
    {
        if (degrees is not double d) return "";
        var dirs = new[] { L("N"), L("NO"), L("O"), L("SO"), L("S"), L("SW"), L("W"), L("NW") };
        return dirs[(int)Math.Round(((d % 360) + 360) % 360 / 45.0) % 8];
    }

    private static string Deg(double? v) => v is double d ? Math.Round(d).ToString("0", CultureInfo.CurrentCulture) + "°" : "--";

    public static string Get(WeatherReport? r, WeatherField field, string place, CultureInfo culture)
    {
        if (r is null) return "";
        var alerts = r.DistinctAlerts;
        // alle Warnungen hintereinander; zu lange Texte laufen im Baustein durch
        string Events() => string.Join(" · ", alerts.Select(a => a.Event));
        string Headlines() => string.Join(" +++ ", alerts.Select(a => string.IsNullOrWhiteSpace(a.Headline) ? a.Event : a.Headline));
        return field switch
        {
            WeatherField.Condition => ConditionName(r.Condition, r.IsDay),
            WeatherField.Temperature => Deg(r.Temperature),
            WeatherField.FeelsLike => L("gefühlt {0}", Deg(r.FeelsLike)),
            WeatherField.Place => string.IsNullOrWhiteSpace(place) ? r.Station : place,
            WeatherField.PlaceOrAlert => alerts.Count > 0 ? Events() : string.IsNullOrWhiteSpace(place) ? r.Station : place,
            WeatherField.Alert => Headlines(),
            WeatherField.TodayRange => r.Today is { } t ? Range(t) : "",
            WeatherField.Tomorrow => r.Tomorrow is { } m ? L("Morgen") + " " + Range(m) + " " + ConditionName(m.Condition) : "",
            WeatherField.Wind => r.WindSpeed is double w
                ? $"{Math.Round(w).ToString("0", culture)} km/h {Compass(r.WindDirection)}".Trim()
                  + (r.WindGust is double g && g > w + 10 ? " " + L("Böen {0}", Math.Round(g).ToString("0", culture)) : "")
                : "",
            WeatherField.Humidity => r.Humidity is double h ? Math.Round(h).ToString("0", culture) + " %" : "",
            WeatherField.Updated => r.Time.ToLocalTime().ToString("HH:mm", culture),
            WeatherField.Source => r.Source,
            _ => $"{Deg(r.Temperature)} {ConditionName(r.Condition, r.IsDay)}".Trim(),
        };

        static string Range(WeatherDay d) =>
            $"{Deg(d.Max)} / {Deg(d.Min)}" + (d.PrecipitationProbability is double p && p >= 10 ? $" · {Math.Round(p):0} %" : "");
    }
}
