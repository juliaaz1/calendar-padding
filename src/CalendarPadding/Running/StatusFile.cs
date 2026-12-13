using System.Text.Json;
using System.Text.Json.Serialization;
using CalendarPadding.Security;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Running;

// SettingsError says why the saved settings are not in use, or is null when they are. SettingsErrorUtc is when the service last
// tried the saved settings and they failed. CalendarErrors says why each calendar that failed in the last check failed.
public sealed record RunStatus(
    string LastCheckUtc, bool Ok, int Created, int Updated, int Deleted, string? Error, int PollMinutes, int ProcessId,
    string[]? NeedsSignIn = null, string? SettingsError = null, string? SettingsErrorUtc = null, CalendarError[]? CalendarErrors = null);

// SignIn is missing, expired or mismatch when the calendar's saved sign-in could not be used, else null.
public sealed record CalendarError(string Calendar, string Error, string? SignIn = null)
{
    public static CalendarError For(string calendar, Exception ex) =>
        new(calendar, ErrorText.Describe(ex), ex is PaddingConfigurationException { SignIn: { } failure } ? SignInStatus(failure) : null);

    private static string SignInStatus(SignInFailure failure) => failure switch
    {
        SignInFailure.Expired => Constants.SignInExpiredStatus,
        SignInFailure.Mismatch => Constants.SignInMismatchStatus,
        _ => Constants.SignInMissingStatus
    };
}

// Error says why the saved settings are not in use. AtUtc is when the service last tried them.
public sealed record SettingsProblem(string Error, string AtUtc);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RunStatus))]
internal sealed partial class StatusJsonContext : JsonSerializerContext;

public static class StatusFile
{
    public static void Write(string dataDir, RunStatus status, ILogger logger)
    {
        try
        {
            PrivateFiles.WriteAtomically(
                Path.Combine(dataDir, Constants.StatusFileName),
                stream => JsonSerializer.Serialize(stream, status, StatusJsonContext.Default.RunStatus));
        }
        catch (Exception ex)
        {
            logger.LogWarning(Constants.StatusWriteFailed, ErrorText.Describe(ex));
        }
    }

    public static RunStatus? Read(string dataDir)
    {
        try
        {
            using var stream = new FileStream(
                Path.Combine(dataDir, Constants.StatusFileName), FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize(stream, StatusJsonContext.Default.RunStatus);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}

public sealed class StatusReporter(
    string dataDir, int pollMinutes, IClock clock, ILogger logger, IReadOnlyList<string>? needsSignIn = null,
    Func<SettingsProblem?>? settingsProblem = null)
{
    // A run with a calendar that failed is not ok.
    public void Report(RunResult result) =>
        StatusFile.Write(
            dataDir,
            Build(
                !result.Skipped && result.CalendarErrors is not { Count: > 0 },
                result.Created, result.Updated, result.Deleted, result.SkipReason, result.CalendarErrors),
            logger);

    // A saved sign-in that could not be used is also kept as that calendar's error.
    public void ReportFailure(Exception ex) =>
        StatusFile.Write(dataDir, Build(false, 0, 0, 0, ErrorText.Describe(ex), SignInErrors(ex)), logger);

    private static List<CalendarError>? SignInErrors(Exception ex) =>
        ex is PaddingConfigurationException { SignIn: not null, Calendar: { } calendar } ? [CalendarError.For(calendar, ex)] : null;

    private RunStatus Build(bool ok, int created, int updated, int deleted, string? error, IReadOnlyList<CalendarError>? calendarErrors)
    {
        var problem = settingsProblem?.Invoke();
        return new(InstantPattern.CreateWithInvariantCulture(Constants.StatusTimeFormat).Format(clock.GetCurrentInstant()),
            ok, created, updated, deleted, error, pollMinutes, Environment.ProcessId, needsSignIn?.ToArray() ?? [],
            problem?.Error, problem?.AtUtc, calendarErrors is { Count: > 0 } ? calendarErrors.ToArray() : null);
    }
}

public sealed class StatusReportingRunner(
    IServiceRunner inner, string dataDir, int pollMinutes, IClock clock, ILogger logger, IReadOnlyList<string>? needsSignIn = null,
    Func<SettingsProblem?>? settingsProblem = null)
    : IServiceRunner
{
    private readonly StatusReporter _reporter = new(dataDir, pollMinutes, clock, logger, needsSignIn, settingsProblem);

    public IReadOnlyList<string> NeedsSignIn => needsSignIn ?? [];

    public async Task<RunResult> RunPollAsync(CancellationToken ct)
    {
        RunResult result;
        try
        {
            result = await inner.RunPollAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _reporter.ReportFailure(ex);
            throw;
        }
        _reporter.Report(result);
        return result;
    }
}

// Keeps settingsError in status.json in step with whether the saved settings are in use.
public sealed class SettingsErrorStatus(string dataDir, IClock clock, ILogger logger)
{
    // Why the saved settings are not in use and when they were last tried, or null when they are in use.
    public SettingsProblem? Current { get; private set; }

    // Records the error with the current time. Writes status.json when the error changed. Null clears an error the file still holds.
    public void Report(string? error)
    {
        var now = InstantPattern.CreateWithInvariantCulture(Constants.StatusTimeFormat).Format(clock.GetCurrentInstant());
        var changed = error != Current?.Error;
        Current = error is null ? null : new SettingsProblem(error, now);
        if (error is not null && !changed)
        {
            return;
        }
        var existing = StatusFile.Read(dataDir);
        if (error is null && existing?.SettingsError is null)
        {
            return;
        }
        var status = existing is null
            ? new RunStatus(now, false, 0, 0, 0, null, Constants.DefaultPollMinutes, Environment.ProcessId, [], error, Current?.AtUtc)
            : existing with { SettingsError = error, SettingsErrorUtc = Current?.AtUtc };
        StatusFile.Write(dataDir, status, logger);
    }

    // The settings errors joined into one line, or the plain description of any other failure.
    public static string Describe(Exception ex) =>
        ex is SettingsException settings ? string.Join(Constants.SettingsErrorSeparator, settings.Errors) : ErrorText.Describe(ex);
}
