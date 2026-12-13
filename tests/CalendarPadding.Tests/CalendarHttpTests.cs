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

    private static readonly Uri Url = new("https://calendar.example.com/feed.ics");

    private static Task<CalendarAnswer> Read(HttpMessageHandler handler, List<HttpRequestMessage>? sent = null)
    {
        var http = new HttpClient(handler);
        return CalendarHttp.ReadAsync(
            http,
            Url,
            address =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = new StringContent("query") };
                sent?.Add(request);
                return request;
            },
            _ => true,
            _ => true,
            CancellationToken.None);
    }

    [Fact]
    public async Task ReadAsync_DamagedBody_SaysTheAnswerCouldNotBeRead()
    {
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Read(new StreamingBodyHandler(System.Net.HttpStatusCode.OK, new DamagedBodyStream())));

        Assert.Equal("The calendar's answer could not be read. It will try again at the next check.", ErrorText.Describe(error));
    }

    [Fact]
    public async Task ReadAsync_SeeOther_IsNotFollowed()
    {
        var handler = new FakeHttpHandler((_, _) =>
            new FakeResponse(System.Net.HttpStatusCode.SeeOther, null, Location: "https://calendar.example.com/other.ics"));

        var answer = await Read(handler);

        Assert.Equal(System.Net.HttpStatusCode.SeeOther, answer.Status);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ReadAsync_DisposesEveryRequestItSent()
    {
        var count = 0;
        var handler = new FakeHttpHandler((_, _) => ++count == 1
            ? new FakeResponse(System.Net.HttpStatusCode.Found, null, Location: "https://calendar.example.com/other.ics")
            : FakeResponse.Ok("BEGIN:VCALENDAR"));
        var sent = new List<HttpRequestMessage>();

        await Read(handler, sent);

        Assert.Equal(2, sent.Count);
        foreach (var request in sent)
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(() => request.Content!.ReadAsStringAsync());
        }
    }
}
