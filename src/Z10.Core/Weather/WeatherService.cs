using System.Globalization;
using System.Net.Http;
using Z10.Core.Localization;
using static Z10.Core.Localization.Loc;

namespace Z10.Core.Weather;

/// <summary>
/// Ruft das Wetter im eingestellten Abstand ab (Open-Meteo oder Bright Sky) und hält den letzten Bericht bereit.
/// Fehler werden in <see cref="Error"/> gemeldet; der letzte gute Bericht bleibt bis zu 3 Stunden gültig.
/// </summary>
public sealed class WeatherService : IWeatherSource, IDisposable
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(3);
    private readonly HttpClient _http;
    private readonly Timer _timer;
    private int _busy;
    private volatile WeatherReport? _report;
    private DateTimeOffset _fetchedAt;

    public WeatherProviderKind Provider { get; private set; }
    public double Latitude { get; private set; }
    public double Longitude { get; private set; }
    public string PlaceName { get; private set; } = "";
    public TimeSpan Interval { get; private set; } = TimeSpan.FromMinutes(15);

    public string? Error { get; private set; }
    public DateTimeOffset? LastSuccess { get; private set; }
    public event Action? Updated;

    public WeatherReport? Current =>
        Provider == WeatherProviderKind.None || _report is null || DateTimeOffset.Now - _fetchedAt > MaxAge ? null : _report;

    public WeatherService(string userAgent)
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        _timer = new Timer(_ => _ = FetchAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>Einstellungen übernehmen; bei Änderung sofort neu abrufen.</summary>
    public void Configure(WeatherProviderKind provider, double lat, double lon, string place, int intervalMinutes)
    {
        bool changed = provider != Provider || lat != Latitude || lon != Longitude;
        Provider = provider;
        Latitude = lat;
        Longitude = lon;
        PlaceName = place ?? "";
        Interval = TimeSpan.FromMinutes(Math.Clamp(intervalMinutes, 10, 180));
        if (changed) { _report = null; Error = null; }
        if (provider == WeatherProviderKind.None || (lat == 0 && lon == 0))
        {
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            _report = null;
            Updated?.Invoke();
            return;
        }
        _timer.Change(changed ? TimeSpan.FromSeconds(2) : Interval, Interval);
    }

    /// <summary>Sofort neu abrufen.</summary>
    public void Refresh() => _timer.Change(TimeSpan.Zero, Interval);

    public async Task FetchAsync()
    {
        if (Provider == WeatherProviderKind.None || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var now = DateTimeOffset.Now;
            var german = Loc.Current.StartsWith("de", StringComparison.OrdinalIgnoreCase);
            WeatherReport report;
            if (Provider == WeatherProviderKind.OpenMeteo)
            {
                report = OpenMeteo.Parse(await _http.GetStringAsync(OpenMeteo.ForecastUrl(Latitude, Longitude)), now);
            }
            else
            {
                var current = await _http.GetStringAsync(BrightSky.CurrentUrl(Latitude, Longitude));
                string? hourly = null, alerts = null;
                try { hourly = await _http.GetStringAsync(BrightSky.HourlyUrl(Latitude, Longitude, now)); } catch (HttpRequestException) { }
                try { alerts = await _http.GetStringAsync(BrightSky.AlertsUrl(Latitude, Longitude)); } catch (HttpRequestException) { }
                report = BrightSky.Parse(current, hourly, alerts, now, german);
            }
            _report = report;
            _fetchedAt = now;
            LastSuccess = now;
            Error = null;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound && Provider == WeatherProviderKind.BrightSky)
        {
            Error = L("Bright Sky hat für diesen Ort keine Daten (nur Deutschland).");
        }
        catch (Exception ex)
        {
            Error = ex is TaskCanceledException ? L("Zeitüberschreitung beim Abruf.") : ex.Message;
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
            Updated?.Invoke();
        }
    }

    /// <summary>Ortssuche (Open-Meteo Geocoding, Daten von GeoNames).</summary>
    public async Task<List<WeatherPlace>> SearchAsync(string name, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length < 2) return new();
        var lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        if (Loc.Current.Length >= 2) lang = Loc.Current[..2];
        return OpenMeteo.ParseGeocode(await _http.GetStringAsync(OpenMeteo.GeocodeUrl(name, lang), ct));
    }

    public void Dispose()
    {
        _timer.Dispose();
        _http.Dispose();
    }
}
