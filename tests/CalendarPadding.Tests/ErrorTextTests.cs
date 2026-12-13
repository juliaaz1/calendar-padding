using System.Net;
using System.Security.Cryptography;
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

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "HttpRequestException 401")]
    [InlineData(HttpStatusCode.Gone, "HttpRequestException 410")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "HttpRequestException 503")]
    public void Describe_HttpRequestExceptionWithStatus_GivesTheStatus(HttpStatusCode status, string text)
    {
        Assert.Equal(text, ErrorText.Describe(new HttpRequestException("secret Dentist", null, status)));
    }

    [Fact]
    public void Describe_HttpRequestExceptionWithoutStatus_GivesTypeOnly()
    {
        Assert.Equal("HttpRequestException", ErrorText.Describe(new HttpRequestException("secret Dentist")));
    }

    [Fact]
    public void Describe_InvalidDataException_GivesItsMessage()
    {
        Assert.Equal("None of the 3 ICS events could be read.", ErrorText.Describe(new InvalidDataException("None of the 3 ICS events could be read.")));
    }

    [Fact]
    public void Describe_HttpListenerException_SaysTheSignInCouldNotStart()
    {
        Assert.Equal(
            "Sign-in couldn't open the local address the browser returns to. Try again, or restart the computer if it keeps failing.",
            ErrorText.Describe(new HttpListenerException(5, "secret Dentist")));
    }

    [Fact]
    public void Describe_CryptographicException_SaysTheSecureStorageFailed()
    {
        Assert.Equal(
            "Calendar padding couldn't use this computer's secure storage. Unlock the keychain or check the encryption key, then try again.",
            ErrorText.Describe(new CryptographicException("secret Dentist")));
    }
}
