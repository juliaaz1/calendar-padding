using CalendarPadding.Calendars;
using CalendarPadding.Calendars.Graph;
using CalendarPadding.Planning;
using CalendarPadding.Running;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using NodaTime.Testing;
using NodaTime.Text;

namespace CalendarPadding.Tests;

public sealed class PaddingRunnerTests
{
    private static readonly DateTimeZone Chicago = DateTimeZoneProviders.Tzdb["America/Chicago"];
    private static readonly LocalDateTimePattern LocalPattern = LocalDateTimePattern.CreateWithInvariantCulture("yyyy-MM-dd HH:mm");

    private static Instant Local(string value) =>
        LocalPattern.Parse(value).Value.InZoneLeniently(Chicago).ToInstant();

    private static readonly FakeClock Clock = new(Local("2026-12-07 08:00"));

    private static PaddingSettings Settings() =>
        new()
        {
            Zone = Chicago,
            Rules = [new PaddingRule("Gym", null, null, 30, 30, "Travel", "Travel")]
        };

    private static CalendarEvent Event(string id, string start, string end, string title, string calendar = "work", BlockTag? tag = null) =>
        new(calendar, id, Local(start), Local(end), false, ShowAs.Busy, title, [], null, tag);

    private static CalendarEvent Gym(string id = "gym", string start = "2026-12-08 18:00", string end = "2026-12-08 19:00") =>
        Event(id, start, end, "Gym");

    private static PaddingRunner Runner(FakeWorkCalendar work, StringWriter output, params ICalendarReader[] extras) =>
        new(work, extras, Settings(), Clock, NullLogger<PaddingRunner>.Instance, output);

