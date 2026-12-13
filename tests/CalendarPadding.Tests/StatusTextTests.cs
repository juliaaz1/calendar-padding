using CalendarPadding.Running;
using CalendarPadding.Window;

namespace CalendarPadding.Tests;

public sealed class StatusTextTests
{
    private const string Refused = "The calendar refused the user name, password or link. Check them in settings.";
    private const string LinkGone = "The calendar link no longer works. Get a new link and update it.";
    private const string Unreachable = "Could not reach the calendar service. It will try again at the next check.";
    private const string Unreadable = "The calendar service sent an answer that could not be read. It will try again at the next check.";
    private const string GoogleAppGone =
        "The Google app ID or secret no longer works. Update them under Calendars, Connection, save, then sign in again.";

    [Theory]
    [InlineData("HttpRequestException 401", Refused)]
    [InlineData("HttpRequestException 403", Refused)]
    [InlineData("HttpRequestException 301", Refused)]
    [InlineData("HttpRequestException 307", Refused)]
    [InlineData("HttpRequestException 404", LinkGone)]
    [InlineData("HttpRequestException 410", LinkGone)]
    [InlineData("HttpRequestException 408", Unreachable)]
    [InlineData("HttpRequestException 429", Unreachable)]
    [InlineData("HttpRequestException 500", Unreachable)]
    [InlineData("HttpRequestException 503", Unreachable)]
    [InlineData("HttpRequestException", Unreachable)]
    [InlineData("SocketException", Unreachable)]
    [InlineData("TaskCanceledException", Unreachable)]
    [InlineData("HttpRequestException 400", "The calendar answered with error 400. Check its settings under Calendars.")]
    public void ForCheckError_CalendarLinkErrors_InPlainWords(string error, string shown)
    {
        Assert.Equal(shown, StatusText.ForCheckError(error));
    }

    [Theory]
    [InlineData("ODataError 401 InvalidAuthenticationToken", "Microsoft didn't accept the sign-in. Sign in again under Calendars.")]
    [InlineData("ODataError 401", "Microsoft didn't accept the sign-in. Sign in again under Calendars.")]
    [InlineData("ODataError 403 ErrorAccessDenied",
        "Microsoft didn't allow access to the calendar. Check the calendar ID in settings, or sign in again under Calendars.")]
    [InlineData("ODataError 404 ErrorItemNotFound", "Microsoft couldn't find the calendar. Check the calendar ID in settings.")]
    [InlineData("ODataError 429", Unreachable)]
    [InlineData("ODataError 504", Unreachable)]
    [InlineData("ODataError 400 ErrorInvalidRequest", "Microsoft answered with error 400. Check the calendar's settings under Calendars.")]
    public void ForCheckError_MicrosoftErrors_InPlainWords(string error, string shown)
    {
        Assert.Equal(shown, StatusText.ForCheckError(error));
    }

    [Theory]
    [InlineData("GoogleApiError 401", "Google didn't accept the sign-in. Sign in again under Calendars.")]
    [InlineData("GoogleApiError 403 forbidden",
        "Google didn't allow access to the calendar. Check the calendar ID in settings, or sign in again under Calendars.")]
    [InlineData("GoogleApiError 403 rateLimitExceeded", "Google is limiting requests right now. It will try again at the next check.")]
    [InlineData("GoogleApiError 403 userRateLimitExceeded", "Google is limiting requests right now. It will try again at the next check.")]
    [InlineData("GoogleApiError 404 notFound", "Google couldn't find the calendar. Check the calendar ID in settings.")]
    [InlineData("GoogleApiError 500", Unreachable)]
    [InlineData("GoogleApiError 400 badRequest", "Google answered with error 400. Check the calendar's settings under Calendars.")]
    [InlineData("GoogleTokenException 401 invalid_client", GoogleAppGone)]
    [InlineData("GoogleTokenException 401 deleted_client", GoogleAppGone)]
    [InlineData("GoogleTokenException 400 unauthorized_client", GoogleAppGone)]
    [InlineData("GoogleTokenException 400 invalid_grant", "Sign in again under Calendars.")]
    [InlineData("GoogleTokenException 503", Unreachable)]
    [InlineData("GoogleTokenException 400 invalid_request", "Google refused the sign-in (invalid_request). Sign in again under Calendars.")]
    public void ForCheckError_GoogleErrors_InPlainWords(string error, string shown)
    {
        Assert.Equal(shown, StatusText.ForCheckError(error));
    }

    [Theory]
    [InlineData("JsonException", Unreadable)]
    [InlineData("XmlException", Unreadable)]
    [InlineData("InvalidOperationException", "Something unexpected went wrong (InvalidOperationException). See the log file for details.")]
    [InlineData("The calendar link returned a web page instead of calendar data. Check the link in settings.",
        "The calendar link returned a web page instead of calendar data. Check the link in settings.")]
    [InlineData("Reading calendar 'home' failed", "Reading calendar 'home' failed")]
    public void ForCheckError_OtherErrors(string error, string shown)
    {
        Assert.Equal(shown, StatusText.ForCheckError(error));
    }

    [Fact]
    public void ForCalendarError_LinkError_InPlainWords()
    {
        Assert.Equal(LinkGone, StatusText.ForCalendarError(new CalendarError("home", "HttpRequestException 404")));
    }
}
