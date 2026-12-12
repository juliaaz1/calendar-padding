using CalendarPadding.Calendars.Google;
using CalendarPadding.Calendars.Graph;

namespace CalendarPadding.Tests;

public sealed class ErrorTextTests
{
    private static ODataError GraphError() => new()
    {
        ResponseStatusCode = 403,
        Error = new MainError { Code = "ErrorAccessDenied", Message = "secret body Dentist" }
    };

    [Fact]
    public void Describe_ODataError_GivesStatusAndCodeOnly()
    {
        var text = ErrorText.Describe(GraphError());

        Assert.Contains("403", text);
        Assert.Contains("ErrorAccessDenied", text);
        Assert.DoesNotContain("Dentist", text);
    }

    [Fact]
    public void Describe_ODataErrorWithoutCode_GivesStatus()
    {
        Assert.Equal("ODataError 500", ErrorText.Describe(new ODataError { ResponseStatusCode = 500 }));
    }

    [Fact]
    public void Describe_ConfigurationError_GivesMessage()
    {
        Assert.Equal("Run: sign-in work", ErrorText.Describe(new PaddingConfigurationException("Run: sign-in work")));
    }

    [Fact]
    public void Describe_GoogleApiError_GivesStatusAndReasonOnly()
    {
        Assert.Equal("GoogleApiError 403 rateLimitExceeded", ErrorText.Describe(new GoogleApiError { ResponseStatusCode = 403, Reason = "rateLimitExceeded" }));
        Assert.Equal("GoogleApiError 500", ErrorText.Describe(new GoogleApiError { ResponseStatusCode = 500 }));
    }

    [Fact]
    public void Describe_GoogleTokenException_GivesStatusAndErrorCodeOnly()
    {
        Assert.Equal("GoogleTokenException 400 invalid_grant", ErrorText.Describe(new GoogleTokenException { StatusCode = 400, Error = "invalid_grant" }));
        Assert.Equal("GoogleTokenException access_denied", ErrorText.Describe(new GoogleTokenException { Error = "access_denied" }));
        Assert.Equal("GoogleTokenException 503", ErrorText.Describe(new GoogleTokenException { StatusCode = 503 }));
    }

    [Fact]
    public void Describe_OtherError_GivesTypeOnly()
    {
        Assert.Equal(nameof(InvalidOperationException), ErrorText.Describe(new InvalidOperationException("secret Dentist")));
    }
}
