using CalendarPadding.Tray;

namespace CalendarPadding.Tests;

internal sealed class FakeTrayIcon : ITrayIcon
{
    public List<TrayView> Updates { get; } = [];

    public bool Disposed { get; private set; }

    public int DisposeThreadId { get; private set; }

    public void Update(TrayView view) => Updates.Add(view);

    public void Dispose()
    {
        Disposed = true;
        DisposeThreadId = Environment.CurrentManagedThreadId;
    }
}
