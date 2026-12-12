using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace CalendarPadding.Calendars.Ics;

public sealed class IcsFeedReader(
    string key,
    HttpClient http,
    string url,
    DateTimeZone zone,
    ILogger<IcsFeedReader> logger,
    string? ownerEmail = null) : ICalendarReader
{
    private readonly ILogger<IcsFeedReader> _logger = logger;

    public string Key { get; } = key;

    public async Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(Constants.IcsAcceptType));
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var text = await ReadLimits.ReadBodyAsync(response.Content, Constants.MaxCalendarResponseBytes, ct);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidDataException("The ICS feed returned an empty body.");
        }

        var read = IcsEventMapper.Map(text, Key, window, zone, _logger, ownerEmail);
        _logger.LogInformation("Read {Count} events from ICS feed {Key}", read.Events.Count, Key);
        return read;
    }
}
