using System.Security.Cryptography;

namespace CalendarPadding.Security;

internal static class PrivateFiles
{
    public static void CreateFolder(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, Constants.PrivateFolderMode);
        }
    }

    public static void WriteAtomically(string path, Action<Stream> writeContent) =>
        WriteAtomically(path, writeContent, _ => true);

    // Calls beforeMove with the path of the written and closed temp file. When it returns false, the temp file is deleted,
    // the file at path is left as it was, and this returns false.
    public static bool WriteAtomically(string path, Action<Stream> writeContent, Func<string, bool> beforeMove)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (directory is not null)
        {
            CreateFolder(directory);
        }
        var temp = fullPath + "." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(Constants.TempFileRandomBytes))
            + Constants.TempFileExtension;
        try
        {
            using (var stream = new FileStream(temp, PrivateFileOptions()))
            {
                writeContent(stream);
                stream.Flush(flushToDisk: true);
            }
            if (!beforeMove(temp))
            {
                File.Delete(temp);
                return false;
            }
            MoveOver(temp, fullPath);
            return true;
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    // Moves source over target. While another program holds target open, tries again a few times before throwing.
    private static void MoveOver(string source, string target)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(source, target, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < Constants.ReplaceFileAttempts && IsHeldOpen(ex))
            {
                Thread.Sleep(Constants.ReplaceFileRetryMilliseconds);
            }
        }
    }

    private static bool IsHeldOpen(Exception ex) =>
        ex is UnauthorizedAccessException
        || ex is IOException && ex.HResult is Constants.SharingViolationHResult or Constants.AccessDeniedHResult;

    private static FileStreamOptions PrivateFileOptions()
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = Constants.PrivateFileMode;
        }
        return options;
    }
}
