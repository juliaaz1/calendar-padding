using CalendarPadding.Auth;
using CalendarPadding.Calendars;
using CalendarPadding.Calendars.CalDav;
using CalendarPadding.Calendars.Google;
using CalendarPadding.Calendars.Graph;
using CalendarPadding.Calendars.Ics;
using CalendarPadding.Security;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class ExtraCalendarWiringTests
{
    private static readonly string EncryptionKey = Convert.ToBase64String(new byte[32]);

    private static PaddingSettings Settings(params ExtraCalendarSettings[] extras) => new()
    {
        Zone = DateTimeZone.Utc,
        ExtraCalendars = extras
    };

    private static readonly ExtraCalendarSettings Outlook = new("out", ExtraCalendarType.Outlook, null, null, null, null);
    private static readonly ExtraCalendarSettings Google = new("goo", ExtraCalendarType.Google, "sample@example.com", null, null, null);
    private static readonly ExtraCalendarSettings CalDav = new("dav", ExtraCalendarType.CalDav, null, "DAV_URL", "DAV_USER", "DAV_PASS");
    private static readonly ExtraCalendarSettings Ics = new("ics", ExtraCalendarType.Ics, null, "ICS_URL", null, null);

    private static readonly Dictionary<string, string> FullEnv = new()
    {
        ["PAD_ENCRYPTION_KEY"] = EncryptionKey,
        ["PAD_MS_CLIENT_ID"] = "sample-ms-id",
        ["PAD_GOOGLE_CLIENT_ID"] = "sample-client-id",
        ["PAD_GOOGLE_CLIENT_SECRET"] = "sample-client-secret",
        ["DAV_URL"] = "https://caldav.example.com/cal/",
        ["DAV_USER"] = "sample-user",
        ["DAV_PASS"] = "sample-pass",
        ["ICS_URL"] = "https://ics.example.com/feed.ics"
    };

    private static IReadOnlyList<ICalendarReader> Create(
        PaddingSettings settings,
        IReadOnlyDictionary<string, string> env,
        HttpMessageHandler? handler = null,
        bool protectionAvailable = false,
        Action<TokenStoreFactory>? seed = null,
        ICollection<string>? needsSignIn = null,
        ILoggerFactory? loggerFactory = null)
    {
        var tokenStores = TestTokenStores.Create(name => env.GetValueOrDefault(name), protectionAvailable);
        seed?.Invoke(tokenStores);
        return ExtraCalendarFactory.Create(
            settings,
            new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, name => env.GetValueOrDefault(name), tokenStores),
            tokenStores,
            handler is null ? new HttpClient() : new HttpClient(handler),
            name => env.GetValueOrDefault(name),
            loggerFactory ?? NullLoggerFactory.Instance,
            needsSignIn);
    }

    private static Func<string, string?> WithKey(string key) => name => name switch
    {
        "PAD_MS_CLIENT_ID" => "sample-ms-id",
        "PAD_ENCRYPTION_KEY" => key,
        _ => null
    };

    private static MicrosoftSignIn SignIn(Func<string, string?> getEnv, bool protectionAvailable) =>
        new(NullLogger<MicrosoftSignIn>.Instance, getEnv, TestTokenStores.Create(getEnv, protectionAvailable));

    [Fact]
    public void Factory_BuildsOneReaderPerExtraCalendar()
    {
        var readers = Create(Settings(Outlook, Google, CalDav, Ics), FullEnv, protectionAvailable: true, seed: SignInBoth);

        Assert.Equal(["out", "goo", "dav", "ics"], readers.Select(r => r.Key));
        Assert.IsType<GraphCalendar>(readers[0]);
        Assert.IsType<GoogleCalendarReader>(readers[1]);
        Assert.IsType<CalDavReader>(readers[2]);
        Assert.IsType<ThrottledCalendarReader>(readers[3]);
    }

    private static void SignInOutlook(TokenStoreFactory tokenStores) =>
        tokenStores.Open(Constants.TokenFilePrefix + "out").Write(
            System.Text.Encoding.UTF8.GetBytes("""{"Account":{"id-environment-realm":{"username":"sample"}}}"""));

    private static void SignInGoogle(TokenStoreFactory tokenStores) =>
        GoogleSignIn.CreateDataStore(tokenStores, NullLogger.Instance)
            .Save("goo", new GoogleToken { AccessToken = "sample-access", RefreshToken = "sample-refresh" });

    private static void SignInBoth(TokenStoreFactory tokenStores)
    {
        SignInOutlook(tokenStores);
        SignInGoogle(tokenStores);
    }

    [Fact]
    public void Factory_UnsignedGoogleAndOutlook_AreSkippedWithWarningAndListed()
    {
        var logger = new CapturingLoggerFactory();
        var skipped = new List<string>();

        var readers = Create(Settings(Outlook, Google, Ics), FullEnv, protectionAvailable: true, needsSignIn: skipped, loggerFactory: logger);

        Assert.Equal(["ics"], readers.Select(r => r.Key));
        Assert.Equal(["out", "goo"], skipped);
        Assert.Contains(logger.Warnings, m => m.Contains("sign-in out"));
        Assert.Contains(logger.Warnings, m => m.Contains("sign-in goo"));
        Assert.Equal(2, logger.Warnings.Count);
    }

    [Fact]
    public void Factory_TokenAppears_NextBuildIncludesTheCalendar()
    {
        var stores = new FakeTokenStores();
        var env = new Dictionary<string, string>(FullEnv);
        TokenStoreFactory Stores() => TestTokenStores.Create(name => env.GetValueOrDefault(name), true, stores);
        IReadOnlyList<ICalendarReader> Build(List<string> skipped)
        {
            var tokenStores = Stores();
            return ExtraCalendarFactory.Create(
                Settings(Outlook, Google),
                new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, name => env.GetValueOrDefault(name), tokenStores),
                tokenStores, new HttpClient(), name => env.GetValueOrDefault(name), NullLoggerFactory.Instance, skipped);
        }

        var first = new List<string>();
        Assert.Empty(Build(first));
        SignInBoth(Stores());
        var second = new List<string>();

        Assert.Equal(["out", "goo"], Build(second).Select(r => r.Key));
        Assert.Equal(["out", "goo"], first);
        Assert.Empty(second);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(System.Security.Cryptography.CryptographicException))]
    public void Factory_UnreadableSignIn_CalendarIsBuiltNotSkipped(Type errorType)
    {
        var stores = new FakeTokenStores { ReadError = (Exception)Activator.CreateInstance(errorType)! };
        var env = new Dictionary<string, string>(FullEnv);
        var tokenStores = TestTokenStores.Create(name => env.GetValueOrDefault(name), true, stores);
        var skipped = new List<string>();

        var readers = ExtraCalendarFactory.Create(
            Settings(Outlook, Google),
            new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, name => env.GetValueOrDefault(name), tokenStores),
            tokenStores, new HttpClient(), name => env.GetValueOrDefault(name), NullLoggerFactory.Instance, skipped);

        Assert.Equal(["out", "goo"], readers.Select(r => r.Key));
        Assert.Empty(skipped);
    }

    [Fact]
    public void Factory_EmptyMicrosoftCacheAfterSignOut_CountsAsUnsigned()
    {
        var skipped = new List<string>();

        var readers = Create(
            Settings(Outlook), FullEnv, protectionAvailable: true, needsSignIn: skipped,
            seed: s => s.Open(Constants.TokenFilePrefix + "out").Write(System.Text.Encoding.UTF8.GetBytes("""{"Account":{}}""")));

        Assert.Empty(readers);
        Assert.Equal(["out"], skipped);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("""{"Account":""")]
    public void Factory_MicrosoftCacheNotJson_CountsAsUnsigned(string content)
    {
        var logger = new CapturingLoggerFactory();
        var skipped = new List<string>();

        var readers = Create(
            Settings(Outlook), FullEnv, protectionAvailable: true, needsSignIn: skipped, loggerFactory: logger,
            seed: s => s.Open(Constants.TokenFilePrefix + "out").Write(System.Text.Encoding.UTF8.GetBytes(content)));

        Assert.Empty(readers);
        Assert.Equal(["out"], skipped);
        Assert.Contains(logger.Warnings, m => m.Contains("sign-in out"));
    }

    private static SignInCheck Check(FakeTokenStores stores)
    {
        var env = new Dictionary<string, string>(FullEnv);
        var tokenStores = TestTokenStores.Create(name => env.GetValueOrDefault(name), true, stores);
        return new SignInCheck(
            _ => new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, name => env.GetValueOrDefault(name), tokenStores),
            tokenStores,
            NullLoggerFactory.Instance);
    }

    private static TokenStoreFactory StoresFor(FakeTokenStores stores) =>
        TestTokenStores.Create(name => FullEnv.GetValueOrDefault(name), true, stores);

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(System.Security.Cryptography.CryptographicException))]
    public void SignInCheck_ReadError_IsNotSignedIn(Type errorType)
    {
        var stores = new FakeTokenStores { ReadError = (Exception)Activator.CreateInstance(errorType)! };
        var check = Check(stores);
        var settings = Settings(Outlook, Google);

        Assert.False(check.IsSignedIn(settings, "out"));
        Assert.False(check.IsSignedIn(settings, "goo"));
    }

    [Fact]
    public void SignInCheck_SignInPresent_IsSignedIn()
    {
        var stores = new FakeTokenStores();
        SignInBoth(StoresFor(stores));
        var check = Check(stores);
        var settings = Settings(Outlook, Google, Ics);

        Assert.True(check.IsSignedIn(settings, "out"));
        Assert.True(check.IsSignedIn(settings, "goo"));
        Assert.False(check.IsSignedIn(settings, "ics"));
        Assert.False(check.IsSignedIn(settings, "missing"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{"Account":{}}""")]
    [InlineData("not json")]
    public void SignInCheck_MicrosoftSignInAbsent_IsNotSignedIn(string? content)
    {
        var stores = new FakeTokenStores();
        if (content is not null)
        {
            StoresFor(stores).Open(Constants.TokenFilePrefix + "out").Write(System.Text.Encoding.UTF8.GetBytes(content));
        }

        Assert.False(Check(stores).IsSignedIn(Settings(Outlook), "out"));
    }

    [Fact]
    public void Factory_NoExtraCalendars_ReturnsEmpty()
    {
        Assert.Empty(Create(Settings(), new Dictionary<string, string>()));
    }

    [Fact]
    public void Factory_MissingEnvVar_FailsNamingTheVariable()
    {
        var env = new Dictionary<string, string>(FullEnv);
        env.Remove("DAV_PASS");
        env.Remove("ICS_URL");
        env.Remove("PAD_GOOGLE_CLIENT_SECRET");
        env["DAV_USER"] = "secret-value-user";

        var ex = Assert.Throws<SettingsException>(() => Create(Settings(Google, CalDav, Ics), env));

        var text = string.Join("\n", ex.Errors);
        Assert.Contains("DAV_PASS", text);
        Assert.Contains("ICS_URL", text);
        Assert.Contains("PAD_GOOGLE_CLIENT_SECRET", text);
        Assert.DoesNotContain("PAD_GOOGLE_CLIENT_ID", text);
        Assert.DoesNotContain("secret-value-user", text);
    }

    [Fact]
    public void Factory_GoogleIdFromConnectionAndSecretFromStore_BuildsReader()
    {
        var dataDir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));
        var raw = (Func<string, string?>)(name => name switch { "PAD_ENCRYPTION_KEY" => EncryptionKey, "PAD_DATA_DIR" => dataDir, _ => null });
        var tokenStores = TestTokenStores.Create(raw, protectionAvailable: false);
        var secrets = new GoogleClientSecretStore(tokenStores);
        secrets.Write("stored-secret");
        SignInBoth(tokenStores);
        var getEnv = EffectiveEnvironment.WithGoogleSecret(
            EffectiveEnvironment.Create(raw, new ConnectionSettings(null, null, "connection-client-id")), secrets);

        var readers = ExtraCalendarFactory.Create(
            Settings(Google),
            new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, getEnv, tokenStores),
            tokenStores,
            new HttpClient(),
            getEnv,
            NullLoggerFactory.Instance);

        Assert.IsType<GoogleCalendarReader>(Assert.Single(readers));
        if (Directory.Exists(dataDir))
        {
            Directory.Delete(dataDir, recursive: true);
        }
    }

    [Fact]
    public void Factory_GoogleVariablesNotRequiredWithoutGoogleCalendar()
    {
        var env = new Dictionary<string, string>(FullEnv);
        env.Remove("PAD_GOOGLE_CLIENT_ID");
        env.Remove("PAD_GOOGLE_CLIENT_SECRET");

        var readers = Create(Settings(Ics), env);

        Assert.Single(readers);
    }

    [Fact]
    public void Factory_OutlookMissingClientId_FailsNamingTheVariable()
    {
        var env = new Dictionary<string, string>(FullEnv);
        env.Remove("PAD_MS_CLIENT_ID");

        var ex = Assert.Throws<SettingsException>(() => Create(Settings(Outlook), env));

        Assert.Contains("PAD_MS_CLIENT_ID", string.Join("; ", ex.Errors));
    }

    [Theory]
    [InlineData("http://caldav.example.com/cal/")]
    [InlineData("webcal://caldav.example.com/cal/")]
    public void Factory_CalDavUrlNotHttps_FailsNamingTheVariable(string url)
    {
        var env = new Dictionary<string, string>(FullEnv) { ["DAV_URL"] = url };

        var ex = Assert.Throws<SettingsException>(() => Create(Settings(CalDav), env));

        var error = Assert.Single(ex.Errors);
        Assert.Contains("DAV_URL", error);
        Assert.Contains("https://", error);
        Assert.DoesNotContain("caldav.example.com", error);
    }

    [Fact]
    public void Factory_MissingVariableMessage_NamesTheCalendar()
    {
        var env = new Dictionary<string, string>(FullEnv);
        env.Remove("ICS_URL");

        var ex = Assert.Throws<SettingsException>(() => Create(Settings(Ics), env));

        Assert.Contains("'ics'", Assert.Single(ex.Errors));
    }

    [Fact]
    public void CheckEnvironment_WithoutProtection_ReportsMissingClientIdAndBadKey()
    {
        var errors = SignIn(_ => null, protectionAvailable: false).CheckEnvironment();
        Assert.Equal(2, errors.Count);
        Assert.Contains("PAD_MS_CLIENT_ID", errors[0]);
        Assert.Contains("PAD_ENCRYPTION_KEY", errors[1]);

        var shortKey = SignIn(WithKey(Convert.ToBase64String(new byte[8])), protectionAvailable: false).CheckEnvironment();
        Assert.Contains("PAD_ENCRYPTION_KEY", Assert.Single(shortKey));
        Assert.DoesNotContain(Convert.ToBase64String(new byte[8]), shortKey[0]);

        Assert.Empty(SignIn(WithKey(EncryptionKey), protectionAvailable: false).CheckEnvironment());
    }

    [Fact]
    public void CheckEnvironment_WithProtection_NeedsNoKey()
    {
        var errors = SignIn(_ => null, protectionAvailable: true).CheckEnvironment();
        Assert.Contains("PAD_MS_CLIENT_ID", Assert.Single(errors));

        Assert.Empty(SignIn(name => name == "PAD_MS_CLIENT_ID" ? "sample-ms-id" : null, protectionAvailable: true).CheckEnvironment());
        Assert.Empty(SignIn(WithKey("not base64!"), protectionAvailable: true).CheckEnvironment());
    }

    [Fact]
    public void CheckEnvironment_ForcedKeyMode_NeedsTheKeyEvenWithProtection()
    {
        var errors = SignIn(name => name switch
        {
            "PAD_MS_CLIENT_ID" => "sample-ms-id",
            "PAD_TOKEN_PROTECTION" => "key",
            _ => null
        }, protectionAvailable: true).CheckEnvironment();

        Assert.Contains("PAD_ENCRYPTION_KEY", Assert.Single(errors));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Factory_GoogleAndOutlookWithoutKey_NeedTheKeyOnlyWithoutProtection(bool protectionAvailable)
    {
        var env = new Dictionary<string, string>(FullEnv);
        env.Remove("PAD_ENCRYPTION_KEY");

        if (protectionAvailable)
        {
            Assert.Equal(["out", "goo"], Create(Settings(Outlook, Google), env, protectionAvailable: true, seed: SignInBoth).Select(r => r.Key));
        }
        else
        {
            var ex = Assert.Throws<SettingsException>(() => Create(Settings(Outlook, Google), env));
            Assert.Contains("PAD_ENCRYPTION_KEY", Assert.Single(ex.Errors));
        }
    }

    [Fact]
    public void Factory_GoogleWithoutCalendarId_DefaultsToPrimary()
    {
        Assert.Equal("primary", ExtraCalendarFactory.ResolveGoogleCalendarId(Google with { CalendarId = null }));
        Assert.Equal("primary", ExtraCalendarFactory.ResolveGoogleCalendarId(Google with { CalendarId = " " }));
        Assert.Equal("sample@example.com", ExtraCalendarFactory.ResolveGoogleCalendarId(Google));
    }

    [Fact]
    public async Task Factory_PassesEmailToCalDavAndIcsReaders()
    {
        const string declined =
            "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//example.com//test//EN\r\nBEGIN:VEVENT\r\nUID:d-1@example.com\r\n"
            + "DTSTAMP:20261101T000000Z\r\nDTSTART:20261209T150000Z\r\nDTEND:20261209T160000Z\r\nORGANIZER:mailto:host@example.com\r\n"
            + "ATTENDEE;PARTSTAT=DECLINED:mailto:me@example.com\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var handler = new FakeHttpHandler((request, _) => request.Method == HttpMethod.Get
            ? FakeResponse.Ok(declined)
            : new FakeResponse((System.Net.HttpStatusCode)207,
                "<D:multistatus xmlns:D=\"DAV:\" xmlns:C=\"urn:ietf:params:xml:ns:caldav\"><D:response><D:href>/x.ics</D:href>"
                + $"<D:propstat><D:prop><C:calendar-data>{declined}</C:calendar-data></D:prop><D:status>HTTP/1.1 200 OK</D:status></D:propstat></D:response></D:multistatus>"));
        var readers = Create(Settings(CalDav with { Email = "me@example.com" }, Ics with { Email = "me@example.com" }), FullEnv, handler);
        var window = new Interval(Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0));

        foreach (var reader in readers)
        {
            var read = await reader.ReadAsync(window, CancellationToken.None);
            Assert.Equal(Planning.ShowAs.Free, Assert.Single(read.Events).ShowAs);
        }
    }

    [Theory]
    [InlineData("http://ics.example.com/feed.ics")]
    [InlineData("ftp://ics.example.com/feed.ics")]
    public void Factory_IcsUrlNotHttps_FailsNamingTheVariable(string url)
    {
        var env = new Dictionary<string, string>(FullEnv) { ["ICS_URL"] = url };

        var ex = Assert.Throws<SettingsException>(() => Create(Settings(Ics), env));

        var error = Assert.Single(ex.Errors);
        Assert.Contains("ICS_URL", error);
        Assert.Contains("'ics'", error);
        Assert.Contains("https://", error);
        Assert.DoesNotContain("ics.example.com", error);
    }

    [Theory]
    [InlineData("webcal://ics.example.com/feed.ics?k=1", "https://ics.example.com/feed.ics?k=1")]
    [InlineData("WEBCAL://ics.example.com:8443/feed.ics", "https://ics.example.com:8443/feed.ics")]
    [InlineData("https://ics.example.com/feed.ics", "https://ics.example.com/feed.ics")]
    public async Task Factory_IcsWebcalUrl_ReadsOverHttps(string url, string expected)
    {
        var env = new Dictionary<string, string>(FullEnv) { ["ICS_URL"] = url };
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok("BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//example.com//test//EN\r\nEND:VCALENDAR\r\n"));
        var reader = Assert.Single(Create(Settings(Ics), env, handler));

        await reader.ReadAsync(new Interval(Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0)), CancellationToken.None);

        Assert.Equal(expected, Assert.Single(handler.Requests).Url.ToString());
    }

    [Fact]
    public void Factory_CalDavUsernameWithColon_FailsNamingTheVariable()
    {
        var env = new Dictionary<string, string>(FullEnv) { ["DAV_USER"] = "secret:user" };

        var ex = Assert.Throws<SettingsException>(() => Create(Settings(CalDav), env));

        var error = Assert.Single(ex.Errors);
        Assert.Contains("DAV_USER", error);
        Assert.Contains("'dav'", error);
        Assert.DoesNotContain("secret", error);
    }
}
