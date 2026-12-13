namespace CalendarPadding.Window;

// The window's words about environment variables the background service doesn't get.
internal static class EnvironmentText
{
    public const string NameSeparator = ", ";
    public const string PathNameSeparator = " and ";

    public const string OnlyInWindowOne =
        "The environment variable {0} is set only for this window, so calendar padding can't use it when it starts at sign-in. "
        + "Set it for your Windows user in the Environment Variables dialog, or run: setx {0} \"value\". Then turn on Run in the background again.";
    public const string OnlyInWindowMany =
        "The environment variables {0} are set only for this window, so calendar padding can't use them when it starts at sign-in. "
        + "Set each one for your Windows user in the Environment Variables dialog, or run: setx NAME \"value\". Then turn on Run in the background again.";
    public const string PathOnlyInWindowOne =
        "The environment variable {0} is set only for this window, so Run in the background would use other files. "
        + "Set it for your Windows user in the Environment Variables dialog, or run: setx {0} \"value\". Then open the settings window again.";
    public const string PathOnlyInWindowMany =
        "The environment variables {0} are set only for this window, so Run in the background would use other files. "
        + "Set each one for your Windows user in the Environment Variables dialog, or run: setx NAME \"value\". Then open the settings window again.";
    public const string PathDiffersOne =
        "The environment variable {0} has another value for your Windows user than for this window, so Run in the background would use other files. "
        + "Give it the same value in the Environment Variables dialog, or run: setx {0} \"value\". Then open the settings window again.";
    public const string PathDiffersMany =
        "The environment variables {0} have other values for your Windows user than for this window, so Run in the background would use other files. "
        + "Give them the same values in the Environment Variables dialog, or run: setx NAME \"value\". Then open the settings window again.";

    public const string NotSavedForUser =
        "{0} is set only for this window, so calendar padding running in the background can't see it. "
        + "Set it for your Windows user in the Environment Variables dialog, or run: setx {0} \"value\".";
    public const string NotInEntry =
        "{0} is set in this terminal but wasn't when Run in the background was turned on. Turn Run in the background off and on again to pass it on.";
    public const string VariableNotSet = "Set the environment variable {0} on this computer. This calendar needs it.";
    public const string VariableNotAUrl = "The environment variable {0} doesn't hold a web address. Set it to the calendar's https:// address.";
    public const string VariableNotHttps = "The environment variable {0} holds an address that doesn't start with https://. Use the calendar's https:// address.";

    // The refusal for variables the service needs that are set only for this window.
    public static string OnlyInWindow(IReadOnlyList<string> names) =>
        names.Count == 1 ? string.Format(OnlyInWindowOne, names[0]) : string.Format(OnlyInWindowMany, string.Join(NameSeparator, names));

    // The reason Run in the background can't be used when the settings file or data folder variable is set only for this window.
    public static string PathsOnlyInWindow(IReadOnlyList<string> names) =>
        names.Count == 1
            ? string.Format(PathOnlyInWindowOne, names[0])
            : string.Format(PathOnlyInWindowMany, string.Join(PathNameSeparator, names));

    // The reason Run in the background can't be used when the settings file or data folder variable has another value for
    // the Windows user than for this window.
    public static string PathsDifferFromSaved(IReadOnlyList<string> names) =>
        names.Count == 1
            ? string.Format(PathDiffersOne, names[0])
            : string.Format(PathDiffersMany, string.Join(PathNameSeparator, names));
}
