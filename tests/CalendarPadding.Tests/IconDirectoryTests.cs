using CalendarPadding.Tray;
using CalendarPadding.Tray.Windows;

namespace CalendarPadding.Tests;

public sealed class IconDirectoryTests
{
    [Fact]
    public void Read_AppIco_ListsItsSizes()
    {
        var entries = IconDirectory.Read(ReadResource(TrayConstants.AppIconResource));

        Assert.Equal([16, 20, 24, 32, 40, 48, 64, 256], entries.Select(entry => entry.Size));
    }

    [Fact]
    public void Read_WarningIco_ListsItsSizes()
    {
        var entries = IconDirectory.Read(ReadResource(TrayConstants.WarningIconResource));

        Assert.Equal([16, 20, 24, 32, 40, 48, 64], entries.Select(entry => entry.Size));
    }

    [Fact]
    public void Read_AppIco_EntriesLieInsideTheFile()
    {
        var bytes = ReadResource(TrayConstants.AppIconResource);

        var entries = IconDirectory.Read(bytes);

        Assert.All(entries, entry =>
        {
            Assert.True(entry.Offset > 0);
            Assert.True(entry.Length > 0);
            Assert.True(entry.Offset + entry.Length <= bytes.Length);
        });
    }

    [Theory]
    [InlineData(16, 16)]
    [InlineData(20, 20)]
    [InlineData(24, 24)]
    [InlineData(28, 32)]
    [InlineData(32, 32)]
    [InlineData(36, 40)]
    [InlineData(300, 256)]
    public void Pick_ChoosesTheSmallestEntryAtLeastTheSize(int size, int expected)
    {
        var entries = IconDirectory.Read(ReadResource(TrayConstants.AppIconResource));

        var entry = IconDirectory.Pick(entries, size);

        Assert.NotNull(entry);
        Assert.Equal(expected, entry.Size);
    }

    [Fact]
    public void Pick_NoEntries_IsNull()
    {
        Assert.Null(IconDirectory.Pick([], 16));
    }

    [Fact]
    public void Read_Malformed_IsEmpty()
    {
        Assert.Empty(IconDirectory.Read([]));
        Assert.Empty(IconDirectory.Read([0, 0, 1, 0]));
        Assert.Empty(IconDirectory.Read(OneEntry(offset: 22, length: 100, totalLength: 40)));
        Assert.Empty(IconDirectory.Read(OneEntry(offset: 1000, length: 4, totalLength: 40)));
    }

    [Fact]
    public void Read_OneEntryInside_ListsIt()
    {
        var entries = IconDirectory.Read(OneEntry(offset: 22, length: 18, totalLength: 40));

        var entry = Assert.Single(entries);
        Assert.Equal(new IconEntry(16, 22, 18), entry);
    }

    private static byte[] OneEntry(int offset, int length, int totalLength)
    {
        var bytes = new byte[totalLength];
        bytes[2] = 1;
        bytes[4] = 1;
        bytes[6] = 16;
        bytes[7] = 16;
        BitConverter.TryWriteBytes(bytes.AsSpan(14), length);
        BitConverter.TryWriteBytes(bytes.AsSpan(18), offset);
        return bytes;
    }

    private static byte[] ReadResource(string name)
    {
        using var stream = typeof(TrayController).Assembly.GetManifestResourceStream(name);
        Assert.NotNull(stream);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
