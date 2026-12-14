using System.Buffers.Binary;
using CalendarPadding.Tray;

namespace CalendarPadding.Tests;

public sealed class MenubarImageTests
{
    [Theory]
    [InlineData(TrayConstants.MenubarResource)]
    [InlineData(TrayConstants.MenubarWarningResource)]
    public void Resource_IsAnEmbedded36PixelPngWithAlpha(string resource)
    {
        using var stream = typeof(TrayConstants).Assembly.GetManifestResourceStream(resource);
        Assert.NotNull(stream);
        var header = new byte[26];
        stream.ReadExactly(header);

        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, header[..8]);
        Assert.Equal(36, BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(16)));
        Assert.Equal(36, BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(20)));
        Assert.Equal(6, header[25]);
    }
}
