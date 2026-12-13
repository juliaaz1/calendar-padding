using CalendarPadding.Calendars;
using CalendarPadding.Planning;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class FakeWorkCalendar : IWorkCalendar
{
    private readonly List<CalendarEvent> _events = [];
    private int _nextId = 1;

    public string Key => Constants.WorkCalendarKey;

    public List<string> Calls { get; } = [];

    public IReadOnlyList<CalendarEvent> Events => _events;

    public Interval? LastWindow { get; private set; }

    public bool ReadFails { get; set; }

    // The number of reads that work before every later read fails, or null for no limit.
    public int? ReadFailsAfter { get; set; }

    public bool HideBlocks { get; set; }

    public bool Incomplete { get; set; }

    // True to create blocks without the owner stamp, the way a create whose stamp failed leaves them.
    public bool StampFails { get; set; }

    // Gives the error a write throws, by the call text such as "update block1", or null for a write that works.
    public Func<string, Exception?>? FailWrite { get; set; }

    private void ThrowIfFailing(string call)
    {
        if (FailWrite?.Invoke(call) is { } error)
        {
            throw error;
        }
    }

    public void Add(CalendarEvent e) => _events.Add(e);

    public void Remove(string id) => _events.RemoveAll(e => e.Id == id);

    public void Replace(CalendarEvent e)
    {
        Remove(e.Id);
        _events.Add(e);
    }

    public Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct)
    {
        LastWindow = window;
        ReadWindows.Add(window);
        if (ReadFails || ReadWindows.Count > ReadFailsAfter)
        {
            throw new HttpRequestException("secret title Dentist");
        }
        var result = _events
            .Where(e => e.End > window.Start && e.Start < window.End && !(HideBlocks && e.Tag is not null))
            .ToList();
        return Task.FromResult(new CalendarRead(result, !Incomplete));
    }

    public Task CreateBlockAsync(PlannedBlock block, CancellationToken ct)
    {
        var id = "block" + _nextId++;
        Calls.Add("create " + id);
        ThrowIfFailing("create " + id);
        _events.Add(new CalendarEvent(
            Key, id, block.Start, block.End, false, ShowAs.Busy, block.Subject, [Constants.DefaultBlockCategory], null, block.Tag,
            OwnerId: StampFails ? null : id));
        return Task.CompletedTask;
    }

    public Task UpdateBlockAsync(string eventId, PlannedBlock block, CancellationToken ct)
    {
        Calls.Add("update " + eventId);
        ThrowIfFailing("update " + eventId);
        var old = _events.First(e => e.Id == eventId);
        _events.RemoveAll(e => e.Id == eventId);
        _events.Add(old with { Start = block.Start, End = block.End, ShowAs = ShowAs.Busy, Title = block.Subject, Tag = block.Tag });
        return Task.CompletedTask;
    }

    public Task MarkOwnAsync(string eventId, CancellationToken ct)
    {
        Calls.Add("mark " + eventId);
        ThrowIfFailing("mark " + eventId);
        var old = _events.First(e => e.Id == eventId);
        _events.RemoveAll(e => e.Id == eventId);
        _events.Add(old with { OwnerId = eventId });
        return Task.CompletedTask;
    }

    public Task DeleteBlockAsync(string eventId, CancellationToken ct)
    {
        Calls.Add("delete " + eventId);
        ThrowIfFailing("delete " + eventId);
        _events.RemoveAll(e => e.Id == eventId);
        return Task.CompletedTask;
    }

    public List<BlockTag> Lookups { get; } = [];

    public Exception? LookupFailure { get; set; }

    public bool LookupIncomplete { get; set; }

    public List<Interval> ReadWindows { get; } = [];

    public Task<CalendarRead> FindBlocksAsync(BlockTag tag, Interval window, CancellationToken ct)
    {
        Lookups.Add(tag);
        if (LookupFailure is not null)
        {
            throw LookupFailure;
        }
        IReadOnlyList<CalendarEvent> found = _events
            .Where(e => e.Tag == tag && e.End > window.Start && e.Start < window.End && !HideBlocks)
            .ToList();
        return Task.FromResult(new CalendarRead(found, !LookupIncomplete));
    }
}

public sealed class FakeExtraCalendar(string key, IReadOnlyList<CalendarEvent>? events, bool fails = false, bool complete = true) : ICalendarReader
{
    public string Key { get; } = key;

    public Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct) =>
        fails ? throw new InvalidOperationException("secret title Dentist") : Task.FromResult(new CalendarRead(events ?? [], complete));
}

public sealed class TimeoutExtraCalendar(string key) : ICalendarReader
{
    public string Key { get; } = key;

    public Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct) =>
        throw new TaskCanceledException("secret title Dentist");
}

public sealed class CapturingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
{
    public List<string> Messages { get; } = [];

    public List<string> Errors { get; } = [];

    public List<string> Warnings { get; } = [];

    public List<string> Information { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

    public void Log<TState>(
        Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId,
        TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var message = formatter(state, exception) + (exception?.ToString() ?? string.Empty);
        Messages.Add(message);
        if (logLevel >= Microsoft.Extensions.Logging.LogLevel.Error)
        {
            Errors.Add(message);
        }
        else if (logLevel == Microsoft.Extensions.Logging.LogLevel.Warning)
        {
            Warnings.Add(message);
        }
        else if (logLevel == Microsoft.Extensions.Logging.LogLevel.Information)
        {
            Information.Add(message);
        }
    }
}

public sealed class PartialCalendar(string key) : ICalendarReader
{
    public string Key { get; } = key;

    public bool Complete { get; set; }

    public bool Fresh { get; set; } = true;

    public Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct) => Task.FromResult(new CalendarRead([], Complete, Fresh));
}

public sealed class ThrowingCalendar(string key, Exception error) : ICalendarReader
{
    public string Key { get; } = key;

    public Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct) => throw error;
}

public sealed class CapturingLoggerFactory : Microsoft.Extensions.Logging.ILoggerFactory
{
    private readonly CapturingLogger<object> _logger = new();

    public List<string> Warnings => _logger.Warnings;

    public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => _logger;

    public void AddProvider(Microsoft.Extensions.Logging.ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }
}
