namespace CalendarPadding.Calendars.Google;

public static class GoogleConstants
{
    public const string AuthorizeUrl = "https://accounts.google.com/o/oauth2/v2/auth";
    public const string TokenUrl = "https://oauth2.googleapis.com/token";
    public const string CalendarBaseUrl = "https://www.googleapis.com/calendar/v3/";
    public const string CalendarHost = "www.googleapis.com";
    public const string CalendarsPath = "calendars/";
    public const string EventsSegment = "/events";
    public const string CalendarScope = "https://www.googleapis.com/auth/calendar.events.readonly";
    public const string JsonContentType = "application/json";

    public const string ClientIdParam = "client_id";
    public const string ClientSecretParam = "client_secret";
    public const string RedirectUriParam = "redirect_uri";
    public const string ResponseTypeParam = "response_type";
    public const string ResponseTypeCode = "code";
    public const string ScopeParam = "scope";
    public const string StateParam = "state";
    public const string CodeParam = "code";
    public const string ErrorParam = "error";
    public const string CodeChallengeParam = "code_challenge";
    public const string CodeChallengeMethodParam = "code_challenge_method";
    public const string CodeChallengeMethodS256 = "S256";
    public const string CodeVerifierParam = "code_verifier";
    public const string AccessTypeParam = "access_type";
    public const string AccessTypeOffline = "offline";
    public const string PromptParam = "prompt";
    public const string PromptConsent = "consent";
    public const string GrantTypeParam = "grant_type";
    public const string GrantTypeAuthorizationCode = "authorization_code";
    public const string GrantTypeRefreshToken = "refresh_token";
    public const string RefreshTokenParam = "refresh_token";
    public const string MissingCodeError = "missing_code";
    public const string UnknownError = "unknown";
    public const string OAuthErrorPattern = @"^[a-z_]{1,64}\z";

    public const string TimeMinParam = "timeMin";
    public const string TimeMaxParam = "timeMax";
    public const string SingleEventsParam = "singleEvents";
    public const string OrderByParam = "orderBy";
    public const string OrderByStartTime = "startTime";
    public const string MaxResultsParam = "maxResults";
    public const string FieldsParam = "fields";
    public const string PageTokenParam = "pageToken";
    public static readonly IReadOnlyList<int> RetryStatuses = Array.AsReadOnly([429, 500, 502, 503, 504]);
    public static readonly IReadOnlyList<string> RateLimitReasons = Array.AsReadOnly(["rateLimitExceeded", "userRateLimitExceeded"]);
    public const string TrueValue = "true";
    public const string QueryTimeFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";
    public const char QueryStart = '?';
    public const char QuerySeparator = '&';
    public const char QueryAssign = '=';
    public const char QuerySpace = '+';
    public const char DecodedSpace = ' ';

    public const string AccessTokenField = "access_token";
    public const string TokenTypeField = "token_type";
    public const string ExpiresInField = "expires_in";
    public const string RefreshTokenField = "refresh_token";
    public const string ScopeField = "scope";
    public const string IdTokenField = "id_token";
    public const string IssuedField = "Issued";
    public const string IssuedUtcField = "IssuedUtc";
    public const string ErrorField = "error";
    public const string TokenTimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fffK";
    public const int TokenRefreshWindowMinutes = 5;
    public const int PkceVerifierBytes = 32;
    public const int StateBytes = 32;
    public const int SignInTimeoutMinutes = 10;

    public const string LoopbackRedirectFormat = "http://127.0.0.1:{0}/";
    public const string LoopbackPath = "/";
    public const string LoopbackMethod = "GET";
    public const int LoopbackMaxRequestBytes = 8192;
    public const int LoopbackReadSeconds = 30;
    public const int LoopbackMaxConnections = 16;
    public const string LoopbackHeadersEnd = "\r\n\r\n";
    public const string LoopbackLineEnd = "\r\n";
    public const char LoopbackRequestLineSeparator = ' ';
    public const int LoopbackRequestLineParts = 3;
    public const string LoopbackResponseFormat =
        "HTTP/1.1 {0} {1}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {2}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
    public const int LoopbackOkStatus = 200;
    public const string LoopbackOkReason = "OK";
    public const int LoopbackBadRequestStatus = 400;
    public const string LoopbackBadRequestReason = "Bad Request";
    public const int LoopbackNotFoundStatus = 404;
    public const string LoopbackNotFoundReason = "Not Found";
    public const string SignedInPage = "Signed in. You can close this tab.";
    public const string SignInRefusedPage = "The sign-in did not finish. You can close this tab.";
    public const string WrongStatePage = "This answer does not belong to the sign-in in progress. You can close this tab.";
    public const string NotFoundPage = "Not found.";

    public const string MacOpenCommand = "open";
    public const string LinuxOpenCommand = "xdg-open";
    public const string OpenAddressFormat =
        "Opening your browser for the Google sign-in. If it doesn't open, open this address in a browser on this computer:{0}{1}";
    public const string BrowserFailed = "Could not open a browser for the Google sign-in.";
    public const string SignInTimedOutFormat = "The Google sign-in for '{0}' was not finished within {1} minutes. Run: sign-in {0}";
    public const string TokenFileUnreadableLog =
        "The token file {Name} could not be read; treating it as empty. Run sign-in to replace it.";
    public const string TokenFileUndecryptableLog =
        "The token file {Name} could not be decrypted with {Protection}; treating it as empty. Run sign-in to replace it.";
    public const string ApiErrorMessageFormat = "Google Calendar returned status {0}.";
    public const string TokenErrorMessageFormat = "Google refused the sign-in: {0}.";
    public const string SignedInLog = "Signed in {Calendar}";
    public const string SignedInConsoleFormat = "Signed in {0}.";
    public const string PagingStoppedLog =
        "Stopped reading Google calendar {Key} after {Pages} pages: the next page repeats or is past the page limit";
    public const string ReadLog = "Read {Count} events from Google calendar {Key}, skipped {Skipped}";
}
