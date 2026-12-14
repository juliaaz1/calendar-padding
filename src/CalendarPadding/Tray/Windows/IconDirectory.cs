using System.Buffers.Binary;

namespace CalendarPadding.Tray.Windows;

internal sealed record IconEntry(int Size, int Offset, int Length);

internal static class IconDirectory
{
    // Lists the images of an .ico file. Returns an empty list when the data isn't a whole .ico file.
    public static IReadOnlyList<IconEntry> Read(ReadOnlySpan<byte> ico)
    {
        if (ico.Length < TrayConstants.IcoHeaderSize
            || BinaryPrimitives.ReadUInt16LittleEndian(ico[TrayConstants.IcoReservedOffset..]) != 0
            || BinaryPrimitives.ReadUInt16LittleEndian(ico[TrayConstants.IcoTypeOffset..]) != TrayConstants.IcoType)
        {
            return [];
        }
        int count = BinaryPrimitives.ReadUInt16LittleEndian(ico[TrayConstants.IcoCountOffset..]);
        var imagesStart = TrayConstants.IcoHeaderSize + count * TrayConstants.IcoEntrySize;
        if (count == 0 || ico.Length < imagesStart)
        {
            return [];
        }
        var entries = new List<IconEntry>(count);
        for (var index = 0; index < count; index++)
        {
            var entry = ico.Slice(TrayConstants.IcoHeaderSize + index * TrayConstants.IcoEntrySize, TrayConstants.IcoEntrySize);
            long length = BinaryPrimitives.ReadUInt32LittleEndian(entry[TrayConstants.IcoEntryLengthOffset..]);
            long offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[TrayConstants.IcoEntryOffsetOffset..]);
            if (length == 0 || offset < imagesStart || offset + length > ico.Length)
            {
                return [];
            }
            var size = entry[0] == 0 ? TrayConstants.IcoZeroWidthSize : entry[0];
            entries.Add(new IconEntry(size, (int)offset, (int)length));
        }
        return entries;
    }

    // Returns the smallest entry at least size pixels wide, else the largest, or null when there are none.
    public static IconEntry? Pick(IReadOnlyList<IconEntry> entries, int size)
    {
        IconEntry? fitting = null;
        IconEntry? largest = null;
        foreach (var entry in entries)
        {
            if (entry.Size >= size && (fitting is null || entry.Size < fitting.Size))
            {
                fitting = entry;
            }
            if (largest is null || entry.Size > largest.Size)
            {
                largest = entry;
            }
        }
        return fitting ?? largest;
    }
}
