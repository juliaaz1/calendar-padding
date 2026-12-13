using CalendarPadding.Calendars;

namespace CalendarPadding.Tests;

public sealed class CalendarHttpTests
{
    [Fact]
    public void CreateClient_CapsTheBufferedBody()
    {
        using var http = CalendarHttp.CreateClient();

        Assert.Equal(Constants.MaxCalendarResponseBytes, http.MaxResponseContentBufferSize);
    }

    [Theory]
    [InlineData("https://caldav.icloud.com/1/", "https://p12-caldav.icloud.com/1/", true)]
    [InlineData("https://caldav.icloud.com/1/", "https://CALDAV.icloud.com:8443/1/", true)]
    [InlineData("https://caldav.icloud.com/1/", "https://icloud.com/1/", true)]
    [InlineData("https://caldav.icloud.com/1/", "https://caldav.icloud.net/1/", false)]
    [InlineData("https://caldav.icloud.com/1/", "https://icloud.com.example.net/1/", false)]
    [InlineData("https://localhost/1/", "https://localhost/2/", true)]
    [InlineData("https://localhost/1/", "https://otherhost/1/", false)]
    [InlineData("https://10.0.0.1/1/", "https://10.0.0.2/1/", false)]
    public void SameSite_ComparesTheLastTwoLabels(string first, string second, bool same)
    {
        Assert.Equal(same, CalendarHttp.SameSite(new Uri(first), new Uri(second)));
    }
}
