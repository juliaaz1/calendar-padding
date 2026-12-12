using System.Reflection;
using CalendarPadding.Security;

namespace CalendarPadding.Window;

internal static class WindowIcon
{
    // Writes the embedded icon for this system into a new private folder in the temp folder and returns it.
    // Returns null, after writing the reason to error, when the icon can't be written.
    public static WindowIconFile? Create(Assembly assembly, TextWriter error)
    {
        string folder;
        try
        {
            folder = Directory.CreateTempSubdirectory(WindowConstants.IconFolder + WindowConstants.IconFolderSeparator).FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error.WriteLine(WindowConstants.IconNotWritten + ex.Message);
            return null;
        }
        var file = new WindowIconFile(folder, Write(assembly, folder, error), error);
        if (file.Path is not null)
        {
            return file;
        }
        file.Dispose();
        return null;
    }

    // Writes the embedded icon for this system to a private file in folder and returns its path.
    // Returns null, after writing the reason to error, when the icon can't be written.
    public static string? Write(Assembly assembly, string folder, TextWriter error)
    {
        var resourceName = OperatingSystem.IsWindows() ? WindowConstants.IconResourceWindows : WindowConstants.IconResourceOther;
        var path = Path.Combine(folder, resourceName);
        try
        {
            using var source = assembly.GetManifestResourceStream(resourceName);
            if (source is null)
            {
                error.WriteLine(WindowConstants.IconMissing + resourceName);
                return null;
            }
            PrivateFiles.WriteAtomically(path, destination => source.CopyTo(destination));
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error.WriteLine(WindowConstants.IconNotWritten + ex.Message);
            return null;
        }
    }
}

// The icon file and the folder made for it. Disposing deletes the folder and writes any failure to error.
internal sealed class WindowIconFile(string folder, string? path, TextWriter error) : IDisposable
{
    public string? Path { get; } = path;

    public string Folder { get; } = folder;

    public void Dispose()
    {
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error.WriteLine(WindowConstants.IconNotDeleted + ex.Message);
        }
    }
}