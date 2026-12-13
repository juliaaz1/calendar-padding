using System.Globalization;
using System.Net;
using System.Text.Json;
using CalendarPadding.Planning;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace CalendarPadding.Calendars.Graph;

public sealed class GraphCalendar : IWorkCalendar
{
    private static readonly string[] ReadPreferences = [Constants.GraphPreferUtc, Constants.GraphPreferImmutableId];
    private static readonly string[] WritePreferences = [Constants.GraphPreferImmutableId];

    private readonly GraphClient _client;
    private readonly PaddingSettings _settings;
    private readonly ILogger<GraphCalendar> _logger;

    private readonly string? _calendarId;

    public GraphCalendar(
        string key,
        GraphClient client,
        PaddingSettings settings,
        ILogger<GraphCalendar> logger,
        string? calendarId = null)
    {
        _calendarId = calendarId;
        Key = key;
        _client = client;
        _settings = settings;
        _logger = logger;
    }

    public string Key { get; }

    private bool IsWork => Key == Constants.WorkCalendarKey;

    public async Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct)
    {
        var read = await ReadPagesAsync(FirstPageUrl(window), ct);
        _logger.LogInformation("Read {Count} events from {Calendar}, skipped {Skipped}", read.Events.Count, Key, read.Skipped);
        return new CalendarRead(read.Events, read.Complete);
    }

    public async Task<CalendarRead> FindBlocksAsync(BlockTag tag, Interval window, CancellationToken ct)
    {
        var filter = string.Format(
            Constants.GraphBlockTagFilterFormat,
            Constants.BlockPropertyId,
            tag.Format().Replace(Constants.ODataQuote, Constants.ODataEscapedQuote, StringComparison.Ordinal));
        var url = Constants.GraphEventsPath + "?" + string.Join(
            '&',
            QueryParam(Constants.GraphFilterParam, filter),
            QueryParam(Constants.GraphExpandParam, Constants.GraphExpandBlockProperty),
            QueryParam(Constants.GraphSelectParam, Constants.GraphSelect),
            QueryParam(Constants.GraphTopParam, Constants.GraphPageSize.ToString(CultureInfo.InvariantCulture)));
        var read = await ReadPagesAsync(url, ct);
        return new CalendarRead(read.Events.Where(e => e.Tag == tag && e.End > window.Start && e.Start < window.End).ToList(), read.Complete);
    }

    private sealed record PagesRead(List<CalendarEvent> Events, int Skipped, bool Complete);

    private async Task<PagesRead> ReadPagesAsync(string firstPageUrl, CancellationToken ct)
    {
        var events = new List<CalendarEvent>();
        var skipped = 0;
        var unreadable = 0;
        var pageNotRead = false;
        var pages = 1;
        var seenLinks = new HashSet<string>(StringComparer.Ordinal);
        var page = await ReadPageAsync(firstPageUrl, ct);

        while (true)
        {
            if (page?.Value is null)
            {
                pageNotRead = true;
                break;
            }
            foreach (var e in page.Value)
            {
                var mapped = GraphEventMapper.Map(e, Key, _settings.Zone);
                if (mapped is null)
                {
                    skipped++;
                    if (e.IsCancelled != true)
                    {
                        unreadable++;
                    }
                }
                else
                {
                    events.Add(mapped);
                }
            }
            if (page.OdataNextLink is not { ValueKind: not JsonValueKind.Null } nextLink)
            {
                break;
            }
            if (nextLink.ValueKind != JsonValueKind.String)
            {
                pageNotRead = true;
                break;
            }
            var link = nextLink.GetString();
            if (string.IsNullOrEmpty(link))
            {
                break;
            }
            if (pages >= Constants.MaxPagesPerRead || !seenLinks.Add(link))
            {
                _logger.LogWarning(Constants.GraphPagingStoppedLog, Key, pages);
                pageNotRead = true;
                break;
            }
            page = await ReadPageAsync(CheckNextLink(link), ct);
            pages++;
        }

        return new PagesRead(events, skipped, unreadable == 0 && !pageNotRead);
    }

    private Task<EventCollectionResponse?> ReadPageAsync(string url, CancellationToken ct) =>
        _client.GetAsync(url, ReadPreferences, GraphJsonContext.Default.EventCollectionResponse, ct);

    private string FirstPageUrl(Interval window)
    {
        var path = _calendarId is null
            ? Constants.GraphCalendarViewPath
            : Constants.GraphCalendarsPath + Uri.EscapeDataString(_calendarId) + Constants.GraphCalendarViewSegment;
        return path + "?" + string.Join(
            '&',
            QueryParam(Constants.GraphEndDateTimeParam, FormatQueryUtc(window.End)),
            QueryParam(Constants.GraphStartDateTimeParam, FormatQueryUtc(window.Start)),
            QueryParam(Constants.GraphExpandParam, Constants.GraphExpandBlockProperty),
            QueryParam(Constants.GraphSelectParam, Constants.GraphSelect),
            QueryParam(Constants.GraphTopParam, Constants.GraphPageSize.ToString(CultureInfo.InvariantCulture)));
    }

    // Follows a next page link only to Microsoft Graph over https.
    private static string CheckNextLink(string nextLink)
    {
        if (!Uri.TryCreate(nextLink, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(uri.Host, Constants.GraphHost, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The calendar returned a next page link that is not on Microsoft Graph.");
        }
        return nextLink;
    }

    public async Task CreateBlockAsync(PlannedBlock block, CancellationToken ct)
    {
        EnsureWritable();
        var body = new NewBlockBody
        {
            Categories = [_settings.BlockCategory],
            End = ToGraphTime(block.End),
            IsReminderOn = false,
            Sensitivity = Constants.GraphSensitivityPrivate,
            ShowAs = Constants.GraphShowAsBusy,
            SingleValueExtendedProperties =
            [
                new SingleValueLegacyExtendedProperty { Id = Constants.BlockPropertyId, Value = block.Tag.Format() }
            ],
            Start = ToGraphTime(block.Start),
            Subject = block.Subject
        };
        var created = await _client.PostAsync(
            Constants.GraphEventsPath, body, GraphJsonContext.Default.NewBlockBody, WritePreferences, ct);
        _logger.LogInformation("Created block {Subject} at {Start}", block.Subject, block.Start);
        if (created?.Id is not { Length: > 0 } id)
        {
            _logger.LogWarning(Constants.OwnerStampFailedLog, block.Subject, block.Start, Constants.OwnerStampNoId);
            return;
        }
        try
        {
            await StampOwnerAsync(id, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(Constants.OwnerStampFailedLog, block.Subject, block.Start, ErrorText.Describe(ex));
        }
    }

    // Stamps the block with its own ID as its owner.
    public async Task MarkOwnAsync(string eventId, CancellationToken ct)
    {
        EnsureWritable();
        try
        {
            await StampOwnerAsync(eventId, ct);
        }
        catch (ODataError ex) when (ex.ResponseStatusCode == (int)HttpStatusCode.NotFound)
        {
            _logger.LogInformation("A block in {Calendar} was deleted before it could be marked", Key);
        }
    }

    private Task StampOwnerAsync(string eventId, CancellationToken ct) =>
        _client.PatchAsync(
            EventPath(eventId),
            new OwnerStampBody
            {
                SingleValueExtendedProperties =
                [
                    new SingleValueLegacyExtendedProperty { Id = Constants.OwnerPropertyId, Value = eventId }
                ]
            },
            GraphJsonContext.Default.OwnerStampBody,
            WritePreferences,
            ct);

    public async Task UpdateBlockAsync(string eventId, PlannedBlock block, CancellationToken ct)
    {
        EnsureWritable();
        var body = new BlockChangeBody
        {
            End = ToGraphTime(block.End),
            ShowAs = Constants.GraphShowAsBusy,
            Start = ToGraphTime(block.Start),
            Subject = block.Subject
        };
        try
        {
            await _client.PatchAsync(EventPath(eventId), body, GraphJsonContext.Default.BlockChangeBody, WritePreferences, ct);
        }
        catch (ODataError ex) when (ex.ResponseStatusCode == (int)HttpStatusCode.NotFound)
        {
            _logger.LogInformation("A block in {Calendar} was deleted before it could be updated", Key);
            return;
        }
        _logger.LogInformation("Updated block {Subject} at {Start}", block.Subject, block.Start);
    }

    public async Task DeleteBlockAsync(string eventId, CancellationToken ct)
    {
        EnsureWritable();
        try
        {
            await _client.DeleteAsync(EventPath(eventId), ct);
        }
        catch (ODataError ex) when (ex.ResponseStatusCode == (int)HttpStatusCode.NotFound)
        {
            _logger.LogInformation("A block in {Calendar} was already deleted", Key);
            return;
        }
        _logger.LogInformation("Deleted a block from {Calendar}", Key);
    }

    private void EnsureWritable()
    {
        if (!IsWork)
        {
            throw new InvalidOperationException($"Calendar '{Key}' is read only.");
        }
    }

    private static string EventPath(string eventId) => Constants.GraphEventPathPrefix + Uri.EscapeDataString(eventId);

    private static string QueryParam(string name, string value) => name + "=" + Uri.EscapeDataString(value);

    private static string FormatUtc(Instant instant) =>
        instant.ToDateTimeUtc().ToString(Constants.GraphDateTimeFormat, CultureInfo.InvariantCulture);

    private static string FormatQueryUtc(Instant instant) =>
        instant.ToDateTimeUtc().ToString(Constants.GraphQueryDateTimeFormat, CultureInfo.InvariantCulture);

    private static DateTimeTimeZone ToGraphTime(Instant instant) => new()
    {
        DateTime = FormatUtc(instant),
        TimeZone = Constants.GraphUtcTimeZone
    };
}
