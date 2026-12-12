namespace CalendarPadding.Running;

// The program's own executable, told apart from the dotnet host that can also run it.
public static class OwnExe
{
    // The file name of processPath without its extension when that file is in the program's folder, else null.
    public static string? Name(string? processPath, string programFolder)
    {
        if (string.IsNullOrEmpty(processPath))
        {
            return null;
        }
        var folder = Path.GetDirectoryName(Path.GetFullPath(processPath));
        return folder is not null && SamePath(folder, Path.GetFullPath(programFolder))
            ? Path.GetFileNameWithoutExtension(processPath)
            : null;
    }

    // The running program's own file name without its extension, or null when the dotnet host runs it.
    public static string? Current() => Name(Environment.ProcessPath, AppContext.BaseDirectory);

    // True when the names match, ignoring case.
    public static bool IsNamed(string? name, string expected) => string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);

    // True when both full paths name the same place. Case counts only on Linux.
    public static bool SamePath(string a, string b) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(a),
            Path.TrimEndingDirectorySeparator(b),
            OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
}
