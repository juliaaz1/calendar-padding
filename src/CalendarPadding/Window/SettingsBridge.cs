using System.Globalization;
using System.Text.Json;
using CalendarPadding.Running;
using CalendarPadding.Security;
using CalendarPadding.Settings;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Window;

// Answers the settings page's messages. Each request is JSON {id, type, ...}; each reply is {id, ok, error?, ...}.
// processEnv reads this computer's environment variables. nonce is the value the page was served with; requests without it
// are refused. startWait is how long start waits to see the service run, counted in polls; pollWait waits between polls.
internal sealed class SettingsBridge(
    BridgePaths paths,
    IClock clock,
    SignInCoordinator signIns,
    IServiceControl service,
    IBlockOperations blocks,
    GoogleClientSecretStore googleSecret,
    Func<string, string?> processEnv,
    string nonce,
    TimeSpan? startWait = null,
    Func<TimeSpan, CancellationToken, Task>? pollWait = null)
{
    private static readonly InstantPattern StatusTime = InstantPattern.CreateWithInvariantCulture(Constants.StatusTimeFormat);
    private static readonly TimeSpan StartPoll = TimeSpan.FromMilliseconds(BridgeConstants.StartPollMilliseconds);
    private readonly int _startPolls =
        (int)Math.Ceiling((startWait ?? TimeSpan.FromMilliseconds(BridgeConstants.StartWaitMilliseconds)) / StartPoll);
    private readonly Func<TimeSpan, CancellationToken, Task> _pollWait = pollWait ?? ((wait, ct) => Task.Delay(wait, ct));
    private readonly Lock _gate = new();
    private bool _removing;
    private Instant? _stillStartingAt;
    private volatile bool _dirty;

    // True while the page reports changes that are not saved.
    public bool HasUnsavedChanges => _dirty;

    public async Task<string> HandleAsync(string requestJson, CancellationToken ct)
    {
        BridgeRequest? request;
        try
        {
            request = JsonSerializer.Deserialize(requestJson, BridgeJsonContext.Default.BridgeRequest);
        }
        catch (JsonException)
        {
            request = null;
        }
        var reply = request is null ? Failed(BridgeConstants.BadRequest)
            : !BridgeNonce.Matches(nonce, request.Nonce) ? Failed(BridgeConstants.NotFromThePage)
            : await AnswerAsync(request, ct);
        reply.Id = request?.Id;
        return JsonSerializer.Serialize(reply, BridgeJsonContext.Default.BridgeReply);
    }

    private async Task<BridgeReply> AnswerAsync(BridgeRequest request, CancellationToken ct)
    {
        try
        {
            return request.Type switch
            {
                BridgeConstants.TypeReady => new BridgeReply { Ok = true, Type = BridgeConstants.ReplyHello },
                BridgeConstants.TypeDone => new BridgeReply { Ok = true },
                BridgeConstants.TypeOpen => Open(),
                BridgeConstants.TypeValidate => Validate(request),
                BridgeConstants.TypeSave => Save(request),
                BridgeConstants.TypeStartFromDefaults => StartFromDefaults(),
                BridgeConstants.TypeStatus => Status(),
                BridgeConstants.TypeSignIn => await SignInAsync(request, ct),
                BridgeConstants.TypeCancelSignIn => new BridgeReply { Ok = true, Cancelled = signIns.Cancel() },
                BridgeConstants.TypeSignOut => await SignOutAsync(request),
                BridgeConstants.TypeSignedIn => new BridgeReply { Ok = true, Calendars = WithLastCheck(signIns.List(), ReadStatusOrNull()) },
                BridgeConstants.TypeCountBlocks => new BridgeReply { Ok = true, Count = await blocks.CountAsync(ct) },
                BridgeConstants.TypeRemoveAll => await RemoveAllAsync(ct),
                BridgeConstants.TypeBackground => Background(),
                BridgeConstants.TypeSetBackground => await SetBackgroundAsync(request, ct),
                BridgeConstants.TypeStart => await StartAsync(ct),
                BridgeConstants.TypeStop => Stop(),
                BridgeConstants.TypeZones => new BridgeReply { Ok = true, Zones = TimeZoneList.All(clock.GetCurrentInstant()) },
                BridgeConstants.TypeSetGoogleSecret => SetGoogleSecret(request),
                BridgeConstants.TypeClearGoogleSecret => ClearGoogleSecret(),
                BridgeConstants.TypeDirty => SetDirty(request),
                BridgeConstants.TypeClose => SetDirty(false),
                _ => Failed(BridgeConstants.UnknownRequest)
            };
        }
        catch (Exception ex)
        {
            return Failed(PlainError(ex));
        }
    }

    // ex in the words the status line uses for a check error.
    private static string PlainError(Exception ex) => StatusText.ForCheckError(ErrorText.Describe(ex))!;

    private BridgeReply Open()
    {
        var opened = SettingsFile.Open(paths.SettingsFile);
        return new BridgeReply
        {
            Ok = true,
            Document = opened.Document,
            Errors = FieldErrors.From(opened.Errors, opened.Document),
            HasOwnComments = opened.HasOwnComments,
            Exists = opened.Exists,
            LastWrite = Ticks(opened.LastWrite),
            Paths = new FilePaths(paths.SettingsFile, paths.DataFolder),
            GoogleSecretSaved = GoogleSecretSaved(),
            MicrosoftAppId = MicrosoftAppIdSource(opened.Document),
            ConnectionEnvironment = ConnectionEnvironment()
        };
    }

    // The connection values set by environment variables the service gets, with the value for each app ID and the tenant.
    private List<EnvironmentValue> ConnectionEnvironment()
    {
        var serviceEnv = ServiceEnvironmentOrWindow().Get;
        return BridgeConstants.ConnectionVariables
            .Where(v => !string.IsNullOrWhiteSpace(serviceEnv(v.Variable)))
            .Select(v => v with { Value = v.Field == BridgeConstants.GoogleSecretField ? null : serviceEnv(v.Variable)!.Trim() })
            .ToList();
    }

    // The environment the service gets, or this window's when that can't be read.
    private ServiceEnvironment ServiceEnvironmentOrWindow()
    {
        try
        {
            return service.ReadServiceEnvironment() ?? new ServiceEnvironment(processEnv, ServiceEnvironmentSource.Window);
        }
        catch (Exception)
        {
            return new ServiceEnvironment(processEnv, ServiceEnvironmentSource.Window);
        }
    }

    // Where the Microsoft app ID comes from: an environment variable, the settings, or nowhere.
    private string MicrosoftAppIdSource(SettingsDocument? document) =>
        !string.IsNullOrWhiteSpace(processEnv(Constants.MsClientIdEnv)) ? BridgeConstants.AppIdFromEnvironment
        : !string.IsNullOrWhiteSpace(document?.Connection?.MicrosoftClientId) ? BridgeConstants.AppIdFromSettings
        : BridgeConstants.AppIdMissing;

    private BridgeReply Validate(BridgeRequest request)
    {
        if (request.Document is not { } document)
        {
            return Failed(BridgeConstants.BadRequest);
        }
        PaddingSettings settings;
        try
        {
            settings = SettingsLoader.Load(paths.SettingsFile, SettingsWriter.ToYaml(document));
        }
        catch (SettingsException ex)
        {
            return new BridgeReply { Ok = true, Errors = FieldErrors.From(ex.Errors, document) };
        }
        return new BridgeReply { Ok = true, Errors = ConnectionErrors(settings) };
    }

    // The values the service would find missing or unusable at its start, each at its field in window words. Checked in the
    // environment the service gets.
    private List<FieldError> ConnectionErrors(PaddingSettings settings)
    {
        var serviceEnv = ServiceEnvironmentOrWindow();
        IReadOnlyList<MissingConnection> missing;
        IReadOnlyList<CalendarVariableIssue> calendars;
        try
        {
            missing = ConnectionCheck.Missing(
                settings,
                EffectiveEnvironment.WithGoogleSecret(EffectiveEnvironment.Create(serviceEnv.Get, settings.Connection), googleSecret));
            calendars = CalendarVariables.Check(settings, serviceEnv.Get);
        }
        catch (Exception)
        {
            return [];
        }
        var errors = missing.Select(m => m switch
        {
            MissingConnection.MicrosoftAppId => new FieldError(
                BridgeConstants.MicrosoftAppIdPath, OnlyInWindowText(Constants.MsClientIdEnv, serviceEnv) ?? BridgeConstants.MicrosoftAppIdNeeded),
            MissingConnection.GoogleAppId => new FieldError(
                BridgeConstants.GoogleAppIdPath, OnlyInWindowText(Constants.GoogleClientIdEnv, serviceEnv) ?? BridgeConstants.GoogleAppIdNeeded),
            _ => new FieldError(
                BridgeConstants.GoogleSecretPath, OnlyInWindowText(Constants.GoogleClientSecretEnv, serviceEnv) ?? BridgeConstants.GoogleSecretNeeded)
        }).ToList();
        errors.AddRange(calendars.Select(issue => new FieldError(
            SettingNames.Field(SettingNames.Item(SettingNames.ExtraCalendars, issue.Index), issue.Setting),
            issue.Problem switch
            {
                CalendarVariableProblem.NotSet => OnlyInWindowText(issue.Variable, serviceEnv)
                    ?? string.Format(EnvironmentText.VariableNotSet, issue.Variable),
                CalendarVariableProblem.NotAUrl => string.Format(EnvironmentText.VariableNotAUrl, issue.Variable),
                _ => string.Format(EnvironmentText.VariableNotHttps, issue.Variable)
            })));
        return errors;
    }

    // The words for a variable the service doesn't get but this window has, or null when that isn't the case.
    private string? OnlyInWindowText(string variable, ServiceEnvironment serviceEnv) =>
        serviceEnv.Source == ServiceEnvironmentSource.Window || string.IsNullOrWhiteSpace(processEnv(variable))
            ? null
            : string.Format(
                serviceEnv.Source == ServiceEnvironmentSource.Entry ? EnvironmentText.NotInEntry : EnvironmentText.NotSavedForUser, variable);

    private BridgeReply Save(BridgeRequest request)
    {
        if (request.Document is not { } document
            || !long.TryParse(request.ExpectedLastWrite, NumberStyles.None, CultureInfo.InvariantCulture, out var expected))
        {
            return Failed(BridgeConstants.BadRequest);
        }
        var saved = SettingsFile.Save(paths.SettingsFile, document, expected);
        return new BridgeReply
        {
            Ok = true,
            Saved = saved.Saved,
            ChangedOnDisk = saved.ChangedOnDisk,
            Errors = FieldErrors.From(saved.Errors, document),
            LastWrite = Ticks(saved.NewLastWrite),
            MicrosoftAppId = saved.Saved ? MicrosoftAppIdSource(document) : null
        };
    }

    // Stops a running service, then writes the defaults.
    private BridgeReply StartFromDefaults()
    {
        var wasRunning = IsRunningOrFalse();
        if (wasRunning && !service.TryStop())
        {
            return new BridgeReply { Ok = false, Error = BridgeConstants.DefaultsNotWritten, Running = true };
        }
        bool? stopped = wasRunning ? true : null;
        var saved = SettingsFile.StartFromDefaults(paths.SettingsFile);
        if (!saved.Saved)
        {
            return new BridgeReply
            {
                Ok = true, Saved = false, Stopped = stopped, Errors = FieldErrors.From(saved.Errors, null), LastWrite = Ticks(saved.NewLastWrite)
            };
        }
        var reply = Open();
        reply.Saved = true;
        reply.Stopped = stopped;
        return reply;
    }

    private BridgeReply Status()
    {
        var folderError = service.DataFolderProblem();
        var status = ReadStatusOrNull();
        var running = IsRunningOrFalse();
        var check = LastCheck(status);
        var settingsError = StatusText.ForSettingsError(status?.SettingsError);
        var settingsSaved = settingsError is not null && SettingsSavedSince(status!);
        if (settingsSaved)
        {
            settingsError = null;
            check = new CheckView(null, null, false);
        }
        var state = running ? BridgeConstants.StateRunning
            : check.Ok == false || settingsError is not null ? BridgeConstants.StateFailed
            : BridgeConstants.StateStopped;
        return new BridgeReply
        {
            Ok = true,
            State = state,
            LastCheckUtc = status?.LastCheckUtc,
            LastCheckOk = check.Ok,
            LastCheckError = check.Error,
            SettingsError = settingsError,
            SignedInSinceCheck = check.SignedInSince ? true : null,
            SettingsSavedSinceCheck = settingsSaved ? true : null,
            Created = status?.Created,
            Updated = status?.Updated,
            Deleted = status?.Deleted,
            PollMinutes = status?.PollMinutes,
            NeedsSignIn = status?.NeedsSignIn,
            Stale = IsStale(status),
            BackgroundOn = !running && !Starting() && EnabledHereOrFalse() ? true : null,
            FolderError = folderError,
            DataFolder = paths.ServiceDataFolder
        };
    }

    // Ok and Error are the last check's result in the window's words. SignedInSince is true when the check failed only on
    // sign-ins that were made again after it; Ok and Error are then left out.
    private sealed record CheckView(bool? Ok, string? Error, bool SignedInSince);

    private CheckView LastCheck(RunStatus? status)
    {
        if (status is null)
        {
            return new CheckView(null, null, false);
        }
        if (status.CalendarErrors is not { Length: > 0 } errors)
        {
            return new CheckView(status.Ok, StatusText.ForCheckError(status.Error), false);
        }
        var calendars = SignInsOrNull();
        var open = errors.Where(e => !SignedInAgain(e, calendars, status)).Select(e => AsSavedNow(e, calendars)).ToList();
        if (open.Count == 0 && !status.Ok)
        {
            return new CheckView(null, null, true);
        }
        return new CheckView(status.Ok, open.Count > 0 ? StatusText.ForCalendarError(open[0]) : StatusText.ForCheckError(status.Error), false);
    }

    // The error in the window's words of a status written by a check, giving the first calendar's error when there is one.
    private static string? CheckErrorText(RunStatus status) =>
        status.CalendarErrors is { Length: > 0 } errors ? StatusText.ForCalendarError(errors[0]) : StatusText.ForCheckError(status.Error);

    private IReadOnlyList<CalendarSignIn>? SignInsOrNull()
    {
        try
        {
            return signIns.List();
        }
        catch (Exception)
        {
            return null;
        }
    }

    // True when error is a sign-in problem and that calendar's saved sign-in is usable and newer than the check.
    private static bool SignedInAgain(CalendarError error, IReadOnlyList<CalendarSignIn>? calendars, RunStatus status) =>
        error.SignIn is not null
        && calendars?.FirstOrDefault(c => c.Key.Equals(error.Calendar, StringComparison.OrdinalIgnoreCase)) is
            { State: BridgeConstants.SignedIn } calendar
        && SavedSince(calendar, status);

    // A sign-in error of a calendar that is now signed out, or whose saved sign-in is now for another app ID or tenant,
    // named as missing or mismatch.
    private static CalendarError AsSavedNow(CalendarError error, IReadOnlyList<CalendarSignIn>? calendars)
    {
        var state = error.SignIn is null
            ? null
            : calendars?.FirstOrDefault(c => c.Key.Equals(error.Calendar, StringComparison.OrdinalIgnoreCase))?.State;
        return state switch
        {
            BridgeConstants.SignedOut => error with { SignIn = Constants.SignInMissingStatus },
            BridgeConstants.SignInMismatchState => error with { SignIn = Constants.SignInMismatchStatus },
            _ => error
        };
    }

    private static bool SavedSince(CalendarSignIn calendar, RunStatus status) =>
        calendar.SavedAtUtc is { } saved
        && ParseTime(status.LastCheckUtc) is { } checkedAt
        && Instant.FromDateTimeUtc(DateTime.SpecifyKind(saved, DateTimeKind.Utc)) > checkedAt;

    // Marks each signed-in calendar whose saved sign-in the last check couldn't use, and that wasn't made again since, as
    // expired, mismatch or unusable.
    private static IReadOnlyList<CalendarSignIn> WithLastCheck(IReadOnlyList<CalendarSignIn> calendars, RunStatus? status)
    {
        if (status?.CalendarErrors is not { Length: > 0 } errors)
        {
            return calendars;
        }
        return calendars.Select(c =>
            c.State == BridgeConstants.SignedIn
            && errors.FirstOrDefault(e => e.SignIn is not null && e.Calendar.Equals(c.Key, StringComparison.OrdinalIgnoreCase)) is { } error
            && !SavedSince(c, status)
                ? c with
                {
                    State = error.SignIn switch
                    {
                        Constants.SignInExpiredStatus => BridgeConstants.SignInExpiredState,
                        Constants.SignInMismatchStatus => BridgeConstants.SignInMismatchState,
                        _ => BridgeConstants.SignInUnusableState
                    }
                }
                : c).ToList();
    }

    // True when the window and the service use the same settings file, it was saved more than a second after the service
    // last tried it, and it loads with no connection errors.
    private bool SettingsSavedSince(RunStatus status)
    {
        if (paths.BackgroundUnavailableReason is not null
            || ParseTime(status.SettingsErrorUtc) is not { } failedAt
            || !File.Exists(paths.SettingsFile))
        {
            return false;
        }
        var savedAt = Instant.FromDateTimeUtc(File.GetLastWriteTimeUtc(paths.SettingsFile));
        if (savedAt <= failedAt + Duration.FromSeconds(BridgeConstants.StatusTimeSlackSeconds))
        {
            return false;
        }
        try
        {
            return ConnectionErrors(SettingsLoader.Load(paths.SettingsFile)).Count == 0;
        }
        catch (SettingsException)
        {
            return false;
        }
    }

    private static Instant? ParseTime(string? text) =>
        text is not null && StatusTime.Parse(text) is { Success: true } parsed ? parsed.Value : null;

    // A status file or lock that can't be read counts as no status and not running.
    private RunStatus? ReadStatusOrNull()
    {
        try
        {
            return service.ReadStatus();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private bool EnabledHereOrFalse()
    {
        try
        {
            return service.ReadBackground().EnabledHere;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private bool IsRunningOrFalse()
    {
        try
        {
            return service.IsRunning();
        }
        catch (Exception)
        {
            return false;
        }
    }

    // True when there is no last check or it is older than the longer of two poll intervals and five minutes.
    private bool IsStale(RunStatus? status)
    {
        if (status is null)
        {
            return true;
        }
        var parsed = StatusTime.Parse(status.LastCheckUtc);
        if (!parsed.Success)
        {
            return true;
        }
        var polls = BridgeConstants.StalePolls * (long)Math.Max(status.PollMinutes, Constants.MinPollMinutes);
        var limit = Duration.FromMinutes(Math.Max(polls, BridgeConstants.StaleMinimumMinutes));
        return clock.GetCurrentInstant() - parsed.Value > limit;
    }

    private async Task<BridgeReply> SignInAsync(BridgeRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Key))
        {
            return Failed(BridgeConstants.BadRequest);
        }
        return await signIns.SignInAsync(request.Key, ct) switch
        {
            SignInOutcome.SignedIn => new BridgeReply { Ok = true },
            SignInOutcome.Busy => Failed(BridgeConstants.SignInBusy),
            SignInOutcome.TimedOut => Failed(string.Format(
                CultureInfo.InvariantCulture, BridgeConstants.SignInTimedOut, BridgeConstants.SignInTimeoutMinutes)),
            _ => new BridgeReply { Ok = false, Error = BridgeConstants.SignInCancelled, Cancelled = true }
        };
    }

    private async Task<BridgeReply> SignOutAsync(BridgeRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Key))
        {
            return Failed(BridgeConstants.BadRequest);
        }
        return await signIns.SignOutAsync(request.Key) ? new BridgeReply { Ok = true } : Failed(BridgeConstants.SignInBusy);
    }

    // Holds the run locks while removing.
    private async Task<BridgeReply> RemoveAllAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            if (_removing)
            {
                return Failed(BridgeConstants.RemovingBlocks);
            }
            _removing = true;
        }
        try
        {
            using var held = service.TryHoldRunLock();
            if (held is null)
            {
                return new BridgeReply { Ok = false, Error = BridgeConstants.StopBeforeRemoving, Running = true };
            }
            var removed = await blocks.RemoveAllAsync(ct);
            return new BridgeReply { Ok = true, Count = removed.Count, SomeMayRemain = removed.SomeMayRemain };
        }
        finally
        {
            lock (_gate)
            {
                _removing = false;
            }
        }
    }

    private BridgeReply Background()
    {
        var entry = service.ReadBackground();
        return new BridgeReply
        {
            Ok = true,
            Available = paths.SwitchUnavailableReason is null,
            StartAvailable = paths.BackgroundUnavailableReason is null,
            Reason = paths.SwitchUnavailableReason,
            Enabled = entry.Enabled,
            EnabledHere = entry.EnabledHere,
            OtherPath = entry.OtherPath,
            Running = IsRunningOrFalse()
        };
    }

    // Turning it on waits, as start does, for the service to run. That includes a service the system starts after
    // turning it on stopped the one that ran.
    private async Task<BridgeReply> SetBackgroundAsync(BridgeRequest request, CancellationToken ct)
    {
        if (request.Enabled is not { } enabled)
        {
            return Failed(BridgeConstants.BadRequest);
        }
        if (paths.SwitchUnavailableReason is { } reason)
        {
            return Failed(reason);
        }
        var started = clock.GetCurrentInstant();
        ILaunchedProcess? child;
        bool wasRunning;
        bool stoppedForSystem;
        try
        {
            lock (_gate)
            {
                if (_removing)
                {
                    return Failed(BridgeConstants.RemovingBlocks);
                }
                wasRunning = IsRunningOrFalse();
                child = service.SetBackground(enabled);
                stoppedForSystem = enabled && wasRunning && !IsRunningOrFalse();
            }
        }
        catch (Exception ex) when (enabled && EnabledHereOrFalse())
        {
            var state = Background();
            state.Ok = false;
            state.Error = string.Format(BridgeConstants.BackgroundOnStartFailed, PlainError(ex));
            return state;
        }
        catch (PaddingConfigurationException ex)
        {
            return Failed(ex.Message);
        }
        catch (Exception ex)
        {
            return Failed(string.Format(
                enabled ? BridgeConstants.BackgroundOnFailed : BridgeConstants.BackgroundOffFailed, PlainError(ex)));
        }
        using (child)
        {
            if (enabled && (!wasRunning || stoppedForSystem) && await WaitForStartAsync(child, started, ct) == StartOutcome.StillStarting)
            {
                MarkStillStarting();
            }
        }
        return Background();
    }

    // Starts the service and waits a few seconds to see it run. A service that stops at once gives the reason it left in status.json.
    private async Task<BridgeReply> StartAsync(CancellationToken ct)
    {
        if (paths.BackgroundUnavailableReason is { } reason)
        {
            return Failed(reason);
        }
        var started = clock.GetCurrentInstant();
        ILaunchedProcess? child;
        lock (_gate)
        {
            if (_removing)
            {
                return Failed(BridgeConstants.RemovingBlocks);
            }
            if (service.IsRunning())
            {
                return new BridgeReply { Ok = true, Running = true };
            }
            child = service.Start();
        }
        using (child)
        {
            switch (await WaitForStartAsync(child, started, ct))
            {
                case StartOutcome.Running:
                    return new BridgeReply { Ok = true, Running = true };
                case StartOutcome.RunningWithoutSettings:
                    return new BridgeReply
                    {
                        Ok = false,
                        Error = string.Format(BridgeConstants.RunningWithoutSettings, SettingsErrorSince(ReadStatusOrNull(), started)),
                        Running = true
                    };
                case StartOutcome.Stopped:
                    return new BridgeReply { Ok = false, Error = StoppedReason(started), Running = false };
                default:
                    MarkStillStarting();
                    return new BridgeReply { Ok = true };
            }
        }
    }

    private void MarkStillStarting()
    {
        lock (_gate)
        {
            _stillStartingAt = clock.GetCurrentInstant();
        }
    }

    // True for StartingGraceSeconds after a start from this window replied that the service was still starting.
    private bool Starting()
    {
        lock (_gate)
        {
            return _stillStartingAt is { } at
                && clock.GetCurrentInstant() < at + Duration.FromSeconds(BridgeConstants.StartingGraceSeconds);
        }
    }

    // Waits until the service has checked since started, the started process ends, a service seen running stops, or the wait is over.
    private async Task<StartOutcome> WaitForStartAsync(ILaunchedProcess? child, Instant started, CancellationToken ct)
    {
        var seenRunning = false;
        for (var polls = 0; ; polls++)
        {
            var running = IsRunningOrFalse();
            if (child is { HasExited: true } || (seenRunning && !running))
            {
                return running ? StartOutcome.Running : StartOutcome.Stopped;
            }
            seenRunning |= running;
            if (running && CheckedSince(ReadStatusOrNull(), started))
            {
                return StartOutcome.Running;
            }
            if (polls >= _startPolls)
            {
                return !running ? StartOutcome.StillStarting
                    : SettingsErrorSince(ReadStatusOrNull(), started) is not null ? StartOutcome.RunningWithoutSettings
                    : StartOutcome.Running;
            }
            await _pollWait(StartPoll, ct);
        }
    }

    // Whether status was written by a check at or after started, with the saved settings in use.
    private static bool CheckedSince(RunStatus? status, Instant started) =>
        status is { SettingsError: null } && WrittenSince(status.LastCheckUtc, started);

    private static bool WrittenSince(string? time, Instant started) =>
        ParseTime(time) is { } at && at >= started - Duration.FromSeconds(BridgeConstants.StatusTimeSlackSeconds);

    // The settings error in status in the window's words, when it was written at or after started. Else null.
    private static string? SettingsErrorSince(RunStatus? status, Instant started) =>
        status?.SettingsError is { } settingsError && WrittenSince(status.SettingsErrorUtc, started)
            ? StatusText.ForSettingsError(settingsError)
            : null;

    // Why a service that was started at started stopped: a settings error or the error of a check, either written since then.
    private string StoppedReason(Instant started)
    {
        var status = ReadStatusOrNull();
        var reason = SettingsErrorSince(status, started);
        if (reason is null && status is { Ok: false } && WrittenSince(status.LastCheckUtc, started))
        {
            reason = CheckErrorText(status);
        }
        return reason is null ? BridgeConstants.StoppedAfterStart : string.Format(BridgeConstants.StoppedAfterStartReason, reason);
    }

    private enum StartOutcome
    {
        Running,
        RunningWithoutSettings,
        Stopped,
        StillStarting
    }

    private BridgeReply Stop()
    {
        if (!service.IsRunning())
        {
            return new BridgeReply { Ok = true, Running = false };
        }
        return service.TryStop()
            ? new BridgeReply { Ok = true, Running = false }
            : new BridgeReply { Ok = false, Error = BridgeConstants.StopFailed, Running = true };
    }

    private BridgeReply SetGoogleSecret(BridgeRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Secret))
        {
            return Failed(BridgeConstants.GoogleSecretMissing);
        }
        googleSecret.Write(request.Secret.Trim());
        return new BridgeReply { Ok = true, GoogleSecretSaved = true };
    }

    private BridgeReply ClearGoogleSecret()
    {
        googleSecret.Delete();
        return new BridgeReply { Ok = true, GoogleSecretSaved = false };
    }

    private bool GoogleSecretSaved()
    {
        try
        {
            return googleSecret.Read() is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private BridgeReply SetDirty(BridgeRequest request) =>
        request.Dirty is { } dirty ? SetDirty(dirty) : Failed(BridgeConstants.BadRequest);

    private BridgeReply SetDirty(bool dirty)
    {
        _dirty = dirty;
        return new BridgeReply { Ok = true };
    }

    private static string Ticks(long ticks) => ticks.ToString(CultureInfo.InvariantCulture);

    private static BridgeReply Failed(string error) => new() { Ok = false, Error = error };
}
