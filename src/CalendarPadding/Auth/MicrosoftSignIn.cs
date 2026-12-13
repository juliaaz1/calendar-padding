using System.Collections.Concurrent;
using System.Text.Json;
using CalendarPadding.Calendars.Graph;
using CalendarPadding.Security;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Client;

namespace CalendarPadding.Auth;

public sealed class MicrosoftSignIn
{
    private readonly ILogger<MicrosoftSignIn> _logger;
    private readonly Func<string, string?> _getEnv;
    private readonly TokenStoreFactory _tokenStores;
    private readonly ConcurrentDictionary<string, ITokenStore> _checkStores = new(StringComparer.Ordinal);

    public MicrosoftSignIn(ILogger<MicrosoftSignIn> logger, Func<string, string?> getEnv, TokenStoreFactory tokenStores)
    {
        _logger = logger;
        _getEnv = getEnv;
        _tokenStores = tokenStores;
    }

    public IReadOnlyList<string> CheckEnvironment()
    {
        var errors = new List<string>();
        if (ConnectionCheck.MicrosoftAppIdMissing(_getEnv))
        {
            errors.Add(ConnectionCheck.Message(MissingConnection.MicrosoftAppId));
        }
        errors.AddRange(_tokenStores.CheckEnvironment());
        return errors;
    }

    // True only when the saved sign-in reads back with no account in it, or not as JSON. False when it can't be read.
    public bool LacksSavedSignIn(string accountKey)
    {
        byte[]? data;
        try
        {
            data = ReadSavedSignIn(accountKey);
        }
        catch (Exception)
        {
            return false;
        }
        return !MsalCacheHasAccount(data);
    }

    // True only when the saved sign-in reads back and holds at least one account. False on any failure.
    public bool HasSavedSignIn(string accountKey)
    {
        try
        {
            return MsalCacheHasAccount(ReadSavedSignIn(accountKey));
        }
        catch (Exception)
        {
            return false;
        }
    }

    // The saved sign-in, or null when there is none or it can't be read.
    public SavedMicrosoftSignIn? ReadSaved(string accountKey)
    {
        try
        {
            return SavedMicrosoftSignIn.Parse(ReadSavedSignIn(accountKey));
        }
        catch (Exception)
        {
            return null;
        }
    }

    // False only when the saved sign-in was made for another app ID or tenant than the ones in use now.
    public bool SavedSignInFits(string accountKey) => ReadSaved(accountKey) is not { } saved || Fits(saved, accountKey);

    // False only when saved was made for another app ID or tenant than the ones in use now for accountKey.
    public bool Fits(SavedMicrosoftSignIn saved, string accountKey) =>
        saved.Fits(_getEnv(Constants.MsClientIdEnv), ResolveTenant(accountKey, _getEnv));

    private byte[]? ReadSavedSignIn(string accountKey) =>
        _checkStores.GetOrAdd(Constants.TokenFilePrefix + accountKey, _tokenStores.Open).Read();

