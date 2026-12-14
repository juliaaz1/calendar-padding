namespace CalendarPadding.Tray;

internal enum TrayCommand
{
    OpenSettings,
    CheckNow,
    Stop
}

internal enum TrayItemKind
{
    Status,
    Separator,
    Command
}

internal sealed record TrayMenuItem(TrayItemKind Kind, string Text, TrayCommand? Command, bool Enabled);

internal sealed record TrayView(IReadOnlyList<string> StatusLines, bool NeedsAttention, string Tooltip, IReadOnlyList<TrayMenuItem> Menu);

internal interface ITrayHandler
{
    TrayView View();

    void Click();

    void Run(TrayCommand command);
}

// Update may be called from any thread.
internal interface ITrayIcon : IDisposable
{
    void Update(TrayView view);
}
