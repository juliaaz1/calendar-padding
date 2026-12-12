using CalendarPadding.Calendars.Google;
using CalendarPadding.Security;

namespace CalendarPadding.Tests;

public sealed class SettableTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

// Fires every timer after a few milliseconds, whatever its due time.
public sealed class HurriedTime : TimeProvider
{
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        System.CreateTimer(callback, state, TimeSpan.FromMilliseconds(50), Timeout.InfiniteTimeSpan);
}

public sealed class GoogleSetup
{
    public const string CalendarKey = "gcal";
    public static readonly DateTimeOffset Now = new(2026, 12, 11, 18, 0, 0, TimeSpan.Zero);

    public FakeTokenStores Stores { get; } = new();

    public SettableTime Time { get; } = new(Now);

    public List<TimeSpan> Delays { get; } = [];

    public FakeHttpHandler TokenHandler { get; set; } = new((_, _) => FakeResponse.Ok(
        """{"access_token":"sample-new-access","expires_in":3599,"scope":"https://www.googleapis.com/auth/calendar.events.readonly","token_type":"Bearer"}"""));

    public GoogleTokenDataStore Store => new("unused", Stores.Open);

    public void Save(GoogleToken token) => Store.Save(CalendarKey, token);

    public void SaveFresh() => Save(new GoogleToken
    {
        AccessToken = "sample-access",
        RefreshToken = "sample-refresh",
        ExpiresInSeconds = 3600,
        IssuedUtc = Now.UtcDateTime
    });

    public HttpClient Client(FakeHttpHandler calendarHandler)
    {
        var tokens = new GoogleTokenClient(
            GoogleTokenClient.CreateHttpClient(TokenHandler, Time, Delay, TimeSpan.FromSeconds(Constants.GraphAttemptTimeoutSeconds)),
            new GoogleApp("sample-id", "sample-secret"),
            Time);
        var credential = new StoredGoogleCredential(CalendarKey, Store, tokens, Time);
        return GoogleCalendarReader.CreateHttpClient(
            credential, calendarHandler, Time, Delay, TimeSpan.FromSeconds(Constants.GraphAttemptTimeoutSeconds));
    }

    private Task Delay(TimeSpan wait, CancellationToken ct)
    {
        Delays.Add(wait);
        return Task.CompletedTask;
    }
}
