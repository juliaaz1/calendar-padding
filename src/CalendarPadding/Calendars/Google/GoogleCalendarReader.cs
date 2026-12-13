using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CalendarPadding.Calendars.Graph;
using CalendarPadding.Planning;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Calendars.Google;

// Reads the events of one Google calendar in a window from the Calendar API v3, page by page.
public sealed class GoogleCalendarReader(
    string key,
    HttpClient http,
    string calendarId,
    DateTimeZone zone,
    ILogger<GoogleCalendarReader> logger) : ICalendarReader
{
    private static readonly Uri BaseUri = new(GoogleConstants.CalendarBaseUrl);

    private readonly ILogger<GoogleCalendarReader> _logger = logger;

    public string Key { get; } = key;

    public static HttpClient CreateHttpClient(StoredGoogleCredential credential) =>
        CreateHttpClient(
            credential,
            new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                MaxAutomaticRedirections = Constants.GraphMaxRedirects,
                PooledConnectionLifetime = TimeSpan.FromMinutes(Constants.GraphConnectionLifetimeMinutes)
            },
            TimeProvider.System,
            Task.Delay,
            TimeSpan.FromSeconds(Constants.GraphAttemptTimeoutSeconds));

    internal static HttpClient CreateHttpClient(
        StoredGoogleCredential credential,
        HttpMessageHandler innerHandler,
        TimeProvider time,
        Func<TimeSpan, CancellationToken, Task> delay,
        TimeSpan attemptTimeout) =>
        new(new GoogleAuthHandler(credential)
        {
            InnerHandler = new GraphRetryHandler(time, delay, attemptTimeout, GoogleConstants.RetryStatuses, IsRateLimitedAsync)
            {
                InnerHandler = innerHandler
            }
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

    public async Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct)
    {
        var events = new List<CalendarEvent>();
        var skipped = 0;
        var pages = 0;
        var allPagesRead = true;
        var seenTokens = new HashSet<string>(StringComparer.Ordinal);
        string? pageToken = null;
        do
        {
            var page = await ReadPageAsync(window, pageToken, ct);
            pages++;
            foreach (var item in page.Items ?? [])
            {
                if (item.Status == Constants.GoogleStatusCancelled)
                {
                    continue;
                }
                var mapped = Map(item);
                if (mapped is null)
                {
                    skipped++;
                }
                else
                {
                    events.Add(mapped);
                }
                if (events.Count > Constants.MaxOccurrencesPerRead)
                {
                    throw ReadLimits.TooManyEvents();
                }
            }
            pageToken = string.IsNullOrEmpty(page.NextPageToken) ? null : page.NextPageToken;
            if (pageToken is not null && (pages >= Constants.MaxPagesPerRead || !seenTokens.Add(pageToken)))
            {
                _logger.LogWarning(GoogleConstants.PagingStoppedLog, Key, pages);
                allPagesRead = false;
                pageToken = null;
            }
        }
        while (pageToken is not null);

        _logger.LogInformation(GoogleConstants.ReadLog, events.Count, Key, skipped);
        return new CalendarRead(events, skipped == 0 && allPagesRead);
    }

    private async Task<GoogleEventsPage> ReadPageAsync(Interval window, string? pageToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(BaseUri, EventsUrl(window, pageToken)));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(GoogleConstants.JsonContentType));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue(new ProductHeaderValue(Constants.GoogleApplicationName)));
        using var response = await http.SendAsync(request, ct);
        var body = await ReadLimits.ReadBodyAsync(response.Content, Constants.MaxCalendarResponseBytes, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new GoogleApiError { ResponseStatusCode = (int)response.StatusCode, Reason = ErrorReason(body) };
        }
        return body.Length == 0
            ? new GoogleEventsPage()
            : JsonSerializer.Deserialize(body, GoogleJsonContext.Default.GoogleEventsPage) ?? new GoogleEventsPage();
    }

    private string EventsUrl(Interval window, string? pageToken)
    {
        var url = new StringBuilder(GoogleConstants.CalendarsPath)
            .Append(Uri.EscapeDataString(calendarId))
            .Append(GoogleConstants.EventsSegment)
            .Append(GoogleConstants.QueryStart);
        AppendParam(url, GoogleConstants.TimeMinParam, QueryTime(window.Start), first: true);
        AppendParam(url, GoogleConstants.TimeMaxParam, QueryTime(window.End));
        AppendParam(url, GoogleConstants.SingleEventsParam, GoogleConstants.TrueValue);
        AppendParam(url, GoogleConstants.OrderByParam, GoogleConstants.OrderByStartTime);
        AppendParam(url, GoogleConstants.MaxResultsParam, Constants.GooglePageSize.ToString(CultureInfo.InvariantCulture));
        AppendParam(url, GoogleConstants.FieldsParam, Constants.GoogleEventsFields);
        if (pageToken is not null)
        {
            AppendParam(url, GoogleConstants.PageTokenParam, pageToken);
        }
        return url.ToString();
    }

    private static void AppendParam(StringBuilder url, string name, string value, bool first = false)
    {
        if (!first)
        {
            url.Append(GoogleConstants.QuerySeparator);
        }
        url.Append(name).Append(GoogleConstants.QueryAssign).Append(Uri.EscapeDataString(value));
    }

    private static string QueryTime(Instant instant) =>
        instant.ToDateTimeUtc().ToString(GoogleConstants.QueryTimeFormat, CultureInfo.InvariantCulture);

    private static string? ErrorReason(string body)
    {
        try
        {
            var detail = JsonSerializer.Deserialize(body, GoogleJsonContext.Default.GoogleApiErrorBody)?.Error;
            return detail?.Errors?.FirstOrDefault()?.Reason ?? detail?.Status;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // True for a 403 whose reason says a usage limit was reached.
    private static async Task<bool> IsRateLimitedAsync(HttpResponseMessage response, CancellationToken ct) =>
        response.StatusCode == HttpStatusCode.Forbidden
        && ErrorReason(await response.Content.ReadAsStringAsync(ct)) is { } reason
        && GoogleConstants.RateLimitReasons.Contains(reason);

    private CalendarEvent? Map(GoogleEvent item)
    {
        if (item.Id is null)
        {
            return null;
        }
        var isAllDay = item.Start?.Date is not null;
        var start = ToInstant(item.Start, isAllDay);
        var end = ToInstant(item.End, isAllDay);
        if (start is null || end is null)
        {
            return null;
        }
        var declined = item.Attendees?.Any(a =>
            a.Self == true && a.ResponseStatus == Constants.GoogleResponseDeclined) == true;
        var showAs = declined || item.Transparency == Constants.GoogleTransparencyTransparent ? ShowAs.Free : ShowAs.Busy;
        var isMeeting = (item.Organizer is not null && item.Organizer.Self != true)
            || item.Attendees?.Any(a => a.Self != true && a.Resource != true) == true;
        return new CalendarEvent(
            Key, item.Id, start.Value, end.Value, isAllDay, showAs, item.Summary, [], item.Location, null, isMeeting);
    }

    // An all-day date starts at midnight in the settings zone. A time with an offset is that instant. A time without an
    // offset is read in the event's time zone, or in the settings zone when the event names none or one that is unknown.
    private Instant? ToInstant(GoogleEventTime? value, bool isAllDay)
    {
        if (value is null)
        {
            return null;
        }
        if (isAllDay)
        {
            var parsed = LocalDatePattern.Iso.Parse(value.Date ?? string.Empty);
            return parsed.Success ? parsed.Value.AtStartOfDayInZone(zone).ToInstant() : null;
        }
        if (value.DateTime is not { } text)
        {
            return null;
        }
        var withOffset = OffsetDateTimePattern.ExtendedIso.Parse(text);
        if (withOffset.Success)
        {
            return withOffset.Value.ToInstant();
        }
        var local = LocalDateTimePattern.ExtendedIso.Parse(text);
        if (!local.Success)
        {
            return null;
        }
        var eventZone = value.TimeZone is { } id ? DateTimeZoneProviders.Tzdb.GetZoneOrNull(id) : null;
        return local.Value.InZoneLeniently(eventZone ?? zone).ToInstant();
    }
}
