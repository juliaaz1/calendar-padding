using System.Net;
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
    private static readonly char[] LeadingBlanks = ['\uFEFF', ' ', '\t', '\r', '\n'];

    private readonly ILogger<IcsFeedReader> _logger = logger;

    public string Key { get; } = key;

    public async Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct)
    {
        var answer = await CalendarHttp.ReadAsync(http, new Uri(url), Request, _ => true, IsSuccess, ct);
        if (!IsSuccess(answer.Status))
        {
            throw new HttpRequestException(
                $"The ICS feed answered {(int)answer.Status}.", null, answer.Status);
        }
        var text = answer.Body!.TrimStart(LeadingBlanks);
        if (text.Length == 0)
        {
            throw new InvalidDataException("The ICS feed returned an empty body.");
        }
        if (!text.StartsWith(Constants.IcsCalendarStart, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(Constants.IcsNotACalendarMessage);
        }

        var read = IcsEventMapper.Map(text, Key, window, zone, _logger, ownerEmail);
        _logger.LogInformation("Read {Count} events from ICS feed {Key}", read.Events.Count, Key);
        return read;
    }

    private static HttpRequestMessage Request(Uri address)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(Constants.IcsAcceptType));
        return request;
    }

    private static bool IsSuccess(HttpStatusCode status) => (int)status is >= 200 and <= 299;
}
