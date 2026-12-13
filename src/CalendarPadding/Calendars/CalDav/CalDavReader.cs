using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using CalendarPadding.Planning;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Calendars.CalDav;

public sealed class CalDavReader(
    string key,
    HttpClient http,
    Uri calendarUrl,
    string username,
    string password,
    DateTimeZone zone,
    ILogger<CalDavReader> logger,
    string? ownerEmail = null) : ICalendarReader
{
    private static readonly XNamespace Dav = Constants.DavNamespace;
    private static readonly XNamespace CalDav = Constants.CalDavNamespace;
    private static readonly InstantPattern UtcPattern = InstantPattern.CreateWithInvariantCulture(Constants.CalDavUtcFormat);

    private readonly ILogger<CalDavReader> _logger = logger;
    private bool _warnedNoItems;

    public string Key { get; } = key;

    public async Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct)
    {
        var query = BuildQuery(window);
        var answer = await CalendarHttp.ReadAsync(
            http,
            calendarUrl,
            address => Request(address, query),
            address => CalendarHttp.SameSite(calendarUrl, address),
            status => status == HttpStatusCode.MultiStatus,
            ct);
        if (answer.Status != HttpStatusCode.MultiStatus)
        {
            throw new HttpRequestException(
                $"The CalDAV server answered {(int)answer.Status} instead of 207.",
                null,
                answer.Status);
        }

        var document = ParseMultistatus(answer.Body!);
        CheckResponseStatuses(document);
        if (!document.Root!.Elements(Dav + Constants.DavResponseElement).Any() && !_warnedNoItems)
        {
            _warnedNoItems = true;
            _logger.LogWarning(
                "CalDAV calendar {Key} returned no items. The URL may not point at a calendar collection.",
                Key);
        }
        var events = new List<CalendarEvent>();
        var failedObjects = 0;
        var mappedObjects = 0;
        var complete = true;
        var lastFailure = string.Empty;
        foreach (var data in CalendarData(document))
        {
            try
            {
                var read = Ics.IcsEventMapper.Map(data, Key, window, zone, _logger, ownerEmail);
                events.AddRange(read.Events);
                complete &= read.Complete;
                mappedObjects++;
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or PaddingConfigurationException))
            {
                failedObjects++;
                lastFailure = ex.GetType().Name;
            }
            if (events.Count > Constants.MaxOccurrencesPerRead)
            {
                throw ReadLimits.TooManyEvents();
            }
        }

        if (failedObjects > 0)
        {
            _logger.LogWarning(
                "Skipped {Failed} unreadable objects from CalDAV calendar {Key}, last error {ErrorType}",
                failedObjects,
                Key,
                lastFailure);
        }
        if (failedObjects > 0 && mappedObjects == 0)
        {
            throw new InvalidDataException(
                string.Format(CultureInfo.InvariantCulture, Constants.CalDavNoObjectReadableFormat, failedObjects));
        }
        var missingObjects = MissingCalendarData(document);
        if (missingObjects > 0)
        {
            _logger.LogWarning(
                "Skipped {Missing} CalDAV items without calendar data from calendar {Key}",
                missingObjects,
                Key);
        }

        _logger.LogInformation("Read {Count} events from CalDAV calendar {Key}", events.Count, Key);
        return new CalendarRead(events, complete && failedObjects == 0 && missingObjects == 0);
    }

    private HttpRequestMessage Request(Uri address, string query)
    {
        var request = new HttpRequestMessage(new HttpMethod(Constants.CalDavReportMethod), address);
        request.Headers.Add(Constants.CalDavDepthHeader, Constants.CalDavDepthValue);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(Constants.CalDavContentType));
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes(username + Constants.BasicCredentialSeparator + password));
        request.Headers.Authorization = new AuthenticationHeaderValue(Constants.BasicScheme, credentials);
        request.Content = new StringContent(query, Encoding.UTF8, Constants.CalDavContentType);
        return request;
    }

    private static XDocument ParseMultistatus(string body)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(body), settings);
        XDocument document;
        try
        {
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException(Constants.CalDavNotACalendarMessage, ex);
        }
        if (document.Root?.Name != Dav + Constants.DavMultistatusElement)
        {
            throw new InvalidDataException(Constants.CalDavNotACalendarMessage);
        }
        return document;
    }

    private static void CheckResponseStatuses(XDocument document)
    {
        foreach (var response in document.Root!.Elements(Dav + Constants.DavResponseElement))
        {
            var code = StatusCode((string?)response.Element(Dav + Constants.DavStatusElement));
            if (code == HttpStatusCode.InsufficientStorage
                || (code is not null && code != HttpStatusCode.OK && !response.Elements(Dav + Constants.DavPropstatElement).Any()))
            {
                throw new InvalidDataException($"The CalDAV server answered {(int)code} for part of the calendar.");
            }
        }
    }

    private static string BuildQuery(Interval window)
    {
        var start = UtcPattern.Format(window.Start);
        var end = UtcPattern.Format(window.End);
        var query = new XElement(CalDav + Constants.CalDavCalendarQueryElement,
            new XAttribute(XNamespace.Xmlns + Constants.CalDavPrefix, CalDav.NamespaceName),
            new XAttribute(XNamespace.Xmlns + Constants.DavPrefix, Dav.NamespaceName),
            new XElement(Dav + Constants.DavPropElement, new XElement(CalDav + Constants.CalDavCalendarDataElement)),
            new XElement(CalDav + Constants.CalDavFilterElement,
                new XElement(CalDav + Constants.CalDavCompFilterElement,
                    new XAttribute(Constants.CalDavNameAttribute, Constants.VCalendarComponent),
                    new XElement(CalDav + Constants.CalDavCompFilterElement,
                        new XAttribute(Constants.CalDavNameAttribute, Constants.VEventComponent),
                        new XElement(CalDav + Constants.CalDavTimeRangeElement,
                            new XAttribute(Constants.CalDavStartAttribute, start),
                            new XAttribute(Constants.CalDavEndAttribute, end))))));
        return query.ToString(SaveOptions.DisableFormatting);
    }

    private static IEnumerable<string> CalendarData(XDocument document) =>
        document.Descendants(Dav + Constants.DavPropstatElement)
            .Where(p => IsOk((string?)p.Element(Dav + Constants.DavStatusElement)))
            .SelectMany(p => p.Descendants(CalDav + Constants.CalDavCalendarDataElement))
            .Select(d => d.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v));

    private static int MissingCalendarData(XDocument document) =>
        document.Descendants(Dav + Constants.DavPropstatElement)
            .SelectMany(p => p.Descendants(CalDav + Constants.CalDavCalendarDataElement)
                .Select(d => IsOk((string?)p.Element(Dav + Constants.DavStatusElement)) && !string.IsNullOrWhiteSpace(d.Value)))
            .Count(read => !read);

    private static bool IsOk(string? status) => StatusCode(status) == HttpStatusCode.OK;

    private static HttpStatusCode? StatusCode(string? status) =>
        int.TryParse(
            status?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault(),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var code)
            ? (HttpStatusCode)code
            : null;
}