    private static bool MsalCacheHasAccount(byte[]? data)
    {
        if (data is null)
        {
            return false;
        }
        try
        {
            using var document = JsonDocument.Parse(data);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(Constants.MsalAccountSection, out var accounts)
                && accounts.ValueKind == JsonValueKind.Object
                && accounts.EnumerateObject().Any();
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task SignInAsync(string accountKey, bool deviceCode, CancellationToken ct)
    {
        var app = BuildApp(accountKey, _getEnv, _tokenStores, _logger);
        var scopes = ScopesFor(accountKey);
        AuthenticationResult result;
        if (deviceCode)
        {
            result = await app.AcquireTokenWithDeviceCode(scopes, callback =>
            {
                Console.WriteLine(callback.Message);
                return Task.CompletedTask;
            }).ExecuteAsync(ct);
        }
        else
        {
            result = await app.AcquireTokenInteractive(scopes).ExecuteAsync(ct);
        }
        await RemoveOtherAccountsAsync(app, result.Account);
        _logger.LogInformation("Signed in {Calendar}", accountKey);
        Console.WriteLine($"Signed in {accountKey} as {result.Account.Username}.");
    }

    public static async Task RemoveOtherAccountsAsync(IClientApplicationBase app, IAccount kept)
    {
        foreach (var account in await app.GetAccountsAsync())
        {
            if (account.HomeAccountId.Identifier != kept.HomeAccountId.Identifier)
            {
                await app.RemoveAsync(account);
            }
        }
    }

    public IAccessTokenProvider CreateTokenProvider(string accountKey) =>
        new MsalAccessTokenProvider(
            new Lazy<IPublicClientApplication>(() => BuildApp(accountKey, _getEnv, _tokenStores, _logger)),
            ScopesFor(accountKey),
            accountKey,
            () => SavedSignInFits(accountKey));

    public static string ResolveTenant(string accountKey, Func<string, string?> getEnv)
    {
        if (accountKey != Constants.WorkCalendarKey)
        {
            return Constants.ConsumersTenant;
        }
        var tenant = getEnv(Constants.MsTenantEnv);
        return string.IsNullOrWhiteSpace(tenant) ? Constants.DefaultMsTenant : tenant.Trim();
    }

    private static string[] ScopesFor(string accountKey) =>
        [accountKey == Constants.WorkCalendarKey ? Constants.WriteScope : Constants.ReadScope];

    private static IPublicClientApplication BuildApp(
        string accountKey, Func<string, string?> getEnv, TokenStoreFactory tokenStores, ILogger logger)
    {
        var clientId = getEnv(Constants.MsClientIdEnv);
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new PaddingConfigurationException($"Environment variable {Constants.MsClientIdEnv} is not set.");
        }
        var app = PublicClientApplicationBuilder.Create(clientId)
            .WithAuthority(Constants.MsAuthorityBase + ResolveTenant(accountKey, getEnv))
            .WithRedirectUri(Constants.LoopbackRedirectUri)
            .Build();

        MsalCacheBinder.Bind(app.UserTokenCache, tokenStores.Open(Constants.TokenFilePrefix + accountKey), logger);
        return app;
    }

    private sealed class MsalAccessTokenProvider(
        Lazy<IPublicClientApplication> lazyApp, string[] scopes, string accountKey, Func<bool> savedSignInFits)
        : IAccessTokenProvider
    {
        public IReadOnlyCollection<string> AllowedHosts { get; } = [Constants.GraphHost];

        public async Task<string> GetAuthorizationTokenAsync(Uri uri, bool forceRefresh = false, CancellationToken ct = default)
        {
            if (uri.Scheme != Uri.UriSchemeHttps
                || !AllowedHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
            var app = lazyApp.Value;
            var account = (await app.GetAccountsAsync()).FirstOrDefault()
                ?? throw Unusable(SignInFailure.Missing, null);
            try
            {
                var result = await app.AcquireTokenSilent(scopes, account).WithForceRefresh(forceRefresh).ExecuteAsync(ct);
                return result.AccessToken;
            }
            catch (MsalUiRequiredException ex)
            {
                throw Unusable(SignInFailure.Expired, ex);
            }
        }

        // The error for a saved sign-in that can't be used. One made for another app ID or tenant says so.
        private PaddingConfigurationException Unusable(SignInFailure failure, Exception? inner)
        {
            if (!savedSignInFits())
            {
                failure = SignInFailure.Mismatch;
            }
            var format = failure switch
            {
                SignInFailure.Mismatch => Constants.SignInMismatchFormat,
                SignInFailure.Expired => Constants.SignInExpiredFormat,
                _ => Constants.NoSavedSignInFormat
            };
            return new PaddingConfigurationException(string.Format(format, accountKey), inner) { SignIn = failure, Calendar = accountKey };
        }
    }
}
