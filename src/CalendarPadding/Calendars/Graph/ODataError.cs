namespace CalendarPadding.Calendars.Graph;

public sealed class ODataError : Exception
{
    public int ResponseStatusCode { get; init; }

    public MainError? Error { get; init; }

    public override string Message => $"Microsoft Graph returned status {ResponseStatusCode}.";
}
