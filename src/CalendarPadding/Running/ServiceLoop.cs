using CalendarPadding.Settings;
using Microsoft.Extensions.Logging;

namespace CalendarPadding.Running;

public interface IServiceRunner
{
    Task<RunResult> RunPollAsync(CancellationToken ct);

    IReadOnlyList<string> NeedsSignIn => [];
}

// reportSettings is told why the saved settings are not in use, and null once they are. build gets the same poll history each time.
public sealed class ServiceLoop(
    Func<PaddingSettings, PollHistory, IServiceRunner> build,
    Func<string, PaddingSettings> load,
    string settingsPath,
    ILogger logger,
    Func<TimeSpan, CancellationToken, Task> delay,
    Func<PaddingSettings, string, bool>? isSignedIn = null,
    Action<string?>? reportSettings = null,
    CheckNow? checkNow = null)
{
    private readonly PollHistory _history = new();
    private IServiceRunner? _runner;
    private PaddingSettings? _settings;
    private string _failedRecheck = string.Empty;
    private int _pollMinutes;
    private long _seenWriteTime;
    private string _loggedKey = string.Empty;
    private bool _retryBuild;

    public async Task RunAsync(CancellationToken ct)
    {
        while (!StartChecked())
        {
            await delay(TimeSpan.FromMinutes(_pollMinutes), ct);
        }
        reportSettings?.Invoke(null);
        while (!ct.IsCancellationRequested)
        {
            checkNow?.BeginCheck();
            try
            {
                Reload();
                IncludeNewSignIns();
                try
                {
                    await _runner!.RunPollAsync(ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogError(Constants.RunFailedMessage, ErrorText.Describe(ex));
                }
            }
            finally
            {
                checkNow?.EndCheck();
            }
            await delay(TimeSpan.FromMinutes(_pollMinutes), ct);
        }
    }

    private bool StartChecked()
    {
        checkNow?.BeginCheck();
        try
        {
            return TryStart();
        }
        finally
        {
            checkNow?.EndCheck();
        }
    }

    // Loads and builds the settings. On failure, reports and logs why, sets the wait before the next try to the settings'
    // poll interval (one minute when they don't load), and returns false.
    private bool TryStart()
    {
        _seenWriteTime = SettingsFile.LastWriteOf(settingsPath);
        _pollMinutes = Constants.MinPollMinutes;
        try
        {
            var settings = load(settingsPath);
            _pollMinutes = Math.Max(settings.PollMinutes, Constants.MinPollMinutes);
            Apply(settings);
            return true;
        }
        catch (Exception ex)
        {
            var reason = SettingsErrorStatus.Describe(ex);
            reportSettings?.Invoke(reason);
            LogOnce(reason, () => logger.LogError(BackgroundConstants.StartFailedMessage, _pollMinutes, reason));
            return false;
        }
    }

    private void Apply(PaddingSettings settings)
    {
        _runner = build(settings, _history);
        _settings = settings;
        _pollMinutes = settings.PollMinutes;
    }

    private bool IsSignedInSafely(string key)
    {
        try
        {
            return isSignedIn!(_settings!, key);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void IncludeNewSignIns()
    {
        if (isSignedIn is null || _runner!.NeedsSignIn.Count == 0)
        {
            return;
        }
        var signedIn = _runner.NeedsSignIn.Where(IsSignedInSafely).ToList();
        if (signedIn.Count == 0)
        {
            return;
        }
        try
        {
            Apply(_settings!);
            foreach (var key in signedIn)
            {
                logger.LogInformation(Constants.CalendarSignedInMessage, key);
            }
            _failedRecheck = string.Empty;
        }
        catch (Exception ex)
        {
            var failure = string.Join(Constants.KeyListSeparator, signedIn);
            if (failure != _failedRecheck)
            {
                _failedRecheck = failure;
                logger.LogError(Constants.CalendarIncludeFailedMessage, failure, ErrorText.Describe(ex));
            }
        }
    }

    // Loads and builds the settings when the file changed, and at every poll after a failure that wasn't a read failure.
    private void Reload()
    {
        var writeTime = SettingsFile.LastWriteOf(settingsPath);
        if (writeTime == _seenWriteTime && !_retryBuild)
        {
            return;
        }
        var previous = _seenWriteTime;
        _seenWriteTime = writeTime;
        try
        {
            Apply(load(settingsPath));
            _retryBuild = false;
            _loggedKey = string.Empty;
            reportSettings?.Invoke(null);
            logger.LogInformation(Constants.SettingsReloadedMessage);
        }
        catch (SettingsException ex)
        {
            var reason = SettingsErrorStatus.Describe(ex);
            if (ex.ReadFailed)
            {
                _seenWriteTime = previous;
            }
            else
            {
                _retryBuild = true;
                reportSettings?.Invoke(reason);
            }
            LogOnce(string.Join(Constants.LogOnceKeySeparator, writeTime, ex.ReadFailed, reason), () =>
            {
                foreach (var error in ex.Errors)
                {
                    logger.LogError(Constants.SettingsNotReloadedError, error);
                }
            });
        }
        catch (Exception ex)
        {
            var reason = ErrorText.Describe(ex);
            _retryBuild = true;
            reportSettings?.Invoke(reason);
            LogOnce(string.Join(Constants.LogOnceKeySeparator, writeTime, Constants.LogOnceOtherFailure, reason),
                () => logger.LogError(Constants.SettingsNotReloadedReason, reason));
        }
    }

    private void LogOnce(string key, Action log)
    {
        if (key == _loggedKey)
        {
            return;
        }
        _loggedKey = key;
        log();
    }
}