    [Fact]
    public async Task RunOnce_GymEvent_CreatesTwoBlocks()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());

        var result = await Runner(work, new StringWriter()).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 0, false, null), result);
        Assert.Equal(2, work.Events.Count(e => e.Tag is not null));
    }

    [Fact]
    public async Task RunOnce_SecondRun_NoChanges()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var runner = Runner(work, new StringWriter());
        await runner.RunOnceAsync(false, CancellationToken.None);

        var second = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
    }

    [Fact]
    public async Task RunOnce_SourceMoved_UpdatesBlocks()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var runner = Runner(work, new StringWriter());
        await runner.RunOnceAsync(false, CancellationToken.None);
        work.Replace(Gym(start: "2026-12-09 18:00", end: "2026-12-09 19:00"));

        var result = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 2, 0, false, null), result);
    }

    [Fact]
    public async Task RunOnce_BlockSetToFree_PutsItBack()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var runner = Runner(work, new StringWriter());
        await runner.RunOnceAsync(false, CancellationToken.None);
        var block = work.Events.First(e => e.Tag is not null);
        work.Replace(block with { ShowAs = ShowAs.Free });
        work.Calls.Clear();

        var result = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 1, 0, false, null), result);
        Assert.Equal(["update " + block.Id], work.Calls);
        Assert.Equal(ShowAs.Busy, work.Events.Single(e => e.Id == block.Id).ShowAs);
    }

    [Fact]
    public async Task RunOnce_SourceDeleted_DeletesBlocks()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var runner = Runner(work, new StringWriter());
        await runner.RunOnceAsync(false, CancellationToken.None);
        work.Remove("gym");

        var result = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 2, false, null), result);
        Assert.Empty(work.Events);
    }

    [Fact]
    public async Task RunOnce_ExtraCalendarReadFails_PadsTheRestAndReportsTheError()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var extra = new FakeExtraCalendar("personal", null, fails: true);

        var result = await Runner(work, new StringWriter(), extra).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 0, false, null), result with { CalendarErrors = null });
        Assert.Equal([new CalendarError("personal", nameof(InvalidOperationException))], result.CalendarErrors!);
    }

    [Fact]
    public async Task RunOnce_ExtraCalendarReadFails_KeepsItsBlocksAndDayFullBlocks()
    {
        var work = new FakeWorkCalendar();
        work.Add(Meeting("m1", "2026-12-08 09:00", "2026-12-08 10:00"));
        work.Add(Meeting("m2", "2026-12-08 15:00", "2026-12-08 16:00"));
        var personal = new FakeExtraCalendar("personal", [Event("p1", "2026-12-08 11:00", "2026-12-08 12:00", "Dentist", "personal")]);
        await LimitRunner(work, 2, personal).RunOnceAsync(false, CancellationToken.None);
        var before = work.Events.Where(e => e.Tag is not null).ToList();
        work.Add(Gym(start: "2026-12-10 18:00", end: "2026-12-10 19:00"));
        var logger = new CapturingLogger<PaddingRunner>();
        var failing = new PaddingRunner(
            work, [new FakeExtraCalendar("personal", null, fails: true)], LimitSettings(), Clock, logger, new StringWriter());

        var result = await failing.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(5, before.Count);
        Assert.Equal(new RunResult(2, 0, 0, false, null), result with { CalendarErrors = null });
        Assert.Equal("personal", Assert.Single(result.CalendarErrors!).Calendar);
        Assert.All(before, b => Assert.Contains(b, work.Events));
        Assert.Contains(logger.Warnings, m => m.Contains("personal") && m.Contains("kept"));
    }

    [Fact]
    public async Task RunOnce_CalendarSkippedUntilSignedIn_KeepsItsBlocks()
    {
        var work = new FakeWorkCalendar();
        var personal = new FakeExtraCalendar("personal", [Event("p1", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist", "personal")]);
        await Runner(work, new StringWriter(), personal).RunOnceAsync(false, CancellationToken.None);
        work.Add(Gym());
        work.Calls.Clear();
        var skipping = new PaddingRunner(
            work, [], Settings(), Clock, NullLogger<PaddingRunner>.Instance, new StringWriter(), skippedCalendars: ["personal"]);

        var result = await skipping.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 0, false, null), result);
        Assert.All(work.Calls, c => Assert.StartsWith("create", c));
        Assert.Single(work.Events, e => e.Tag?.SourceCalendarKey == "personal");
    }

    [Fact]
    public async Task RunOnce_CalendarRemovedFromSettings_RemovesItsBlocks()
    {
        var work = new FakeWorkCalendar();
        var personal = new FakeExtraCalendar("personal", [Event("p1", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist", "personal")]);
        await Runner(work, new StringWriter(), personal).RunOnceAsync(false, CancellationToken.None);

        var result = await Runner(work, new StringWriter()).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 1, false, null), result);
        Assert.DoesNotContain(work.Events, e => e.Tag?.SourceCalendarKey == "personal");
    }

    [Fact]
    public async Task RunOnce_WorkCalendarReadFails_WritesNothing()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var runner = Runner(work, new StringWriter());
        await runner.RunOnceAsync(false, CancellationToken.None);
        work.Remove("gym");
        work.Calls.Clear();
        work.ReadFails = true;

        var result = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.True(result.Skipped);
        Assert.Empty(work.Calls);
        Assert.Equal(2, work.Events.Count(e => e.Tag is not null));
    }

    [Fact]
    public async Task RunOnce_SameBlockReadTwice_KeepsItAndDryRunWorks()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var runner = Runner(work, new StringWriter());
        await runner.RunOnceAsync(false, CancellationToken.None);
        work.Add(work.Events.First(e => e.Tag is not null));
        work.Calls.Clear();

        var dryRun = await runner.RunOnceAsync(true, CancellationToken.None);
        var result = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false, null), dryRun);
        Assert.Equal(new RunResult(0, 0, 0, false, null), result);
        Assert.Empty(work.Calls);
    }

    [Fact]
    public async Task RunOnce_ExtraCalendarTimesOut_LogsCalendarKey()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var logger = new CapturingLogger<PaddingRunner>();
        var runner = new PaddingRunner(work, [new TimeoutExtraCalendar("personal")], Settings(), Clock, logger, new StringWriter());

        var result = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.False(result.Skipped);
        Assert.Equal(2, result.Created);
        Assert.Contains(logger.Messages, m => m.Contains("personal") && m.Contains(nameof(TaskCanceledException)));
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Dentist"));
    }

    [Fact]
    public async Task RunOnce_GraphErrorOnRead_LogsStatusAndCodeOnly()
    {
        var work = new FakeWorkCalendar();
        var logger = new CapturingLogger<PaddingRunner>();
        var error = new CalendarPadding.Calendars.Graph.ODataError
        {
            ResponseStatusCode = 403,
            Error = new CalendarPadding.Calendars.Graph.MainError { Code = "ErrorAccessDenied", Message = "secret body Dentist" }
        };
        var runner = new PaddingRunner(work, [new ThrowingCalendar("personal", error)], Settings(), Clock, logger, new StringWriter());

        var result = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.False(result.Skipped);
        Assert.Contains(logger.Messages, m => m.Contains("personal") && m.Contains("403") && m.Contains("ErrorAccessDenied"));
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Dentist"));
    }

    [Fact]
    public async Task RunOnce_ExtraCalendarEvents_AreMirrored()
    {
        var work = new FakeWorkCalendar();
        var extra = new FakeExtraCalendar("personal", [Event("p1", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist", "personal")]);

        var result = await Runner(work, new StringWriter(), extra).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(1, result.Created);
    }

    [Fact]
    public async Task RunOnce_IncompleteRead_KeepsThatCalendarsBlocksAndStillWritesOthers()
    {
        var work = new FakeWorkCalendar();
        var personal = new FakeExtraCalendar("personal", [Event("p1", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist", "personal")]);
        var family = new FakeExtraCalendar("family", [Event("f1", "2026-12-09 10:00", "2026-12-09 11:00", "Recital", "family")]);
        await Runner(work, new StringWriter(), personal, family).RunOnceAsync(false, CancellationToken.None);
        work.Add(Gym());
        var logger = new CapturingLogger<PaddingRunner>();
        var partial = new FakeExtraCalendar("personal", [], complete: false);
        var emptied = new FakeExtraCalendar("family", []);
        var runner = new PaddingRunner(work, [partial, emptied], Settings(), Clock, logger, new StringWriter());

        var dryRun = await runner.RunOnceAsync(true, CancellationToken.None);
        var result = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 1, false, null), dryRun);
        Assert.Equal(new RunResult(2, 0, 1, false, null), result);
        Assert.Contains(work.Events, e => e.Tag?.SourceCalendarKey == "personal");
        Assert.DoesNotContain(work.Events, e => e.Tag?.SourceCalendarKey == "family");
        Assert.Equal(2, logger.Messages.Count(m => m.Contains("personal") && m.Contains("kept")));
    }

    [Theory]
    [InlineData("""{"value":[null]}""")]
    [InlineData("""{"value":[5]}""")]
    [InlineData("""{"value":["p1"]}""")]
    [InlineData("""{"value":null}""")]
    [InlineData("""{"value":"x"}""")]
    [InlineData("{}")]
    public async Task RunOnce_OutlookPageWithItemThatIsNotAnEvent_KeepsExistingBlocks(string secondPage)
    {
        var work = new FakeWorkCalendar();
        var body = """{"value":[{"id":"p1","subject":"Dentist","showAs":"busy","start":{"dateTime":"2026-12-08T16:00:00","timeZone":"UTC"},"end":{"dateTime":"2026-12-08T17:00:00","timeZone":"UTC"}}]}""";
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(body));
        var outlook = new GraphCalendar(
            "personal", new GraphClient(new HttpClient(handler)), Settings(), NullLogger<GraphCalendar>.Instance);
        var first = await Runner(work, new StringWriter(), outlook).RunOnceAsync(false, CancellationToken.None);
        var callsBefore = work.Calls.Count;
        body = secondPage;

        var second = await Runner(work, new StringWriter(), outlook).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(1, first.Created);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
        Assert.Equal(callsBefore, work.Calls.Count);
        Assert.Single(work.Events, e => e.Tag?.SourceCalendarKey == "personal");
    }

    [Theory]
    [InlineData("5")]
    [InlineData("\"2026-12-08T16:00:00\"")]
    [InlineData("{\"dateTime\":7,\"timeZone\":\"UTC\"}")]
    public async Task RunOnce_OutlookEventTurnsUnreadable_KeepsItsBlocks(string start)
    {
        var work = new FakeWorkCalendar();
        var body = """{"value":[{"id":"p1","subject":"Dentist","showAs":"busy","start":{"dateTime":"2026-12-08T16:00:00","timeZone":"UTC"},"end":{"dateTime":"2026-12-08T17:00:00","timeZone":"UTC"}}]}""";
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(body));
        var outlook = new GraphCalendar(
            "personal", new GraphClient(new HttpClient(handler)), Settings(), NullLogger<GraphCalendar>.Instance);
        var first = await Runner(work, new StringWriter(), outlook).RunOnceAsync(false, CancellationToken.None);
        body = body.Replace("{\"dateTime\":\"2026-12-08T16:00:00\",\"timeZone\":\"UTC\"}", start);

        var second = await Runner(work, new StringWriter(), outlook).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(1, first.Created);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
        Assert.Single(work.Events, e => e.Tag?.SourceCalendarKey == "personal");
    }

    [Fact]
    public async Task RunPoll_OutlookWorkPageNotRead_WritesNothing()
    {
        var logger = new CapturingLogger<PaddingRunner>();
        const string firstPage = """{"value":[{"id":"gym","subject":"Gym","showAs":"busy","start":{"dateTime":"2026-12-09T00:00:00","timeZone":"UTC"},"end":{"dateTime":"2026-12-09T01:00:00","timeZone":"UTC"}}],"@odata.nextLink":"https://graph.microsoft.com/v1.0/me/calendarView?page=2"}""";
        var handler = new FakeHttpHandler((request, _) =>
            FakeResponse.Ok(request.RequestUri!.Query.Contains("page=2", StringComparison.Ordinal) ? "{}" : firstPage));
        var outlook = new GraphCalendar(
            Constants.WorkCalendarKey, new GraphClient(new HttpClient(handler)), Settings(), NullLogger<GraphCalendar>.Instance);
        var runner = new PaddingRunner(outlook, [], Settings(), Clock, logger, new StringWriter());

        var first = await runner.RunPollAsync(CancellationToken.None);
        var second = await runner.RunPollAsync(CancellationToken.None);

        Assert.True(first.Skipped);
        Assert.True(second.Skipped);
        Assert.Equal(4, handler.Requests.Count);
        Assert.All(handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
        Assert.Equal(2, logger.Messages.Count);
        Assert.All(logger.Messages, m => Assert.Contains("'work' was not read completely", m));
    }

    [Fact]
    public async Task RunOnce_WorkReadIncomplete_WritesNoKeepFreeBlocks()
    {
        var work = new FakeWorkCalendar();
        await KeepFreeRunner(work, LunchRule()).RunOnceAsync(false, CancellationToken.None);
        var before = KeepFreeBlocks(work);
        var callsBefore = work.Calls.Count;
        work.HideBlocks = true;
        work.Incomplete = true;

        var result = await KeepFreeRunner(work, LunchRule()).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(3, before.Count);
        Assert.True(result.Skipped);
        Assert.Equal(callsBefore, work.Calls.Count);
        Assert.Equal(before, KeepFreeBlocks(work));
    }

    [Fact]
    public async Task RunOnce_WorkReadIncomplete_WritesNoDayFullBlocks()
    {
        var work = new FakeWorkCalendar();
        work.Add(Meeting("m1", "2026-12-08 09:00", "2026-12-08 10:00"));
        work.Add(Meeting("m2", "2026-12-08 15:00", "2026-12-08 16:00"));
        await LimitRunner(work).RunOnceAsync(false, CancellationToken.None);
        var before = DayFullBlocks(work);
        var callsBefore = work.Calls.Count;
        work.HideBlocks = true;
        work.Incomplete = true;

        var result = await LimitRunner(work).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(3, before.Count);
        Assert.True(result.Skipped);
        Assert.Equal(callsBefore, work.Calls.Count);
        Assert.Equal(before, DayFullBlocks(work));
    }

    [Fact]
    public async Task RunOnce_WorkReadIncompleteDryRun_ListsNothing()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        work.Incomplete = true;
        var output = new StringWriter();

        var result = await Runner(work, output).RunOnceAsync(true, CancellationToken.None);

        Assert.True(result.Skipped);
        Assert.Empty(output.ToString());
        Assert.Empty(work.Calls);
    }

    [Fact]
    public async Task RunPoll_ReadIncompleteManyPollsInARow_LogsErrorUntilAReadIsComplete()
    {
        var logger = new CapturingLogger<PaddingRunner>();
        var personal = new PartialCalendar("personal");
        var runner = new PaddingRunner(new FakeWorkCalendar(), [personal], Settings(), Clock, logger, new StringWriter());

        for (var poll = 1; poll < Constants.IncompleteReadErrorPolls; poll++)
        {
            await runner.RunPollAsync(CancellationToken.None);
        }
        Assert.Empty(logger.Errors);
        await runner.RunPollAsync(CancellationToken.None);
        await runner.RunPollAsync(CancellationToken.None);
        var errors = logger.Errors.ToList();
        personal.Complete = true;
        await runner.RunPollAsync(CancellationToken.None);
        personal.Complete = false;
        for (var poll = 1; poll < Constants.IncompleteReadErrorPolls; poll++)
        {
            await runner.RunPollAsync(CancellationToken.None);
        }

        Assert.Equal(2, errors.Count);
        Assert.All(errors, e => Assert.Contains("personal", e));
        Assert.All(errors, e => Assert.Contains("not being removed", e));
        Assert.Equal(errors, logger.Errors);
    }

    [Fact]
    public async Task RunPoll_IncompleteReadGivenAgainFromAnEarlierRead_CountsOnce()
    {
        var logger = new CapturingLogger<PaddingRunner>();
        var personal = new PartialCalendar("personal");
        var runner = new PaddingRunner(new FakeWorkCalendar(), [personal], Settings(), Clock, logger, new StringWriter());

        await runner.RunPollAsync(CancellationToken.None);
        personal.Fresh = false;
        for (var poll = 0; poll < Constants.IncompleteReadErrorPolls * 2; poll++)
        {
            await runner.RunPollAsync(CancellationToken.None);
        }
        Assert.Empty(logger.Errors);
        personal.Fresh = true;
        for (var poll = 1; poll < Constants.IncompleteReadErrorPolls - 1; poll++)
        {
            await runner.RunPollAsync(CancellationToken.None);
        }
        Assert.Empty(logger.Errors);
        await runner.RunPollAsync(CancellationToken.None);

        Assert.Single(logger.Errors);
        Assert.Contains($"for {Constants.IncompleteReadErrorPolls} reads in a row", logger.Errors[0]);
    }

    [Fact]
    public async Task RunOnce_DryRun_WritesLinesAndMakesNoCalls()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var output = new StringWriter();

        var result = await Runner(work, output).RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(2, result.Created);
        Assert.Empty(work.Calls);
        Assert.Contains("create Travel 2026-12-08 17:30 to 18:00", output.ToString());
        Assert.Contains("create Travel 2026-12-08 19:00 to 19:30", output.ToString());
    }

    [Fact]
    public async Task DryRunOutput_NeverContainsSourceTitles()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        work.Add(Event("d", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist"));
        var output = new StringWriter();
        var runner = Runner(work, output);

        await runner.RunOnceAsync(true, CancellationToken.None);
        await runner.RemoveAllAsync(true, CancellationToken.None);

        Assert.DoesNotContain("Dentist", output.ToString());
        Assert.DoesNotContain("Gym", output.ToString());
    }

    [Fact]
    public async Task RunOnce_NeverWritesUntaggedEvents()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        work.Add(Event("keep", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist"));
        var runner = Runner(work, new StringWriter());
        await runner.RunOnceAsync(false, CancellationToken.None);
        work.Remove("gym");
        await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.DoesNotContain(work.Calls, c => c.EndsWith(" keep") || c.EndsWith(" gym"));
        Assert.All(work.Calls.Where(c => !c.StartsWith("create")), c => Assert.StartsWith("block", c.Split(' ')[1]));
        Assert.Contains(work.Events, e => e.Id == "keep");
    }

    [Fact]
    public async Task RunOnce_ReadsWindowAroundHorizon()
    {
        var work = new FakeWorkCalendar();

        await Runner(work, new StringWriter()).RunOnceAsync(false, CancellationToken.None);

        var now = Clock.GetCurrentInstant();
        Assert.Equal(now - Duration.FromDays(1), work.LastWindow!.Value.Start);
        Assert.Equal(now + Duration.FromDays(Settings().HorizonDays + 1), work.LastWindow!.Value.End);
    }

    [Fact]
    public async Task RemoveAll_DeletesOnlyTaggedEvents()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var runner = Runner(work, new StringWriter());
        await runner.RunOnceAsync(false, CancellationToken.None);
        work.Calls.Clear();

        var result = await runner.RemoveAllAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 2, false, null), result);
        Assert.False(result.SomeMayRemain);
        Assert.Equal(["gym"], work.Events.Select(e => e.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemoveAll_IncompleteRead_DeletesWhatItFoundAndSaysSomeMayRemain(bool dryRun)
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        await Runner(work, new StringWriter()).RunOnceAsync(false, CancellationToken.None);
        work.Calls.Clear();
        work.Incomplete = true;
        var logger = new CapturingLogger<PaddingRunner>();

        var result = await new PaddingRunner(work, [], Settings(), Clock, logger, new StringWriter())
            .RemoveAllAsync(dryRun, CancellationToken.None);

        Assert.Equal(2, result.Deleted);
        Assert.True(result.SomeMayRemain);
        Assert.Equal(dryRun ? 3 : 1, work.Events.Count);
        Assert.Contains("Remove-all read the work calendar incompletely; some blocks may remain", logger.Warnings);
    }

    [Fact]
    public async Task RemoveAll_DryRun_MakesNoCalls()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var runner = Runner(work, new StringWriter());
        await runner.RunOnceAsync(false, CancellationToken.None);
        work.Calls.Clear();
        var output = new StringWriter();

        var result = await Runner(work, output).RemoveAllAsync(true, CancellationToken.None);

        Assert.Equal(2, result.Deleted);
        Assert.Empty(work.Calls);
        Assert.Contains("delete Travel", output.ToString());
    }

    private static List<CalendarEvent> ManyGyms(int count) =>
        Enumerable.Range(0, count)
            .Select(i => new LocalDate(2026, 12, 8).PlusDays(i / 12).At(new LocalTime(i % 12 * 2, 0)))
            .Select((start, i) => Gym("gym" + i, LocalPattern.Format(start), LocalPattern.Format(start.PlusHours(1))))
            .ToList();

    [Fact]
    public async Task RunOnce_LargeFirstRun_WritesEveryBlock()
    {
        var work = new FakeWorkCalendar();
        ManyGyms(300).ForEach(work.Add);

        var result = await Runner(work, new StringWriter()).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(600, 0, 0, false, null), result);
        Assert.Equal(600, work.Calls.Count);
    }

    private const string RepeatMessage = "Blocks created on the last run were not found again; stopping to avoid duplicates. If you deleted them yourself, restart calendar padding (Stop, then Start in the settings window).";

    [Fact]
    public async Task RunPoll_BlocksFoundAgain_KeepsRunning()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var runner = Runner(work, new StringWriter());

        var first = await runner.RunPollAsync(CancellationToken.None);
        var second = await runner.RunPollAsync(CancellationToken.None);
        var third = await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 0, false, null), first);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
        Assert.Equal(new RunResult(0, 0, 0, false, null), third);
    }

    [Fact]
    public async Task RunPoll_CreatedBlocksNeverFoundAgain_StopsCreatingThemOnSecondRepeat()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var logger = new CapturingLogger<PaddingRunner>();
        var runner = new PaddingRunner(work, [], Settings(), Clock, logger, new StringWriter());
        await runner.RunPollAsync(CancellationToken.None);
        work.HideBlocks = true;

        var second = await runner.RunPollAsync(CancellationToken.None);
        work.Calls.Clear();
        var third = await runner.RunPollAsync(CancellationToken.None);
        var fourth = await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 0, false, null), second);
        Assert.Contains(logger.Messages, m => m.Contains("2 blocks"));
        Assert.Equal(new RunResult(0, 0, 0, false, null), third);
        Assert.Equal(new RunResult(0, 0, 0, false, null), fourth);
        Assert.Equal(2, logger.Warnings.Count(m => m.Contains("not created again")));
        Assert.Empty(work.Calls);
        Assert.Equal(4, work.Events.Count(e => e.Tag is not null));
    }

    [Fact]
    public async Task RunPoll_BlockDeletedTwice_IsNotCreatedAgainAndOtherBlocksStillChange()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var logger = new CapturingLogger<PaddingRunner>();
        var runner = new PaddingRunner(work, [], Settings(), Clock, logger, new StringWriter());
        await runner.RunPollAsync(CancellationToken.None);
        work.Remove(work.Events.First(e => e.Tag?.Side == BlockSide.Before).Id);
        await runner.RunPollAsync(CancellationToken.None);
        work.Remove(work.Events.First(e => e.Tag?.Side == BlockSide.Before).Id);
        work.Calls.Clear();

        var third = await runner.RunPollAsync(CancellationToken.None);
        work.Add(Gym("gym2", "2026-12-09 18:00", "2026-12-09 19:00"));
        var fourth = await runner.RunPollAsync(CancellationToken.None);
        var fifth = await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false, null), third);
        Assert.Equal(new RunResult(2, 0, 0, false, null), fourth);
        Assert.Equal(new RunResult(0, 0, 0, false, null), fifth);
        Assert.Single(logger.Warnings, m => m.Contains("not created again"));
        Assert.DoesNotContain(work.Events, e => e.Tag == BlockTag.For("work", "gym", BlockSide.Before));
        Assert.Contains(work.Events, e => e.Tag == BlockTag.For("work", "gym", BlockSide.After));
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Gym"));
    }

    [Fact]
    public async Task RunPoll_NewBlockDeletedByHand_IsPutBackWithoutStopping()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var logger = new CapturingLogger<PaddingRunner>();
        var runner = new PaddingRunner(work, [], Settings(), Clock, logger, new StringWriter());
        await runner.RunPollAsync(CancellationToken.None);
        work.Remove(work.Events.First(e => e.Tag is not null).Id);

        var second = await runner.RunPollAsync(CancellationToken.None);
        var third = await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false, null), second);
        Assert.Equal(new RunResult(0, 0, 0, false, null), third);
        Assert.Contains(logger.Messages, m => m.Contains("1 blocks"));
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Gym"));
        Assert.Equal(2, work.Events.Count(e => e.Tag is not null));
    }

    [Fact]
    public async Task RunPoll_AllBlocksVanishFromReads_Stops()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym("gym1"));
        work.Add(Gym("gym2", "2026-12-09 18:00", "2026-12-09 19:00"));
        var runner = Runner(work, new StringWriter());
        await runner.RunPollAsync(CancellationToken.None);
        await runner.RunPollAsync(CancellationToken.None);
        work.HideBlocks = true;
        work.Calls.Clear();

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => runner.RunPollAsync(CancellationToken.None));

        Assert.Equal(RepeatMessage, ex.Message);
        Assert.Empty(work.Calls);
        Assert.Equal(4, work.Events.Count(e => e.Tag is not null));
    }

    [Fact]
    public async Task RunPoll_BlockDeletedAfterARunThatSawIt_IsPutBack()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var runner = Runner(work, new StringWriter());
        await runner.RunPollAsync(CancellationToken.None);
        await runner.RunPollAsync(CancellationToken.None);
        work.Remove(work.Events.First(e => e.Tag is not null).Id);

        var result = await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false, null), result);
    }

    [Fact]
    public async Task RunOnceAndDryRun_IgnoreBlocksCreatedEarlier()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var runner = Runner(work, new StringWriter());
        await runner.RunPollAsync(CancellationToken.None);
        work.HideBlocks = true;

        var dryRun = await runner.RunOnceAsync(true, CancellationToken.None);
        var once = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(2, dryRun.Created);
        Assert.Equal(2, once.Created);
    }

    private static void DropBlockTags(FakeWorkCalendar work)
    {
        foreach (var block in work.Events.Where(e => e.Tag is not null).ToList())
        {
            work.Replace(block with { Tag = null, Categories = [Constants.DefaultBlockCategory] });
        }
    }

    [Fact]
    public async Task RunOnce_BlocksReadBackWithoutTag_AddsNoNewRing()
    {
        var work = new FakeWorkCalendar();
        work.Add(Event("m", "2026-12-08 10:00", "2026-12-08 11:00", "Sync"));
        var settings = new PaddingSettings { Zone = Chicago, DefaultBefore = 10, DefaultAfter = 10 };
        var runner = new PaddingRunner(work, [], settings, Clock, NullLogger<PaddingRunner>.Instance, new StringWriter());
        var first = await runner.RunOnceAsync(false, CancellationToken.None);
        work.Calls.Clear();

        for (var run = 0; run < 4; run++)
        {
            DropBlockTags(work);
            var result = await runner.RunOnceAsync(false, CancellationToken.None);
            Assert.Equal(new RunResult(0, 0, 0, false, null), result);
        }

        Assert.Equal(2, first.Created);
        Assert.Empty(work.Calls);
        Assert.Equal(3, work.Events.Count);
    }

    private const string UntaggedBlocksMessage =
        "Blocks were found on the work calendar without their tag; stopping to avoid duplicates.";

    [Fact]
    public async Task RunOnceDryRunAndPoll_ManyBlocksReadBackWithoutTag_Stop()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym("gym1"));
        work.Add(Gym("gym2", "2026-12-09 18:00", "2026-12-09 19:00"));
        var runner = Runner(work, new StringWriter());
        await runner.RunOnceAsync(false, CancellationToken.None);
        DropBlockTags(work);
        var before = work.Events.ToList();
        work.Calls.Clear();

        var once = await Assert.ThrowsAsync<PaddingConfigurationException>(() => runner.RunOnceAsync(false, CancellationToken.None));
        var dryRun = await Assert.ThrowsAsync<PaddingConfigurationException>(() => runner.RunOnceAsync(true, CancellationToken.None));
        var poll = await Assert.ThrowsAsync<PaddingConfigurationException>(() => runner.RunPollAsync(CancellationToken.None));

        Assert.Equal(UntaggedBlocksMessage, once.Message);
        Assert.Equal(UntaggedBlocksMessage, dryRun.Message);
        Assert.Equal(UntaggedBlocksMessage, poll.Message);
        Assert.Empty(work.Calls);
        Assert.Equal(before, work.Events);
    }

    [Fact]
    public async Task RunOnce_OwnEventsWithBlockCategory_ArePaddedWithoutStopping()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym("gym1") with { Categories = [Constants.DefaultBlockCategory] });
        work.Add(Gym("gym2", "2026-12-09 18:00", "2026-12-09 19:00") with { Categories = [Constants.DefaultBlockCategory] });
        work.Add(Gym("gym3", "2026-12-10 18:00", "2026-12-10 19:00") with { Categories = [Constants.DefaultBlockCategory] });

        var result = await Runner(work, new StringWriter()).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(6, 0, 0, false, null), result);
    }

    private sealed class CopyingFeed(FakeWorkCalendar work) : ICalendarReader
    {
        public string Key => "feed";

        public Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct)
        {
            var copies = work.Events
                .Select(e => e with { CalendarKey = Key, Id = "copy-" + e.Id, Tag = null })
                .ToList();
            return Task.FromResult(new CalendarRead(copies, true));
        }
    }

    private sealed class LaggingFeed(string key) : ICalendarReader
    {
        public string Key { get; } = key;

        public IReadOnlyList<CalendarEvent> Snapshot { get; set; } = [];

        public static IReadOnlyList<CalendarEvent> CopiesOf(FakeWorkCalendar work, string key) =>
            work.Events
                .Select(e => e with { CalendarKey = key, Id = "copy-" + e.Id, Tag = null })
                .ToList();

        public Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct) => Task.FromResult(new CalendarRead(Snapshot, true));
    }

    private const string SelfFeedMessage =
        "Calendar 'feed' seems to contain this work calendar's own blocks. Remove it from extraCalendars.";

    [Fact]
    public async Task RunOnce_FeedCopyingWorkCalendarWithBlocks_StopsWithoutWrites()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym("gym1"));
        work.Add(Gym("gym2", "2026-12-09 18:00", "2026-12-09 19:00"));
        var personal = new FakeExtraCalendar("personal", [Event("p1", "2026-12-09 10:00", "2026-12-09 11:00", "Dentist", "personal")]);
        await Runner(work, new StringWriter(), personal).RunOnceAsync(false, CancellationToken.None);
        var before = work.Events.ToList();
        work.Calls.Clear();
        var output = new StringWriter();
        var runner = Runner(work, output, personal, new CopyingFeed(work));

        var run = await Assert.ThrowsAsync<PaddingConfigurationException>(() => runner.RunOnceAsync(false, CancellationToken.None));
        var dryRun = await Assert.ThrowsAsync<PaddingConfigurationException>(() => runner.RunOnceAsync(true, CancellationToken.None));

        Assert.Equal(SelfFeedMessage, run.Message);
        Assert.Equal(SelfFeedMessage, dryRun.Message);
        Assert.Empty(work.Calls);
        Assert.Empty(output.ToString());
        Assert.Equal(before, work.Events);
    }

    [Fact]
    public async Task RunOnce_FeedOfOwnWorkCalendar_StopsOnceItsBlocksAppear()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym("gym1"));
        work.Add(Gym("gym2", "2026-12-09 18:00", "2026-12-09 19:00"));
        var runner = Runner(work, new StringWriter(), new CopyingFeed(work));

        var first = await runner.RunOnceAsync(false, CancellationToken.None);
        var afterFirst = work.Events.ToList();
        work.Calls.Clear();

        await Assert.ThrowsAsync<PaddingConfigurationException>(() => runner.RunOnceAsync(false, CancellationToken.None));
        Assert.Equal(4, first.Created);
        Assert.Empty(work.Calls);
        Assert.Equal(afterFirst, work.Events);
    }

    [Fact]
    public async Task RunOnce_TwoExactMatchesInExtraCalendar_StillRuns()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym("gym1"));
        work.Add(Gym("gym2", "2026-12-09 18:00", "2026-12-09 19:00"));
        await Runner(work, new StringWriter()).RunOnceAsync(false, CancellationToken.None);
        var personal = new FakeExtraCalendar(
            "personal",
            [Event("p1", "2026-12-08 17:30", "2026-12-08 18:00", "Travel", "personal"),
             Event("p2", "2026-12-09 19:00", "2026-12-09 19:30", "Travel", "personal")]);
        var blocks = work.Events.Where(e => e.Tag is not null).ToList();
        work.Calls.Clear();

        var result = await Runner(work, new StringWriter(), personal).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false, null), result);
        Assert.Empty(work.Calls);
        Assert.Equal(blocks, work.Events.Where(e => e.Tag is not null));
    }

    [Fact]
    public async Task RunOnce_PersonalEventsAtTheTimesOfBeforeBlocks_AreMirroredWithoutStopping()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym("gym1", "2026-12-08 18:00", "2026-12-08 19:00"));
        work.Add(Gym("gym2", "2026-12-09 18:00", "2026-12-09 19:00"));
        work.Add(Gym("gym3", "2026-12-10 18:00", "2026-12-10 19:00"));
        await BeforeOnlyRunner(work).RunOnceAsync(false, CancellationToken.None);
        var commute = new FakeExtraCalendar(
            "personal",
            [Event("c1", "2026-12-08 17:30", "2026-12-08 18:00", "Commute", "personal"),
             Event("c2", "2026-12-09 17:30", "2026-12-09 18:00", "Commute", "personal"),
             Event("c3", "2026-12-10 17:30", "2026-12-10 18:00", "Commute", "personal")]);
        var runner = BeforeOnlyRunner(work, commute);

        var first = await runner.RunOnceAsync(false, CancellationToken.None);
        var second = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.False(first.Skipped);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
        Assert.Equal(3, work.Events.Count(e => e.Tag?.Side == BlockSide.Mirror));
    }

    [Fact]
    public async Task RunPoll_FeedCopyingOneEventAndItsBlocks_WritesNothingAfterFirstPoll()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var runner = Runner(work, new StringWriter(), new CopyingFeed(work));

        var first = await runner.RunPollAsync(CancellationToken.None);
        var afterFirst = work.Events.ToList();
        work.Calls.Clear();
        var second = await runner.RunPollAsync(CancellationToken.None);
        var third = await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal(2, first.Created);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
        Assert.Equal(new RunResult(0, 0, 0, false, null), third);
        Assert.Empty(work.Calls);
        Assert.Equal(afterFirst, work.Events);
    }

    private static List<CalendarEvent> Weekly(string calendar, string idPrefix, string title, int weeks) =>
        Enumerable.Range(0, weeks)
            .Select(w => new LocalDate(2026, 12, 8).PlusWeeks(w))
            .Select(d => Event(
                idPrefix + d.Day, LocalPattern.Format(d.At(new LocalTime(16, 0))),
                LocalPattern.Format(d.At(new LocalTime(17, 0))), title, calendar))
            .ToList();

    [Fact]
    public async Task RunOnce_TwoEventsAtTheSameTimeInOneExtraCalendar_KeepRunning()
    {
        var work = new FakeWorkCalendar();
        var family = new FakeExtraCalendar(
            "family", [.. Weekly("family", "soccer", "Soccer practice", 4), .. Weekly("family", "swim", "Swim practice", 4)]);
        var runner = Runner(work, new StringWriter(), family);
        var first = await runner.RunOnceAsync(false, CancellationToken.None);

        var second = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(8, first.Created);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
    }

    [Fact]
    public async Task RunOnce_SameEventInTwoExtraCalendars_KeepsRunning()
    {
        var work = new FakeWorkCalendar();
        var gmail = new FakeExtraCalendar("gmail", Weekly("gmail", "flight", "Flight", 4));
        var trips = new FakeExtraCalendar("trips", Weekly("trips", "trip-flight", "Flight", 4));
        var runner = Runner(work, new StringWriter(), gmail, trips);
        var first = await runner.RunOnceAsync(false, CancellationToken.None);

        var second = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(8, first.Created);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
    }

    [Fact]
    public async Task RunOnce_FeedCopyingMirrorsWithoutPadding_Stops()
    {
        var work = new FakeWorkCalendar();
        var personal = new FakeExtraCalendar("personal", Weekly("personal", "p", "Dentist", 4));
        var settings = new PaddingSettings { Zone = Chicago };
        await new PaddingRunner(work, [personal], settings, Clock, NullLogger<PaddingRunner>.Instance, new StringWriter())
            .RunOnceAsync(false, CancellationToken.None);
        work.Calls.Clear();
        var runner = new PaddingRunner(
            work, [personal, new CopyingFeed(work)], settings, Clock, NullLogger<PaddingRunner>.Instance, new StringWriter());

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => runner.RunOnceAsync(false, CancellationToken.None));

        Assert.Equal(4, work.Events.Count(e => e.Tag?.Side == BlockSide.Mirror && e.Title == "Busy"));
        Assert.Equal(SelfFeedMessage, ex.Message);
        Assert.Empty(work.Calls);
    }

    [Fact]
    public async Task RunOnce_ExtraEventsMatchingTheirOwnMirrors_KeepRunning()
    {
        var work = new FakeWorkCalendar();
        var personal = new FakeExtraCalendar(
            "personal",
            Enumerable.Range(10, 4)
                .Select(day => Event("p" + day, $"2026-12-{day} 10:00", $"2026-12-{day} 11:00", "Dentist", "personal"))
                .ToList());
        var runner = Runner(work, new StringWriter(), personal);
        var first = await runner.RunOnceAsync(false, CancellationToken.None);

        var second = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(4, first.Created);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
    }

    [Fact]
    public async Task RunOnce_LaggedFeedOfOwnWorkCalendar_StopsInsteadOfCycling()
    {
        var work = new FakeWorkCalendar();
        ManyGyms(4).ForEach(work.Add);
        var feed = new LaggingFeed("feed");
        var runner = Runner(work, new StringWriter(), feed);
        await runner.RunOnceAsync(false, CancellationToken.None);
        var staleCopies = LaggingFeed.CopiesOf(work, feed.Key);
        work.Replace(Gym("gym2", "2026-12-10 04:00", "2026-12-10 05:00"));
        work.Replace(Gym("gym3", "2026-12-10 06:00", "2026-12-10 07:00"));
        var second = await runner.RunOnceAsync(false, CancellationToken.None);
        feed.Snapshot = staleCopies;
        var afterSecond = work.Events.ToList();
        work.Calls.Clear();

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => runner.RunOnceAsync(false, CancellationToken.None));

        Assert.Equal(4, second.Updated);
        Assert.Equal(SelfFeedMessage, ex.Message);
        Assert.Empty(work.Calls);
        Assert.Equal(afterSecond, work.Events);
    }

    private static PaddingSettings LimitSettings(int max = 2) =>
        new()
        {
            Zone = Chicago,
            Rules = [new PaddingRule("Gym", null, null, 30, 30, "Travel", "Travel")],
            DailyLimit = new DailyLimitSettings(
                max, new LocalTime(8, 0), new LocalTime(18, 0), "Fully booked", new EventMatch(null, null, null, true))
        };

    private static CalendarEvent Meeting(string id, string start, string end) =>
        Event(id, start, end, "Sync") with { IsMeeting = true };

    private static PaddingRunner LimitRunner(FakeWorkCalendar work, int max = 2, params ICalendarReader[] extras) =>
        new(work, extras, LimitSettings(max), Clock, NullLogger<PaddingRunner>.Instance, new StringWriter());

    private static List<CalendarEvent> DayFullBlocks(FakeWorkCalendar work) =>
        work.Events.Where(e => e.Tag?.Side == BlockSide.DayFull).OrderBy(e => e.Start).ToList();

    [Fact]
    public async Task RunOnce_DayDropsBelowLimit_DeletesDayFullBlocks()
    {
        var work = new FakeWorkCalendar();
        work.Add(Meeting("m1", "2026-12-08 09:00", "2026-12-08 10:00"));
        work.Add(Meeting("m2", "2026-12-08 13:00", "2026-12-08 14:00"));
        var runner = LimitRunner(work);

        var first = await runner.RunOnceAsync(false, CancellationToken.None);
        var second = await runner.RunOnceAsync(false, CancellationToken.None);
        var blocks = DayFullBlocks(work);
        work.Remove("m2");
        var third = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(3, 0, 0, false, null), first);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
        Assert.Equal(new RunResult(0, 0, 3, false, null), third);
        Assert.Equal(
            [Local("2026-12-08 08:00"), Local("2026-12-08 10:00"), Local("2026-12-08 14:00")],
            blocks.Select(b => b.Start));
        Assert.All(blocks, b => Assert.Equal("Fully booked", b.Title));
        Assert.Empty(DayFullBlocks(work));
    }

    [Fact]
    public async Task RunPoll_DayFullBlocksRemovedThenNeededAgain_AreCreatedWithoutStopping()
    {
        var work = new FakeWorkCalendar();
        work.Add(Meeting("m1", "2026-12-08 09:00", "2026-12-08 10:00"));
        work.Add(Meeting("m2", "2026-12-08 13:00", "2026-12-08 14:00"));
        var runner = LimitRunner(work);

        var first = await runner.RunPollAsync(CancellationToken.None);
        var second = await runner.RunPollAsync(CancellationToken.None);
        work.Remove("m2");
        var removed = await runner.RunPollAsync(CancellationToken.None);
        work.Add(Meeting("m2", "2026-12-08 13:00", "2026-12-08 14:00"));
        var again = await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal(new RunResult(3, 0, 0, false, null), first);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
        Assert.Equal(new RunResult(0, 0, 3, false, null), removed);
        Assert.Equal(new RunResult(3, 0, 0, false, null), again);
        Assert.Equal(3, DayFullBlocks(work).Count);
    }

    [Fact]
    public async Task RunPoll_MirrorsRemovedAfterAnEmptyReadThenNeededAgain_AreCreatedWithoutStopping()
    {
        var work = new FakeWorkCalendar();
        var events = Weekly("personal", "p", "Dentist", 3);
        var personal = new FakeExtraCalendar("personal", events);
        var runner = Runner(work, new StringWriter(), personal);

        var first = await runner.RunPollAsync(CancellationToken.None);
        var second = await runner.RunPollAsync(CancellationToken.None);
        var saved = events.ToList();
        events.Clear();
        var removed = await runner.RunPollAsync(CancellationToken.None);
        events.AddRange(saved);
        var again = await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal(new RunResult(3, 0, 0, false, null), first);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
        Assert.Equal(new RunResult(0, 0, 3, false, null), removed);
        Assert.Equal(new RunResult(3, 0, 0, false, null), again);
    }

    [Fact]
    public async Task RunOnce_ExtraReadIncomplete_KeepsDayFullBlocksAsTheyAre()
    {
        var work = new FakeWorkCalendar();
        work.Add(Meeting("m1", "2026-12-08 09:00", "2026-12-08 10:00"));
        work.Add(Meeting("m2", "2026-12-08 15:00", "2026-12-08 16:00"));
        var personal = new FakeExtraCalendar("personal", [Event("p1", "2026-12-08 11:00", "2026-12-08 12:00", "Dentist", "personal")]);
        await LimitRunner(work, 2, personal).RunOnceAsync(false, CancellationToken.None);
        var before = DayFullBlocks(work);
        var partial = new FakeExtraCalendar("personal", [], complete: false);

        var result = await LimitRunner(work, 2, partial).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(4, before.Count);
        Assert.Equal(new RunResult(0, 0, 0, false, null), result);
        Assert.Equal(before, DayFullBlocks(work));
    }

    [Fact]
    public async Task RunOnce_MeetingMoved_UpdatesDayFullBlocks()
    {
        var work = new FakeWorkCalendar();
        work.Add(Meeting("m1", "2026-12-08 09:00", "2026-12-08 10:00"));
        work.Add(Meeting("m2", "2026-12-08 13:00", "2026-12-08 14:00"));
        var runner = LimitRunner(work);
        await runner.RunOnceAsync(false, CancellationToken.None);
        work.Replace(Meeting("m2", "2026-12-08 15:00", "2026-12-08 16:00"));

        var result = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 2, 0, false, null), result);
        Assert.Equal(
            [Local("2026-12-08 08:00"), Local("2026-12-08 10:00"), Local("2026-12-08 16:00")],
            DayFullBlocks(work).Select(b => b.Start));
        Assert.Equal(Local("2026-12-08 15:00"), DayFullBlocks(work)[1].End);
    }

    [Fact]
    public async Task RemoveAll_DeletesDayFullBlocks()
    {
        var work = new FakeWorkCalendar();
        work.Add(Meeting("m1", "2026-12-08 09:00", "2026-12-08 10:00"));
        work.Add(Meeting("m2", "2026-12-08 13:00", "2026-12-08 14:00"));
        var runner = LimitRunner(work);
        await runner.RunOnceAsync(false, CancellationToken.None);

        var result = await runner.RemoveAllAsync(false, CancellationToken.None);

        Assert.Equal(3, result.Deleted);
        Assert.Equal(["m1", "m2"], work.Events.Select(e => e.Id).Order());
    }

    [Fact]
    public async Task RunOnce_FeedCopyingDayFullBlocks_Stops()
    {
        var work = new FakeWorkCalendar();
        work.Add(Meeting("m1", "2026-12-08 09:00", "2026-12-08 10:00"));
        work.Add(Meeting("m2", "2026-12-09 09:00", "2026-12-09 10:00"));
        await LimitRunner(work, 1).RunOnceAsync(false, CancellationToken.None);
        var copies = DayFullBlocks(work)
            .Select(e => e with { CalendarKey = "feed", Id = "copy-" + e.Id, Tag = null, Title = null })
            .ToList();
        work.Calls.Clear();
        var runner = LimitRunner(work, 1, new FakeExtraCalendar("feed", copies));

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => runner.RunOnceAsync(false, CancellationToken.None));

        Assert.Equal(4, copies.Count);
        Assert.Equal(SelfFeedMessage, ex.Message);
        Assert.Empty(work.Calls);
    }

    [Fact]
    public async Task RunOnce_MidDayTodayAtMax_FillsTodaysRemainingGaps()
    {
        var work = new FakeWorkCalendar();
        work.Add(Meeting("m1", "2026-12-07 09:00", "2026-12-07 10:00"));
        work.Add(Meeting("m2", "2026-12-07 13:00", "2026-12-07 14:00"));
        var runner = new PaddingRunner(
            work, [], LimitSettings(), new FakeClock(Local("2026-12-07 12:00")), NullLogger<PaddingRunner>.Instance, new StringWriter());

        var first = await runner.RunOnceAsync(false, CancellationToken.None);
        var second = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 0, false, null), first);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
        var blocks = DayFullBlocks(work);
        Assert.Equal([Local("2026-12-07 10:00"), Local("2026-12-07 14:00")], blocks.Select(b => b.Start));
        Assert.Equal([Local("2026-12-07 13:00"), Local("2026-12-07 18:00")], blocks.Select(b => b.End));
    }

    [Fact]
    public async Task RunOnce_LateOnFallBackDay_KeepsTodaysBlock()
    {
        var work = new FakeWorkCalendar();
        work.Add(Meeting("m1", "2026-11-01 21:30", "2026-11-01 22:30"));
        var settings = new PaddingSettings
        {
            Zone = Chicago,
            DailyLimit = new DailyLimitSettings(
                1, new LocalTime(0, 0), new LocalTime(23, 59), "Fully booked", new EventMatch(null, null, null, true))
        };
        var runner = new PaddingRunner(
            work, [], settings, new FakeClock(Local("2026-11-01 23:30")), NullLogger<PaddingRunner>.Instance, new StringWriter());

        var first = await runner.RunOnceAsync(false, CancellationToken.None);
        var second = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false, null), first);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
        var block = Assert.Single(DayFullBlocks(work));
        Assert.Equal(Local("2026-11-01 22:30"), block.Start);
        Assert.Equal(Local("2026-11-01 23:59"), block.End);
    }

    private static KeepFreeRule LunchRule(int? minutes = 60) =>
        new(
            minutes is null ? "Focus" : "Lunch",
            new HashSet<IsoDayOfWeek> { IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday },
            minutes is null ? new LocalTime(8, 0) : new LocalTime(11, 30),
            minutes is null ? new LocalTime(18, 0) : new LocalTime(14, 0),
            minutes,
            minutes is null ? new LocalTime(8, 0) : new LocalTime(12, 0));

    private static PaddingRunner KeepFreeRunner(FakeWorkCalendar work, KeepFreeRule rule, params ICalendarReader[] extras) =>
        KeepFreeRunnerAt(Clock, NullLogger<PaddingRunner>.Instance, work, rule, extras);

    private static PaddingRunner KeepFreeRunnerAt(
        IClock clock, Microsoft.Extensions.Logging.ILogger<PaddingRunner> logger, FakeWorkCalendar work, KeepFreeRule rule,
        params ICalendarReader[] extras) =>
        new(
            work,
            extras,
            new PaddingSettings
            {
                Zone = Chicago,
                HorizonDays = 3,
                Rules = [new PaddingRule("Lunch", null, null, 15, 15, "Travel", "Travel")],
                KeepFree = [rule]
            },
            clock,
            logger,
            new StringWriter());

    private static List<CalendarEvent> KeepFreeBlocks(FakeWorkCalendar work) =>
        work.Events.Where(e => e.Tag?.Side == BlockSide.KeepFree).OrderBy(e => e.Start).ToList();

    [Fact]
    public async Task RunOnce_KeepFree_CreatesBlocksAndMovesOnlyWhenAMeetingOverlaps()
    {
        var work = new FakeWorkCalendar();
        var runner = KeepFreeRunner(work, LunchRule());

        var first = await runner.RunOnceAsync(false, CancellationToken.None);
        work.Add(Meeting("m1", "2026-12-08 13:00", "2026-12-08 13:30"));
        var second = await runner.RunOnceAsync(false, CancellationToken.None);
        work.Add(Meeting("m2", "2026-12-08 12:30", "2026-12-08 13:00"));
        var third = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(3, 0, 0, false, null), first);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
        Assert.Equal(new RunResult(0, 1, 0, false, null), third);
        Assert.Equal(
            [Local("2026-12-07 12:00"), Local("2026-12-08 11:30"), Local("2026-12-09 12:00")],
            KeepFreeBlocks(work).Select(b => b.Start));
        Assert.All(KeepFreeBlocks(work), b => Assert.Equal("Lunch", b.Title));
        Assert.DoesNotContain(work.Events, e => e.Tag?.Side is BlockSide.Before or BlockSide.After);
    }

    [Fact]
    public async Task RunOnce_ExtraReadIncomplete_KeepsKeepFreeBlocksAsTheyAre()
    {
        var work = new FakeWorkCalendar();
        var personal = new FakeExtraCalendar("personal", [Event("p1", "2026-12-08 11:00", "2026-12-08 12:00", "Dentist", "personal")]);
        await KeepFreeRunner(work, LunchRule(null), personal).RunOnceAsync(false, CancellationToken.None);
        var before = KeepFreeBlocks(work);
        var partial = new FakeExtraCalendar("personal", [], complete: false);

        var result = await KeepFreeRunner(work, LunchRule(null), partial).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(4, before.Count);
        Assert.Equal(new RunResult(0, 0, 0, false, null), result);
        Assert.Equal(before, KeepFreeBlocks(work));
    }

    [Fact]
    public async Task RemoveAll_DeletesKeepFreeBlocks()
    {
        var work = new FakeWorkCalendar();
        work.Add(Meeting("m1", "2026-12-08 09:00", "2026-12-08 10:00"));
        var runner = KeepFreeRunner(work, LunchRule());
        await runner.RunOnceAsync(false, CancellationToken.None);

        var result = await runner.RemoveAllAsync(false, CancellationToken.None);

        Assert.Equal(3, result.Deleted);
        Assert.Equal(["m1"], work.Events.Select(e => e.Id));
    }

    [Fact]
    public async Task RunOnce_FeedCopyingKeepFreeBlocksWithTheirSubject_Stops()
    {
        var work = new FakeWorkCalendar();
        await KeepFreeRunner(work, LunchRule(null)).RunOnceAsync(false, CancellationToken.None);
        var copies = KeepFreeBlocks(work)
            .Select(e => e with { CalendarKey = "feed", Id = "copy-" + e.Id, Tag = null })
            .ToList();
        work.Calls.Clear();
        var runner = KeepFreeRunner(work, LunchRule(null), new FakeExtraCalendar("feed", copies));

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => runner.RunOnceAsync(false, CancellationToken.None));

        Assert.Equal(3, copies.Count);
        Assert.Equal(SelfFeedMessage, ex.Message);
        Assert.Empty(work.Calls);
    }

    [Fact]
    public async Task RunOnce_PersonalEventsAtKeepFreeTimes_AreMirroredWithoutStopping()
    {
        var work = new FakeWorkCalendar();
        var runner = KeepFreeRunner(work, LunchRule());
        await runner.RunOnceAsync(false, CancellationToken.None);
        var gym = KeepFreeBlocks(work)
            .Select(e => e with { CalendarKey = "home", Id = "gym-" + e.Id, Tag = null, Title = "Gym", Categories = [] })
            .ToList();

        var result = await KeepFreeRunner(work, LunchRule(), new FakeExtraCalendar("home", gym)).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(3, gym.Count);
        Assert.False(result.Skipped);
        Assert.Equal(3, work.Events.Count(e => e.Tag?.Side == BlockSide.Mirror));
        Assert.All(KeepFreeBlocks(work), b => Assert.DoesNotContain(gym, g => g.Start < b.End && b.Start < g.End));
    }

    [Fact]
    public async Task RunOnce_MeetingLandsOnBlockInWindowInProgress_MovesItLaterNotIntoThePast()
    {
        var work = new FakeWorkCalendar();
        await KeepFreeRunner(work, LunchRule()).RunOnceAsync(false, CancellationToken.None);
        var before = KeepFreeBlocks(work).First();
        work.Add(Meeting("m1", "2026-12-07 12:30", "2026-12-07 13:00"));
        var runner = KeepFreeRunnerAt(
            new FakeClock(Local("2026-12-07 12:30")), NullLogger<PaddingRunner>.Instance, work, LunchRule());

        var result = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(Local("2026-12-07 12:00"), before.Start);
        Assert.Equal(new RunResult(0, 1, 0, false, null), result);
        var after = KeepFreeBlocks(work).First();
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(Local("2026-12-07 13:00"), after.Start);
        Assert.Equal(Local("2026-12-07 14:00"), after.End);
    }

    [Fact]
    public async Task RunOnce_KeepFreePlacedWhileItsWindowIsUnderway_StartsOnAWholeMinute()
    {
        var work = new FakeWorkCalendar();
        var clock = new FakeClock(Local("2026-12-07 12:10") + Duration.FromMilliseconds(23_400));
        var runner = KeepFreeRunnerAt(clock, NullLogger<PaddingRunner>.Instance, work, LunchRule());

        var first = await runner.RunOnceAsync(false, CancellationToken.None);
        clock.AdvanceSeconds(20);
        var second = await runner.RunOnceAsync(false, CancellationToken.None);

        var today = KeepFreeBlocks(work).First();
        Assert.Equal(Local("2026-12-07 12:11"), today.Start);
        Assert.Equal(Local("2026-12-07 13:11"), today.End);
        Assert.Equal(3, first.Created);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
    }

    [Fact]
    public async Task RunOnce_MeetingAddedToNoMeetingDay_ChangesOnlyTheBlocksOfThatGap()
    {
        var work = new FakeWorkCalendar();
        work.Add(Meeting("m1", "2026-12-08 10:00", "2026-12-08 11:00"));
        work.Add(Meeting("m2", "2026-12-08 14:00", "2026-12-08 15:00"));
        var runner = KeepFreeRunner(work, LunchRule(null));
        await runner.RunOnceAsync(false, CancellationToken.None);
        var before = KeepFreeBlocks(work);
        work.Add(Meeting("m3", "2026-12-08 08:30", "2026-12-08 09:00"));

        var added = await runner.RunOnceAsync(false, CancellationToken.None);
        var afterAdd = KeepFreeBlocks(work);
        work.Remove("m3");
        var removed = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 1, 0, false, null), added);
        Assert.Equal(
            [Local("2026-12-07 08:00"), Local("2026-12-08 08:00"), Local("2026-12-08 09:00"), Local("2026-12-08 11:00"),
             Local("2026-12-08 15:00"), Local("2026-12-09 08:00")],
            afterAdd.Select(b => b.Start));
        Assert.Contains(before, b => afterAdd.Contains(b) && b.Start == Local("2026-12-08 11:00"));
        Assert.Contains(before, b => afterAdd.Contains(b) && b.Start == Local("2026-12-08 15:00"));
        Assert.Equal(new RunResult(0, 1, 1, false, null), removed);
        Assert.Equal(before.Select(b => (b.Start, b.End)), KeepFreeBlocks(work).Select(b => (b.Start, b.End)));
    }

    [Fact]
    public async Task RunPoll_NoRoomForKeepFree_LogsOnceAcrossPolls()
    {
        var work = new FakeWorkCalendar();
        work.Add(Meeting("m1", "2026-12-08 11:30", "2026-12-08 14:00"));
        var logger = new CapturingLogger<PaddingRunner>();
        var runner = KeepFreeRunnerAt(Clock, logger, work, LunchRule());

        await runner.RunPollAsync(CancellationToken.None);
        await runner.RunPollAsync(CancellationToken.None);

        var message = Assert.Single(logger.Messages, m => m.StartsWith("No room", StringComparison.Ordinal));
        Assert.Equal("No room to keep 60 minutes free for Lunch on 2026-12-08", message);
    }

    private static PaddingSettings BeforeOnly() =>
        new()
        {
            Zone = Chicago,
            Rules = [new PaddingRule("Gym", null, null, 30, 0, "Travel", "Travel")]
        };

    private static CalendarEvent Block(string id, string start, string end, string sourceId, BlockSide side = BlockSide.Before, string calendar = "work") =>
        Event(id, start, end, side == BlockSide.Mirror ? "Busy" : "Travel", tag: BlockTag.For(calendar, sourceId, side)) with { OwnerId = id };

    private static PaddingRunner BeforeOnlyRunner(FakeWorkCalendar work, params ICalendarReader[] extras) =>
        new(work, extras, BeforeOnly(), Clock, NullLogger<PaddingRunner>.Instance, new StringWriter());

    [Theory]
    [InlineData("2026-12-06 07:00", "2026-12-06 07:30")]
    [InlineData("2026-12-06 09:00", "2026-12-06 09:30")]
    [InlineData("2026-11-30 09:00", "2026-11-30 09:30")]
    public async Task RunOnce_EventMovedOutOfThePast_MovesItsBlock(string blockStart, string blockEnd)
    {
        var work = new FakeWorkCalendar();
        work.Add(Block("old", blockStart, blockEnd, "gym"));
        work.Add(Gym(start: "2026-12-08 18:00", end: "2026-12-08 19:00"));

        var result = await BeforeOnlyRunner(work).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 1, 0, false, null), result);
        Assert.Equal(["update old"], work.Calls);
        var block = Assert.Single(work.Events, e => e.Tag is not null);
        Assert.Equal(Local("2026-12-08 17:30"), block.Start);
    }

    [Fact]
    public async Task RunOnce_EventMovedWithCopiesOnOtherDates_MovesTheNewestAndRemovesTheRest()
    {
        var work = new FakeWorkCalendar();
        work.Add(Block("week", "2026-11-30 09:00", "2026-11-30 09:30", "gym"));
        work.Add(Block("yesterday", "2026-12-06 07:00", "2026-12-06 07:30", "gym"));
        work.Add(Block("today", "2026-12-07 06:00", "2026-12-07 06:30", "gym"));
        work.Add(Gym(start: "2026-12-08 18:00", end: "2026-12-08 19:00"));

        var result = await BeforeOnlyRunner(work).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 1, 2, false, null), result);
        Assert.Equal(["delete week", "delete yesterday", "update today"], work.Calls);
        Assert.Single(work.Events, e => e.Tag is not null);
    }

    [Fact]
    public async Task RunOnce_BlockFoundOnAnotherDate_DryRunListsTheMove()
    {
        var work = new FakeWorkCalendar();
        work.Add(Block("week", "2026-11-30 09:00", "2026-11-30 09:30", "gym"));
        work.Add(Block("week2", "2026-11-29 09:00", "2026-11-29 09:30", "gym"));
        work.Add(Gym(start: "2026-12-08 18:00", end: "2026-12-08 19:00"));
        var output = new StringWriter();

        var result = await new PaddingRunner(work, [], BeforeOnly(), Clock, NullLogger<PaddingRunner>.Instance, output)
            .RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(new RunResult(0, 1, 1, false, null), result);
        Assert.Empty(work.Calls);
        Assert.Equal(
            "delete Travel 2026-11-29 09:00 to 09:30" + Environment.NewLine + "update Travel 2026-12-08 17:30 to 18:00" + Environment.NewLine,
            output.ToString());
    }

    [Fact]
    public async Task RunOnce_NoBlockOnAnyDate_CreatesAfterLookingUpItsTag()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());

        var result = await BeforeOnlyRunner(work).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false, null), result);
        Assert.Equal([BlockTag.For("work", "gym", BlockSide.Before)], work.Lookups);
    }

    [Fact]
    public async Task RunOnce_BlocksInPlace_LooksNothingUp()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var runner = BeforeOnlyRunner(work);
        await runner.RunOnceAsync(false, CancellationToken.None);
        work.Lookups.Clear();

        await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Empty(work.Lookups);
    }

    [Fact]
    public async Task RunOnce_EarlierTodayBlockOfADeletedEvent_IsRemoved()
    {
        var work = new FakeWorkCalendar();
        work.Add(Block("old", "2026-12-07 05:30", "2026-12-07 06:00", "gym"));

        var result = await BeforeOnlyRunner(work).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 1, false, null), result);
        Assert.Equal(["delete old"], work.Calls);
    }

    [Fact]
    public async Task RunOnce_EarlierTodayBlockOfAnEventStillThere_IsKept()
    {
        var work = new FakeWorkCalendar();
        work.Add(Block("old", "2026-12-07 05:30", "2026-12-07 06:00", "gym"));
        work.Add(Gym(start: "2026-12-07 06:00", end: "2026-12-07 07:00"));

        var result = await BeforeOnlyRunner(work).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false, null), result);
        Assert.Empty(work.Calls);
    }

    [Fact]
    public async Task RunOnce_EarlierTodayBlockOfAnEventMovedEarlier_IsKept()
    {
        var work = new FakeWorkCalendar();
        work.Add(Block("old", "2026-12-07 05:30", "2026-12-07 06:00", "gym"));
        work.Add(Gym(start: "2026-12-07 04:00", end: "2026-12-07 05:00"));

        var result = await BeforeOnlyRunner(work).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false, null), result);
        Assert.Empty(work.Calls);
    }

    [Fact]
    public async Task RunOnce_YesterdaysBlockOfADeletedEvent_IsKept()
    {
        var work = new FakeWorkCalendar();
        work.Add(Block("old", "2026-12-06 21:30", "2026-12-06 22:00", "gym"));

        var result = await BeforeOnlyRunner(work).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false, null), result);
    }

    [Fact]
    public async Task RunOnce_EarlierTodayMirrorOfAnIncompleteRead_IsKept()
    {
        var work = new FakeWorkCalendar();
        work.Add(Block("mirror", "2026-12-07 05:00", "2026-12-07 06:00", "dentist", BlockSide.Mirror, "home"));
        work.Add(Block("before", "2026-12-07 04:30", "2026-12-07 05:00", "gym-home", BlockSide.Before, "home"));
        var partial = new FakeExtraCalendar("home", [], complete: false);
        var complete = new FakeExtraCalendar("home", []);

        var kept = await BeforeOnlyRunner(work, partial).RunOnceAsync(false, CancellationToken.None);
        var removed = await BeforeOnlyRunner(work, complete).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false, null), kept);
        Assert.Equal(new RunResult(0, 0, 2, false, null), removed);
    }

    [Fact]
    public async Task RunOnce_EventMovedButItsCalendarReadIncomplete_StillMovesAndKeepsOtherBlocks()
    {
        var work = new FakeWorkCalendar();
        work.Add(Block("moved", "2026-12-07 05:30", "2026-12-07 06:00", "g1", BlockSide.Before, "home"));
        work.Add(Block("other", "2026-12-07 04:30", "2026-12-07 05:00", "g2", BlockSide.Before, "home"));
        var partial = new FakeExtraCalendar("home", [Event("g1", "2026-12-08 18:00", "2026-12-08 19:00", "Gym", "home")], complete: false);

        var result = await BeforeOnlyRunner(work, partial).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 1, 0, false, null), result);
        Assert.Contains("update moved", work.Calls);
        Assert.Contains(work.Events, e => e.Id == "other");
    }

    [Fact]
    public async Task RunOnce_ReadFails_KeepsTheReasonOfEachCalendar()
    {
        var work = new FakeWorkCalendar();
        var expired = new ThrowingCalendar(
            "home", new PaddingConfigurationException("The sign-in for 'home' has expired. Run: sign-in home") { SignIn = SignInFailure.Expired });
        var feed = new ThrowingCalendar("feed", new HttpRequestException("secret title Dentist"));

        var result = await Runner(work, new StringWriter(), expired, feed).RunOnceAsync(false, CancellationToken.None);

        Assert.False(result.Skipped);
        Assert.Null(result.SkipReason);
        Assert.Equal(
            [
                new CalendarError("home", "The sign-in for 'home' has expired. Run: sign-in home", "expired"),
                new CalendarError("feed", nameof(HttpRequestException))
            ],
            result.CalendarErrors!);
    }

    [Fact]
    public async Task RunOnce_WorkAndExtraReadsFail_SkipsAndKeepsEachReason()
    {
        var work = new FakeWorkCalendar { ReadFails = true };
        var feed = new ThrowingCalendar("feed", new HttpRequestException("secret title Dentist"));

        var result = await Runner(work, new StringWriter(), feed).RunOnceAsync(false, CancellationToken.None);

        Assert.True(result.Skipped);
        Assert.Equal("Reading calendar 'work' failed", result.SkipReason);
        Assert.Equal(
            [new CalendarError("work", nameof(HttpRequestException)), new CalendarError("feed", nameof(HttpRequestException))],
            result.CalendarErrors!);
    }

    [Fact]
    public async Task RunOnce_TagLookupFails_CreatesAndLogsTheFailureOnce()
    {
        var work = new FakeWorkCalendar { LookupFailure = new HttpRequestException("secret title Dentist") };
        work.Add(Gym());
        var logger = new CapturingLogger<PaddingRunner>();
        var runner = new PaddingRunner(work, [], BeforeOnly(), Clock, logger, new StringWriter());

        var first = await runner.RunPollAsync(CancellationToken.None);
        work.Remove(work.Events.Single(e => e.Tag is not null).Id);
        var second = await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false, null), first);
        Assert.Equal(new RunResult(1, 0, 0, false, null), second);
        var warning = Assert.Single(logger.Warnings, w => w.StartsWith("Looking up blocks", StringComparison.Ordinal));
        Assert.Equal("Looking up blocks on other dates failed, so new blocks are created without moving old ones: HttpRequestException", warning);
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Dentist", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunOnce_TagLookupWorksAgain_LogsTheNextFailure()
    {
        var work = new FakeWorkCalendar { LookupFailure = new HttpRequestException() };
        work.Add(Gym());
        var logger = new CapturingLogger<PaddingRunner>();
        var runner = new PaddingRunner(work, [], BeforeOnly(), Clock, logger, new StringWriter());

        await runner.RunOnceAsync(true, CancellationToken.None);
        work.LookupFailure = null;
        await runner.RunOnceAsync(true, CancellationToken.None);
        work.LookupFailure = new HttpRequestException();
        await runner.RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(2, logger.Warnings.Count(w => w.StartsWith("Looking up blocks", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task RunOnce_TagLookupCancelled_IsNotCaught()
    {
        using var cts = new CancellationTokenSource();
        var work = new FakeWorkCalendar { LookupFailure = new OperationCanceledException() };
        work.Add(Gym());
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => BeforeOnlyRunner(work).RunOnceAsync(false, cts.Token));
    }

    [Fact]
    public async Task RunOnce_TagLookupIncomplete_CreatesInsteadOfMoving()
    {
        var work = new FakeWorkCalendar { LookupIncomplete = true };
        work.Add(Block("week", "2026-11-30 09:00", "2026-11-30 09:30", "gym"));
        work.Add(Gym());
        var logger = new CapturingLogger<PaddingRunner>();

        var result = await new PaddingRunner(work, [], BeforeOnly(), Clock, logger, new StringWriter())
            .RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false, null), result);
        Assert.Contains("Blocks on other dates were not all read, so new blocks are created without moving old ones", logger.Warnings);
    }

    private static FakeWorkCalendar ManyGyms(int count, bool withOldBlocks)
    {
        var work = new FakeWorkCalendar();
        for (var i = 0; i < count; i++)
        {
            var day = 8 + i;
            work.Add(Gym("gym" + i, $"2026-12-{day:00} 18:00", $"2026-12-{day:00} 19:00"));
            if (withOldBlocks)
            {
                work.Add(Block("old" + i, "2026-11-20 09:00", "2026-11-20 09:30", "gym" + i));
            }
        }
        return work;
    }

    [Fact]
    public async Task RunOnce_UpToTheLookupLimit_LooksUpEachTag()
    {
        var work = ManyGyms(Constants.TagLookupLimit, withOldBlocks: true);

        var result = await BeforeOnlyRunner(work).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, Constants.TagLookupLimit, 0, false, null), result);
        Assert.Equal(Constants.TagLookupLimit, work.Lookups.Count);
        Assert.Single(work.ReadWindows);
    }

    [Fact]
    public async Task RunOnce_MoreThanTheLookupLimit_ReadsTheRangeOnceAndMovesTheBlocks()
    {
        var work = ManyGyms(Constants.TagLookupLimit + 1, withOldBlocks: true);

        var result = await BeforeOnlyRunner(work).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, Constants.TagLookupLimit + 1, 0, false, null), result);
        Assert.Empty(work.Lookups);
        Assert.Equal(2, work.ReadWindows.Count);
        Assert.Equal(new Interval(Clock.GetCurrentInstant() - Duration.FromDays(400), Clock.GetCurrentInstant() + Duration.FromDays(730)), work.ReadWindows[1]);
        Assert.All(work.Calls, c => Assert.StartsWith("update old", c));
    }

    [Fact]
    public async Task RunOnce_MoreThanTheLookupLimitWithNothingToMove_CreatesAfterOneRead()
    {
        var work = ManyGyms(Constants.TagLookupLimit + 5, withOldBlocks: false);

        var result = await BeforeOnlyRunner(work).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(Constants.TagLookupLimit + 5, 0, 0, false, null), result);
        Assert.Empty(work.Lookups);
        Assert.Equal(2, work.ReadWindows.Count);
    }

    [Fact]
    public async Task RunOnce_MoreThanTheLookupLimitAndTheRangeReadFails_CreatesAll()
    {
        var work = ManyGyms(Constants.TagLookupLimit + 1, withOldBlocks: true);
        var runner = BeforeOnlyRunner(work);
        work.ReadFailsAfter = 1;

        var result = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(Constants.TagLookupLimit + 1, 0, 0, false, null), result);
    }

    private static ODataError GraphError(System.Net.HttpStatusCode status) =>
        new() { ResponseStatusCode = (int)status, Error = new MainError { Code = "ErrorInvalidRequest", Message = "secret Dentist" } };

    private sealed record Polled(FakeWorkCalendar Work, PaddingRunner Runner);

    private static async Task<Polled> TwoGymsMovedAndOneAdded(CapturingLogger<PaddingRunner> logger)
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym("gym1"));
        work.Add(Gym("gym2", "2026-12-09 18:00", "2026-12-09 19:00"));
        var runner = new PaddingRunner(work, [], BeforeOnly(), Clock, logger, new StringWriter());
        await runner.RunPollAsync(CancellationToken.None);
        work.Replace(Gym("gym1", "2026-12-10 18:00", "2026-12-10 19:00"));
        work.Replace(Gym("gym2", "2026-12-11 18:00", "2026-12-11 19:00"));
        work.Add(Gym("gym3", "2026-12-12 18:00", "2026-12-12 19:00"));
        work.Calls.Clear();
        return new Polled(work, runner);
    }

    [Theory]
    [InlineData(System.Net.HttpStatusCode.BadRequest)]
    [InlineData(System.Net.HttpStatusCode.Forbidden)]
    public async Task RunPoll_GraphRejectsOneUpdate_SkipsItWritesTheRestAndLogsOnce(System.Net.HttpStatusCode status)
    {
        var logger = new CapturingLogger<PaddingRunner>();
        var (work, runner) = await TwoGymsMovedAndOneAdded(logger);
        work.FailWrite = call => call == "update block1" ? GraphError(status) : null;

        var first = await runner.RunPollAsync(CancellationToken.None);
        var second = await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal(new RunResult(1, 1, 0, false, null), first);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
        Assert.Equal(["update block1", "update block2", "create block3", "update block1"], work.Calls);
        var warning = Assert.Single(logger.Warnings, m => m.Contains("rejected"));
        Assert.Contains($"ODataError {(int)status} ErrorInvalidRequest", warning);
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Dentist"));
    }

    [Fact]
    public async Task RunOnce_GraphRejectsADeleteAndACreate_SkipsThemAndWritesTheRest()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym("gym1"));
        work.Add(Gym("gym2", "2026-12-09 18:00", "2026-12-09 19:00"));
        var runner = BeforeOnlyRunner(work);
        await runner.RunOnceAsync(false, CancellationToken.None);
        work.Remove("gym1");
        work.Remove("gym2");
        work.Add(Gym("gym3", "2026-12-12 18:00", "2026-12-12 19:00"));
        work.Add(Gym("gym4", "2026-12-13 18:00", "2026-12-13 19:00"));
        work.FailWrite = call => call switch
        {
            "delete block1" => GraphError(System.Net.HttpStatusCode.Forbidden),
            "create block3" => GraphError(System.Net.HttpStatusCode.BadRequest),
            _ => null
        };
        work.Calls.Clear();

        var result = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 1, false, null), result);
        Assert.Equal(["delete block1", "delete block2", "create block3", "create block4"], work.Calls);
        Assert.Contains(work.Events, e => e.Id == "block1");
    }

    public static TheoryData<Exception> StopTheRun => new()
    {
        GraphError(System.Net.HttpStatusCode.Unauthorized),
        GraphError(System.Net.HttpStatusCode.TooManyRequests),
        GraphError(System.Net.HttpStatusCode.ServiceUnavailable),
        GraphError(System.Net.HttpStatusCode.InternalServerError),
        new HttpRequestException("secret"),
        new TaskCanceledException("secret")
    };

    [Fact]
    public async Task RunOnce_GraphRejectsDeletingARetitledBlock_LogsTheBlockKindAndNotItsTitle()
    {
        var logger = new CapturingLogger<PaddingRunner>();
        var work = new FakeWorkCalendar();
        work.Add(Gym("gym1"));
        var runner = new PaddingRunner(work, [], BeforeOnly(), Clock, logger, new StringWriter());
        await runner.RunOnceAsync(false, CancellationToken.None);
        work.Replace(work.Events.First(e => e.Id == "block1") with { Title = "Call with Dr Lee" });
        work.Remove("gym1");
        work.FailWrite = call => call == "delete block1" ? GraphError(System.Net.HttpStatusCode.Forbidden) : null;

        await runner.RunOnceAsync(false, CancellationToken.None);

        var warning = Assert.Single(logger.Warnings, m => m.Contains("rejected"));
        Assert.Contains(nameof(BlockSide.Before), warning);
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Dr Lee"));
    }

    [Fact]
    public async Task RunPoll_CreateFailsInThePollThatRemovedEveryBlock_NextPollCreatesWithoutStopping()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym("gym1", "2026-12-08 18:00", "2026-12-08 19:00"));
        work.Add(Gym("gym2", "2026-12-09 18:00", "2026-12-09 19:00"));
        work.Add(Gym("gym3", "2026-12-10 18:00", "2026-12-10 19:00"));
        var runner = new PaddingRunner(work, [], BeforeOnly(), Clock, NullLogger<PaddingRunner>.Instance, new StringWriter());
        await runner.RunPollAsync(CancellationToken.None);
        work.Remove("gym1");
        work.Remove("gym2");
        work.Remove("gym3");
        work.Add(Gym("gym4", "2026-12-11 18:00", "2026-12-11 19:00"));
        work.Add(Gym("gym5", "2026-12-12 18:00", "2026-12-12 19:00"));
        work.Add(Gym("gym6", "2026-12-13 18:00", "2026-12-13 19:00"));
        work.FailWrite = call => call.StartsWith("create", StringComparison.Ordinal) ? new HttpRequestException("secret") : null;
        await Assert.ThrowsAsync<HttpRequestException>(() => runner.RunPollAsync(CancellationToken.None));
        work.FailWrite = null;

        var result = await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal(new RunResult(3, 0, 0, false, null), result);
        Assert.Equal(3, work.Events.Count(e => e.Tag is not null));
    }

    [Fact]
    public async Task RunPoll_DeleteFailsInThePollThatRemovedTheOtherBlocks_NextPollCreatesWithoutStopping()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym("gym1", "2026-12-08 18:00", "2026-12-08 19:00"));
        work.Add(Gym("gym2", "2026-12-09 18:00", "2026-12-09 19:00"));
        work.Add(Gym("gym3", "2026-12-10 18:00", "2026-12-10 19:00"));
        work.Add(Gym("gym4", "2026-12-11 18:00", "2026-12-11 19:00"));
        var runner = new PaddingRunner(work, [], BeforeOnly(), Clock, NullLogger<PaddingRunner>.Instance, new StringWriter());
        await runner.RunPollAsync(CancellationToken.None);
        foreach (var id in new[] { "gym1", "gym2", "gym3", "gym4" })
        {
            work.Remove(id);
        }
        work.FailWrite = call => call == "delete block4" ? new HttpRequestException("secret") : null;
        await Assert.ThrowsAsync<HttpRequestException>(() => runner.RunPollAsync(CancellationToken.None));
        work.FailWrite = null;
        work.Remove("block4");
        work.Add(Gym("gym5", "2026-12-12 18:00", "2026-12-12 19:00"));
        work.Add(Gym("gym6", "2026-12-13 18:00", "2026-12-13 19:00"));
        work.Add(Gym("gym7", "2026-12-14 18:00", "2026-12-14 19:00"));

        var result = await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal(new RunResult(3, 0, 0, false, null), result);
    }

    [Theory]
    [MemberData(nameof(StopTheRun))]
    public async Task RunPoll_UpdateFailsForAnotherReason_StopsTheRun(Exception error)
    {
        var logger = new CapturingLogger<PaddingRunner>();
        var (work, runner) = await TwoGymsMovedAndOneAdded(logger);
        work.FailWrite = call => call == "update block1" ? error : null;

        await Assert.ThrowsAnyAsync<Exception>(() => runner.RunPollAsync(CancellationToken.None));

        Assert.Equal(["update block1"], work.Calls);
    }

    [Fact]
    public async Task RunOnce_CreateForbidden_StopsTheRun()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        work.FailWrite = call => call.StartsWith("create", StringComparison.Ordinal) ? GraphError(System.Net.HttpStatusCode.Forbidden) : null;

        await Assert.ThrowsAsync<ODataError>(() => BeforeOnlyRunner(work).RunOnceAsync(false, CancellationToken.None));
    }

    [Fact]
    public async Task RunOnce_BlockTurnedIntoAMeeting_IsNeverWritten()
    {
        var work = new FakeWorkCalendar();
        work.Add(Block("meeting", "2026-12-08 17:30", "2026-12-08 18:00", "gym") with { IsMeeting = true });
        work.Add(Gym(start: "2026-12-09 18:00", end: "2026-12-09 19:00"));
        var runner = BeforeOnlyRunner(work);

        var moved = await runner.RunOnceAsync(false, CancellationToken.None);
        work.Remove("gym");
        var gone = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false, null), moved);
        Assert.Equal(new RunResult(0, 0, 1, false, null), gone);
        Assert.Equal(["create block1", "delete block1"], work.Calls);
        Assert.Contains(work.Events, e => e.Id == "meeting" && e.Start == Local("2026-12-08 17:30"));
    }

    [Fact]
    public async Task RunOnce_RetitledCopyOfABlock_IsLeftAlone()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        work.Add(Block("b-block", "2026-12-08 17:30", "2026-12-08 18:00", "gym"));
        work.Add(Block("a-copy", "2026-12-10 15:00", "2026-12-10 15:30", "gym") with { Title = "Dentist", OwnerId = "b-block" });
        var runner = BeforeOnlyRunner(work);

        var result = await runner.RunOnceAsync(false, CancellationToken.None);
        work.Remove("gym");
        var gone = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false, null), result);
        Assert.Equal(new RunResult(0, 0, 1, false, null), gone);
        Assert.Equal(["delete b-block"], work.Calls);
        Assert.Contains(work.Events, e => e.Id == "a-copy" && e.Title == "Dentist" && e.Start == Local("2026-12-10 15:00"));
    }

    [Fact]
    public async Task RunOnce_CopyOfABlockFarOutOfScope_IsNotMovedInsteadOfCreating()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        work.Add(Block("copy", "2026-08-03 15:00", "2026-08-03 15:30", "gym") with { Title = "Dentist", OwnerId = "deleted-block" });

        var result = await BeforeOnlyRunner(work).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false, null), result);
        Assert.Equal(["create block1"], work.Calls);
        Assert.Contains(work.Events, e => e.Id == "copy" && e.Start == Local("2026-08-03 15:00"));
    }

    [Fact]
    public async Task RemoveAll_LeavesTaggedMeetingsAndCopies()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var runner = BeforeOnlyRunner(work);
        await runner.RunOnceAsync(false, CancellationToken.None);
        work.Add(Block("meeting", "2026-12-09 17:30", "2026-12-09 18:00", "gym2") with { IsMeeting = true });
        work.Add(Block("copy", "2026-12-10 15:00", "2026-12-10 15:30", "gym") with { Title = "Dentist", OwnerId = "block1" });
        work.Calls.Clear();

        var dryRun = await runner.RemoveAllAsync(true, CancellationToken.None);
        var result = await runner.RemoveAllAsync(false, CancellationToken.None);

        Assert.Equal(1, dryRun.Deleted);
        Assert.Equal(1, result.Deleted);
        Assert.Equal(["delete block1"], work.Calls);
        Assert.Equal(["copy", "gym", "meeting"], work.Events.Select(e => e.Id).Order());
    }

    [Fact]
    public async Task RunOnce_BlockWithoutOwnerStamp_IsKeptAndStampedOnce()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        work.Add(Block("old", "2026-12-08 17:30", "2026-12-08 18:00", "gym") with
        {
            OwnerId = null, Categories = [Constants.DefaultBlockCategory]
        });
        var runner = BeforeOnlyRunner(work);

        var dryRun = await runner.RunOnceAsync(true, CancellationToken.None);
        var result = await runner.RunOnceAsync(false, CancellationToken.None);
        var again = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false, null), dryRun);
        Assert.Equal(new RunResult(0, 0, 0, false, null), result);
        Assert.Equal(new RunResult(0, 0, 0, false, null), again);
        Assert.Equal(["mark old"], work.Calls);
        Assert.Equal("old", work.Events.Single(e => e.Tag is not null).OwnerId);
    }

    [Theory]
    [InlineData("Dentist", Constants.DefaultBlockCategory)]
    [InlineData("Travel", "Personal")]
    public async Task RunOnce_TaggedEventWithoutOwnerStampThatDoesNotLookLikeABlock_IsLeftAlone(string title, string category)
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        work.Add(Block("copy", "2026-12-10 15:00", "2026-12-10 15:30", "gym") with
        {
            OwnerId = null, Title = title, Categories = [category]
        });

        var result = await BeforeOnlyRunner(work).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(["create block1"], work.Calls);
        Assert.Equal(1, result.Created);
        Assert.Contains(work.Events, e => e.Id == "copy" && e.Title == title);
    }

    [Fact]
    public async Task RunPoll_CreateWhoseOwnerStampFailed_IsStampedNotCreatedAgain()
    {
        var work = new FakeWorkCalendar { StampFails = true };
        work.Add(Gym());
        var runner = BeforeOnlyRunner(work);

        var first = await runner.RunPollAsync(CancellationToken.None);
        work.StampFails = false;
        var second = await runner.RunPollAsync(CancellationToken.None);
        var third = await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false, null), first);
        Assert.Equal(new RunResult(0, 0, 0, false, null), second);
        Assert.Equal(new RunResult(0, 0, 0, false, null), third);
        Assert.Equal(["create block1", "mark block1"], work.Calls);
        Assert.Single(work.Events, e => e.Tag is not null);
    }
}
