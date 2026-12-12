namespace CalendarPadding.Window;

internal interface ISignInService
{
    // Leaves the saved sign-in as it was unless the sign-in completes.
    Task SignInAsync(string key, CancellationToken ct);

    Task SignOutAsync(string key);

    IReadOnlyList<CalendarSignIn> List();
}

internal enum SignInOutcome
{
    SignedIn,
    Busy,
    Cancelled
}

// Runs one sign-in or sign-out at a time and stops a sign-in on cancel, on timeout, or when the window closes.
internal sealed class SignInCoordinator(ISignInService service, TimeSpan timeout)
{
    private readonly Lock _lock = new();
    private bool _busy;
    private CancellationTokenSource? _open;

    public async Task<SignInOutcome> SignInAsync(string key, CancellationToken windowClosing)
    {
        CancellationTokenSource open;
        lock (_lock)
        {
            if (_busy)
            {
                return SignInOutcome.Busy;
            }
            open = CancellationTokenSource.CreateLinkedTokenSource(windowClosing);
            _open = open;
            _busy = true;
        }
        try
        {
            open.CancelAfter(timeout);
            await service.SignInAsync(key, open.Token).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            return SignInOutcome.SignedIn;
        }
        catch (Exception) when (open.IsCancellationRequested)
        {
            return SignInOutcome.Cancelled;
        }
        finally
        {
            Release();
            open.Dispose();
        }
    }

    // True when a sign-in was open.
    public bool Cancel()
    {
        CancellationTokenSource? open;
        lock (_lock)
        {
            open = _open;
        }
        if (open is null)
        {
            return false;
        }
        try
        {
            open.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        return true;
    }

    // False while a sign-in or another sign-out is open.
    public async Task<bool> SignOutAsync(string key)
    {
        lock (_lock)
        {
            if (_busy)
            {
                return false;
            }
            _busy = true;
        }
        try
        {
            await service.SignOutAsync(key);
            return true;
        }
        finally
        {
            Release();
        }
    }

    public IReadOnlyList<CalendarSignIn> List() => service.List();

    private void Release()
    {
        lock (_lock)
        {
            _open = null;
            _busy = false;
        }
    }
}
