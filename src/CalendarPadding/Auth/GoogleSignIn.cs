using System.Buffers.Text;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CalendarPadding.Calendars.Google;
using CalendarPadding.Security;
using Microsoft.Extensions.Logging;

namespace CalendarPadding.Auth;

// Signs a Google calendar in with OAuth 2.0 for installed apps: the system browser, a redirect to 127.0.0.1, PKCE (S256)
// and a state check. Saves the tokens only when the sign-in completes.
public sealed class GoogleSignIn(ILogger<GoogleSignIn> logger, TokenStoreFactory tokenStores)
{
    // addressOutput, when given, gets the sign-in page address, and the sign-in then waits even when no browser opens.
    public async Task SignInAsync(
        string calendarKey, Func<string, string?> getEnv, CancellationToken ct, TextWriter? addressOutput = null)
    {
        using var http = GoogleTokenClient.CreateHttpClient();
        await SignInAsync(calendarKey, getEnv, OpenBrowser, http, TimeProvider.System, ct, addressOutput);
    }

    internal async Task SignInAsync(
        string calendarKey,
        Func<string, string?> getEnv,
        Func<Uri, bool> openBrowser,
        HttpClient tokenHttp,
        TimeProvider time,
        CancellationToken ct,
        TextWriter? addressOutput = null)
    {
        var app = ReadApp(getEnv);
        var store = CreateDataStore(tokenStores, logger);
        var verifier = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(GoogleConstants.PkceVerifierBytes));
        var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(GoogleConstants.StateBytes));

        LoopbackAnswer answer;
        Uri redirectUri;
        using (var loopback = LoopbackRedirect.Start())
        {
            redirectUri = loopback.RedirectUri;
            var address = AuthorizationUrl(app.ClientId, redirectUri, challenge, state);
            addressOutput?.WriteLine(string.Format(
                CultureInfo.InvariantCulture, GoogleConstants.OpenAddressFormat, Environment.NewLine, address.AbsoluteUri));
            if (!openBrowser(address) && addressOutput is null)
            {
                throw new PaddingConfigurationException(GoogleConstants.BrowserFailed);
            }
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(GoogleConstants.SignInTimeoutMinutes), time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
            try
            {
                answer = await loopback.WaitAsync(state, linked.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                throw new PaddingConfigurationException(string.Format(
                    CultureInfo.InvariantCulture, GoogleConstants.SignInTimedOutFormat, calendarKey, GoogleConstants.SignInTimeoutMinutes));
            }
        }
        if (answer.Code is null)
        {
            throw new GoogleTokenException { Error = answer.Error };
        }

        var token = await new GoogleTokenClient(tokenHttp, app, time).ExchangeCodeAsync(answer.Code, verifier, redirectUri, ct);
        store.Save(calendarKey, token);
        logger.LogInformation(GoogleConstants.SignedInLog, calendarKey);
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, GoogleConstants.SignedInConsoleFormat, calendarKey));
    }

    public static GoogleTokenDataStore CreateDataStore(TokenStoreFactory tokenStores, ILogger logger)
    {
        tokenStores.EnsureAvailable();
        return new GoogleTokenDataStore(tokenStores.Directory, tokenStores.Open, logger);
    }

    // Throws PaddingConfigurationException naming the first variable that is not set.
    public static GoogleApp ReadApp(Func<string, string?> getEnv) =>
        new(Required(getEnv, Constants.GoogleClientIdEnv), Required(getEnv, Constants.GoogleClientSecretEnv));

    internal static Uri AuthorizationUrl(string clientId, Uri redirectUri, string challenge, string state)
    {
        KeyValuePair<string, string>[] query =
        [
            new(GoogleConstants.ClientIdParam, clientId),
            new(GoogleConstants.RedirectUriParam, redirectUri.AbsoluteUri),
            new(GoogleConstants.ResponseTypeParam, GoogleConstants.ResponseTypeCode),
            new(GoogleConstants.ScopeParam, GoogleConstants.CalendarScope),
            new(GoogleConstants.CodeChallengeParam, challenge),
            new(GoogleConstants.CodeChallengeMethodParam, GoogleConstants.CodeChallengeMethodS256),
            new(GoogleConstants.StateParam, state),
            new(GoogleConstants.AccessTypeParam, GoogleConstants.AccessTypeOffline),
            new(GoogleConstants.PromptParam, GoogleConstants.PromptConsent)
        ];
        var text = new StringBuilder(GoogleConstants.AuthorizeUrl).Append(GoogleConstants.QueryStart);
        for (var i = 0; i < query.Length; i++)
        {
            if (i > 0)
            {
                text.Append(GoogleConstants.QuerySeparator);
            }
            text.Append(Uri.EscapeDataString(query[i].Key))
                .Append(GoogleConstants.QueryAssign)
                .Append(Uri.EscapeDataString(query[i].Value));
        }
        return new Uri(text.ToString());
    }

    // Opens the address in the default browser. False when no browser could be started.
    private static bool OpenBrowser(Uri url)
    {
        var start = OperatingSystem.IsWindows()
            ? new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true }
            : new ProcessStartInfo(OperatingSystem.IsMacOS() ? GoogleConstants.MacOpenCommand : GoogleConstants.LinuxOpenCommand)
            {
                UseShellExecute = false,
                ArgumentList = { url.AbsoluteUri }
            };
        try
        {
            using var process = Process.Start(start);
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private static string Required(Func<string, string?> getEnv, string name)
    {
        var value = getEnv(name);
        return string.IsNullOrWhiteSpace(value)
            ? throw new PaddingConfigurationException(string.Format(CultureInfo.InvariantCulture, Constants.EnvironmentNotSetFormat, name))
            : value;
    }
}
