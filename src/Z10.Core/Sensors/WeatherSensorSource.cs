using static Z10.Core.Localization.Loc;
using Z10.Core.Weather;

namespace Z10.Core.Sensors;

/// <summary>Wetter als Sensoren unter /weather/… (°C, %, mm, hPa, km/h).</summary>
public sealed class WeatherSensorSource : SensorSourceBase
{
    public const string Prefix = "/weather/";
    public const string Temperature = "/weather/temperature";
    public const string FeelsLike = "/weather/feels";
    public const string Condition = "/weather/condition";
    public const string TodayMax = "/weather/today/max";
    public const string TodayMin = "/weather/today/min";
    public const string TodayRain = "/weather/today/rain";
    public const string AlertLevel = "/weather/alert/level";
    public const int ForecastHours = 12;

    private readonly IWeatherSource _source;

    public WeatherSensorSource(IWeatherSource source) => _source = source;

    public static string HourTemperature(int h) => $"/weather/hour/{h}/temperature";
    public static string HourRain(int h) => $"/weather/hour/{h}/rain";

    protected override IReadOnlyList<SensorInfo> ReadSensors()
    {
        var r = _source.Current;
        if (r is null) return Array.Empty<SensorInfo>();
        var hw = L("Wetter") + (string.IsNullOrWhiteSpace(_source.PlaceName) ? "" : " · " + _source.PlaceName);
        var list = new List<SensorInfo>
        {
            new(Temperature, hw, "weather", L("Temperatur"), "Temperature", "°C", r.Temperature),
            new(FeelsLike, hw, "weather", L("Gefühlt"), "Temperature", "°C", r.FeelsLike),
            new("/weather/humidity", hw, "weather", L("Luftfeuchte"), "Humidity", "%", r.Humidity),
            new("/weather/precipitation", hw, "weather", L("Niederschlag"), "Precipitation", "mm", r.Precipitation),
            new("/weather/clouds", hw, "weather", L("Bewölkung"), "Level", "%", r.CloudCover),
            new("/weather/pressure", hw, "weather", L("Luftdruck"), "Pressure", "hPa", r.Pressure),
            new("/weather/wind", hw, "weather", L("Wind"), "Speed", "km/h", r.WindSpeed),
            new("/weather/gust", hw, "weather", L("Böen"), "Speed", "km/h", r.WindGust),
            new("/weather/wind_direction", hw, "weather", L("Windrichtung"), "Angle", "°", r.WindDirection),
            new(Condition, hw, "weather", L("Wetterlage (Code)"), "Control", "", (int)r.Condition),
            new(TodayMax, hw, "weather", L("Heute max."), "Temperature", "°C", r.Today?.Max),
            new(TodayMin, hw, "weather", L("Heute min."), "Temperature", "°C", r.Today?.Min),
            new(TodayRain, hw, "weather", L("Heute Regenwahrsch."), "Level", "%", r.Today?.PrecipitationProbability),
            new("/weather/tomorrow/max", hw, "weather", L("Morgen max."), "Temperature", "°C", r.Tomorrow?.Max),
            new("/weather/tomorrow/min", hw, "weather", L("Morgen min."), "Temperature", "°C", r.Tomorrow?.Min),
            new("/weather/tomorrow/rain", hw, "weather", L("Morgen Regenwahrsch."), "Level", "%", r.Tomorrow?.PrecipitationProbability),
            new("/weather/alert/count", hw, "weather", L("Warnungen"), "Control", "", r.Alerts.Count),
            // ohne Warnung kein Wert → Bausteine lassen sich mit „Nur zeigen, wenn …“ ausblenden
            new(AlertLevel, hw, "weather", L("Warnstufe (1–4)"), "Control", "", r.WorstAlert?.Level),
        };
        for (int h = 1; h <= ForecastHours; h++)
        {
            var hour = h <= r.Hours.Count ? r.Hours[h - 1] : null;
            list.Add(new(HourTemperature(h), hw, "weather", L("In {0} h: Temperatur", h), "Temperature", "°C", hour?.Temperature));
            list.Add(new(HourRain(h), hw, "weather", L("In {0} h: Regenwahrsch.", h), "Level", "%", hour?.PrecipitationProbability));
        }
        return list;
    }
}
