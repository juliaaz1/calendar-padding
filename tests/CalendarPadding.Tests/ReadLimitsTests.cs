using System.Net;
using System.Text;
using CalendarPadding.Calendars;

namespace CalendarPadding.Tests;

public sealed class ReadLimitsTests
{
    private sealed class UnknownLengthContent(byte[] bytes) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Fact]
    public async Task ReadLimited_WithinLimit_ReturnsText()
    {
        var content = new UnknownLengthContent(Encoding.UTF8.GetBytes("caf\u00e9"));

        Assert.Equal("caf\u00e9", await ReadLimits.ReadBodyAsync(content, 5, CancellationToken.None));
    }

    [Fact]
    public async Task ReadLimited_StreamOverLimit_Throws()
    {
        var content = new UnknownLengthContent(Encoding.UTF8.GetBytes("abcdef"));

        await Assert.ThrowsAsync<PaddingConfigurationException>(() => ReadLimits.ReadBodyAsync(content, 5, CancellationToken.None));
    }

    [Fact]
    public async Task ReadLimited_DeclaredLengthOverLimit_Throws()
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes("abc"));
        content.Headers.ContentLength = 6;

        await Assert.ThrowsAsync<PaddingConfigurationException>(() => ReadLimits.ReadBodyAsync(content, 5, CancellationToken.None));
    }

    [Fact]
    public async Task ReadLimited_UsesDeclaredCharset()
    {
        var content = new ByteArrayContent(Encoding.Latin1.GetBytes("caf\u00e9"));
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/calendar") { CharSet = "iso-8859-1" };

        Assert.Equal("caf\u00e9", await ReadLimits.ReadBodyAsync(content, 100, CancellationToken.None));
    }

    [Theory]
    [InlineData("utf-7")]
    [InlineData("no-such-charset")]
    public async Task ReadLimited_UnsupportedCharset_ReadsUtf8(string charset)
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes("caf\u00e9"));
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/calendar") { CharSet = charset };

        Assert.Equal("caf\u00e9", await ReadLimits.ReadBodyAsync(content, 100, CancellationToken.None));
    }
}
