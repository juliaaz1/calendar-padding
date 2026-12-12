namespace CalendarPadding;

// Why a saved sign-in could not be used.
public enum SignInFailure
{
    Missing,
    Expired,
    Mismatch
}

// SignIn is set when the error is a saved sign-in that could not be used, and Calendar is then the key of its calendar.
public sealed class PaddingConfigurationException(string message, Exception? inner = null) : Exception(message, inner)
{
    public SignInFailure? SignIn { get; init; }

    public string? Calendar { get; init; }
}
