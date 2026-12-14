using CalendarPadding.Running;
using CalendarPadding.Tray;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Tests;

public sealed class TrayStatusTests
{
    private const int Pid = 4242;
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 13, 12, 0);

    private static RunStatus Status(
        bool ok = true, string? error = null, int processId = Pid, string[]? needsSignIn = null, CalendarError[]? calendarErrors = null,
        string lastCheck = "2026-12-13T11:58:00Z") =>
        new(lastCheck, ok, 0, 0, 0, error, 5, processId, needsSignIn, null, null, calendarErrors);

    [Fact]
    public void For_NoStatus_SaysWaitingForTheFirstCheck()
    {
        var line = TrayStatus.For(null, null, Pid, Now);

        Assert.Equal("Running. Waiting for the first check.", line.Text);
        Assert.False(line.NeedsAttention);
    }

    [Fact]
    public void For_StatusFromAnotherProcess_IsIgnored()
    {
        var line = TrayStatus.For(Status(ok: false, error: "boom", processId: Pid + 1), null, Pid, Now);

        Assert.Equal("Running. Waiting for the first check.", line.Text);
        Assert.False(line.NeedsAttention);
    }

    [Fact]
    public void For_OkCheck_SaysLastCheckTimeAgo()
    {
        var line = TrayStatus.For(Status(), null, Pid, Now);

        Assert.Equal("Running. Last check 2 minutes ago.", line.Text);
        Assert.False(line.NeedsAttention);
    }

    [Theory]
    [InlineData(30, "less than a minute ago")]
    [InlineData(60, "1 minute ago")]
    [InlineData(59 * 60, "59 minutes ago")]
    [InlineData(3600, "1 hour ago")]
    [InlineData(47 * 3600, "47 hours ago")]
    [InlineData(49 * 3600, "2 days ago")]
    public void View_TimeAgo_UsesTheWindowWording(int seconds, string expected) =>
        Assert.Equal(expected, TrayStatus.TimeAgo(Duration.FromSeconds(seconds)));

    [Fact]
    public void For_ExpiredSignIn_NamesTheCalendar()
    {
        var status = Status(ok: false, calendarErrors: [new CalendarError("work", "...", "expired")]);

        var line = TrayStatus.For(status, null, Pid, Now);

        Assert.Equal("Running. Last check failed: Sign-in expired for your work calendar. Sign in again under Calendars.", line.Text);
        Assert.True(line.NeedsAttention);
    }

    [Fact]
    public void For_FailedCheckWithErrorType_UsesStatusText()
    {
        var line = TrayStatus.For(Status(ok: false, error: "HttpRequestException 503"), null, Pid, Now);

        Assert.Equal("Running. Last check failed: Could not reach the calendar service. It will try again at the next check.", line.Text);
        Assert.True(line.NeedsAttention);
    }

    [Fact]
    public void For_FailedCheckWithoutReason_SaysLastCheckFailed()
    {
        var line = TrayStatus.For(Status(ok: false), null, Pid, Now);

        Assert.Equal("Running. Last check failed.", line.Text);
        Assert.True(line.NeedsAttention);
    }

    [Fact]
    public void For_SettingsProblem_WinsOverTheCheck()
    {
        var line = TrayStatus.For(Status(ok: false, error: "boom"), new SettingsProblem("timeZone is required.", "2026-12-13T11:59:00Z"), Pid, Now);

        Assert.StartsWith("Running. Your saved settings are not in use: ", line.Text);
        Assert.True(line.NeedsAttention);
    }

    [Fact]
    public void For_NeedsSignIn_AsksToSignIn()
    {
        var line = TrayStatus.For(Status(needsSignIn: ["home"]), null, Pid, Now);

        Assert.Equal("Running. Sign in to home under Calendars.", line.Text);
        Assert.True(line.NeedsAttention);
    }

    [Fact]
    public void For_UnparseableLastCheck_SaysWaitingForTheFirstCheck()
    {
        var line = TrayStatus.For(Status(lastCheck: "soon"), null, Pid, Now);

        Assert.Equal("Running. Waiting for the first check.", line.Text);
    }

    [Fact]
    public void Wrap_BreaksAtSpacesWithinTheWidth()
    {
        var text = string.Join(' ', Enumerable.Range(0, 40).Select(i => "word" + i));

        var lines = TrayStatus.Wrap(text, 64);

        Assert.All(lines, line => Assert.True(line.Length <= 64));
        Assert.Equal(text, string.Join(' ', lines));
        var long70 = new string('x', 70);
        Assert.Equal([long70], TrayStatus.Wrap(long70, 64));
    }
}
