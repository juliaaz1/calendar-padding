using System.Text;
using System.Text.Json;
using CalendarPadding.Calendars.Google;
using CalendarPadding.Security;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;

namespace CalendarPadding.Tests;

// Saved Google sign-ins written by earlier versions, which used the Google .NET client library (Google.Apis.Auth 1.78).
public sealed class GoogleTokenFormatTests
{
    // Captured from the earlier version: GoogleAuthorizationCodeFlow.ExchangeCodeForTokenAsync for the key "gcal" saved
    // through GoogleTokenDataStore, with a fake token endpoint, on a machine in Pacific time.
    private const string SavedByEarlierVersion =
        """{"access_token":"sample-access-1","token_type":"Bearer","expires_in":3599,"refresh_token":"sample-refresh-1","scope":"https://www.googleapis.com/auth/calendar.events.readonly","Issued":"2026-12-11T10:15:05.946-08:00","IssuedUtc":"2026-12-11T18:15:05.946Z"}""";

    // Captured the same way after GoogleAuthorizationCodeFlow.RefreshTokenAsync, which keeps the refresh token.
    private const string RefreshedByEarlierVersion =
        """{"access_token":"sample-access-2","token_type":"Bearer","expires_in":3599,"refresh_token":"sample-refresh-1","scope":"https://www.googleapis.com/auth/calendar.events.readonly","Issued":"2026-12-11T10:15:05.956-08:00","IssuedUtc":"2026-12-11T18:15:05.956Z"}""";

    // The token store item the earlier version used for the key "gcal".
    private const string ItemForGcal = "google-d7c7ab059a0e7d9ac147ae6c3ae69f72";

    private static readonly DateTime IssuedUtc = new DateTime(2026, 12, 11, 18, 15, 5, DateTimeKind.Utc).AddMilliseconds(946);

    private static GoogleTokenDataStore StoreWith(FakeTokenStores stores, string json)
    {
        stores.Open(ItemForGcal);
        stores.Stores[ItemForGcal].Data = Encoding.UTF8.GetBytes(json);
        return new GoogleTokenDataStore("unused", stores.Open);
    }

    [Fact]
    public void EarlierVersionFile_LoadsEveryField()
    {
        var store = StoreWith(new FakeTokenStores(), SavedByEarlierVersion);

        var token = store.Load("gcal")!;

        Assert.Equal("sample-access-1", token.AccessToken);
        Assert.Equal("Bearer", token.TokenType);
        Assert.Equal(3599, token.ExpiresInSeconds);
        Assert.Equal("sample-refresh-1", token.RefreshToken);
        Assert.Equal("https://www.googleapis.com/auth/calendar.events.readonly", token.Scope);
        Assert.Null(token.IdToken);
        Assert.Equal(IssuedUtc, token.IssuedAtUtc());
        Assert.Equal(DateTimeKind.Utc, token.IssuedAtUtc()!.Value.Kind);
        Assert.Equal(IssuedUtc, store.IssuedUtc("gcal"));
        Assert.True(store.HasToken("gcal"));
        Assert.False(store.LacksToken("gcal"));
    }

    [Fact]
    public void EarlierVersionRefreshedFile_Loads()
    {
        var token = StoreWith(new FakeTokenStores(), RefreshedByEarlierVersion).Load("gcal")!;

        Assert.Equal("sample-access-2", token.AccessToken);
        Assert.Equal("sample-refresh-1", token.RefreshToken);
        Assert.Equal(IssuedUtc.AddMilliseconds(10), token.IssuedAtUtc());
    }

    [Theory]
    [InlineData("""{"access_token":"a","expires_in":3599,"Issued":"2026-12-11T10:15:05.946-08:00"}""")]
    [InlineData("""{"access_token":"a","expires_in":"3599","IssuedUtc":"2026-12-11T18:15:05.946Z","id_token":"sample-id-token","extra":[1]}""")]
    [InlineData("""{"access_token":"a","expires_in":3599,"Issued":"2026-12-11T10:15:05.946-08:00","IssuedUtc":"2026-12-11T18:15:05.946"}""")]
    [InlineData("""{"access_token":"a","expires_in":3599,"IssuedUtc":"2026-12-11T18:15:05.9460000Z"}""")]
    public void OtherShapesOfTheIssueTime_GiveTheSameTime(string json)
    {
        var token = GoogleToken.FromJson(Encoding.UTF8.GetBytes(json));

        Assert.Equal(IssuedUtc, token.IssuedAtUtc());
        Assert.Equal(3599, token.ExpiresInSeconds);
    }

    [Fact]
    public void NewWrites_UseTheEarlierFieldNamesOrderAndTimeForm()
    {
        var stores = new FakeTokenStores();
        var store = StoreWith(stores, SavedByEarlierVersion);

        store.Save("gcal", store.Load("gcal")!);

        var written = JsonDocument.Parse(stores.Stores[ItemForGcal].Data!).RootElement;
        var earlier = JsonDocument.Parse(SavedByEarlierVersion).RootElement;
        Assert.Equal(
            earlier.EnumerateObject().Select(p => p.Name),
            written.EnumerateObject().Select(p => p.Name));
        Assert.Equal("2026-12-11T18:15:05.946Z", written.GetProperty("IssuedUtc").GetString());
        Assert.Equal(IssuedUtc, DateTimeOffset.Parse(written.GetProperty("Issued").GetString()!).UtcDateTime);
        Assert.Equal(3599, written.GetProperty("expires_in").GetInt64());
        Assert.Single(stores.Stores);
    }

    [Fact]
    public void NewWrite_OfANewToken_HasTheEarlierFieldNames()
    {
        var token = new GoogleToken { AccessToken = "a", TokenType = "Bearer", ExpiresInSeconds = 3599, RefreshToken = "r", Scope = "s" };
        token.SetIssued(IssuedUtc);

        var json = Encoding.UTF8.GetString(token.ToJson());

        Assert.StartsWith("""{"access_token":"a","token_type":"Bearer","expires_in":3599,"refresh_token":"r","scope":"s","Issued":"2026-12-11T""", json);
        Assert.EndsWith(""","IssuedUtc":"2026-12-11T18:15:05.946Z"}""", json);
    }

    [Fact]
    public async Task EarlierVersionFile_ReadsACalendarWithItsAccessToken_ThenRefreshesNearExpiry()
    {
        var setup = new GoogleSetup();
        StoreWith(setup.Stores, SavedByEarlierVersion);
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok("""{"items":[]}"""));
        setup.Time.Now = new DateTimeOffset(IssuedUtc).AddMinutes(30);
        var reader = new GoogleCalendarReader(
            "gcal", setup.Client(handler), "primary", DateTimeZone.Utc, NullLogger<GoogleCalendarReader>.Instance);
        var window = new Interval(Instant.FromUtc(2026, 12, 11, 0, 0), Instant.FromUtc(2026, 12, 12, 0, 0));

        await reader.ReadAsync(window, CancellationToken.None);
        setup.Time.Now = new DateTimeOffset(IssuedUtc).AddMinutes(56);
        await reader.ReadAsync(window, CancellationToken.None);

        Assert.Equal(["Bearer sample-access-1"], handler.Requests[0].Headers["Authorization"]);
        Assert.Equal(["Bearer sample-new-access"], handler.Requests[1].Headers["Authorization"]);
        Assert.Contains("refresh_token=sample-refresh-1", Assert.Single(setup.TokenHandler.Requests).Body);
        var saved = setup.Store.Load("gcal")!;
        Assert.Equal("sample-refresh-1", saved.RefreshToken);
        Assert.Equal(setup.Time.Now.UtcDateTime, saved.IssuedAtUtc());
    }
}
