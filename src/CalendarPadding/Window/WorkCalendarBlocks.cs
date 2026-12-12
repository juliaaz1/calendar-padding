using CalendarPadding.Auth;
using CalendarPadding.Calendars.Graph;
using CalendarPadding.Running;
using CalendarPadding.Security;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace CalendarPadding.Window;

internal interface IBlockOperations
{
    Task<int> CountAsync(CancellationToken ct);

    Task<RemovedBlocks> RemoveAllAsync(CancellationToken ct);
}

// How many blocks were removed, and whether the work calendar was read incompletely so that some may remain.
internal sealed record RemovedBlocks(int Count, bool SomeMayRemain);

// Finds and removes blocks on the work calendar the way the remove-all command does.
internal sealed class WorkCalendarBlocks(
    TokenStoreFactory stores, Func<string, string?> processEnv, string settingsPath, ILoggerFactory loggerFactory, IClock clock)
    : IBlockOperations
{
    public async Task<int> CountAsync(CancellationToken ct) => (await RunAsync(dryRun: true, ct)).Deleted;

    public async Task<RemovedBlocks> RemoveAllAsync(CancellationToken ct)
    {
        var result = await RunAsync(dryRun: false, ct);
        return new RemovedBlocks(result.Deleted, result.SomeMayRemain);
    }

    private async Task<RunResult> RunAsync(bool dryRun, CancellationToken ct)
    {
        PaddingSettings settings;
        try
        {
            settings = SettingsLoader.Load(settingsPath);
        }
        catch (SettingsException)
        {
            throw new PaddingConfigurationException(BridgeConstants.SettingsHaveErrors);
        }
        var env = EffectiveEnvironment.WithGoogleSecret(
            EffectiveEnvironment.Create(processEnv, settings.Connection), new GoogleClientSecretStore(stores));
        if (string.IsNullOrWhiteSpace(env(Constants.MsClientIdEnv)))
        {
            throw new PaddingConfigurationException(BridgeConstants.MicrosoftAppIdMissing);
        }
        stores.EnsureAvailable();
        var microsoft = new MicrosoftSignIn(loggerFactory.CreateLogger<MicrosoftSignIn>(), env, stores);
        if (!microsoft.HasSavedSignIn(Constants.WorkCalendarKey))
        {
            throw new PaddingConfigurationException(BridgeConstants.WorkNotSignedIn);
        }
        using var http = GraphClient.CreateHttpClient(microsoft.CreateTokenProvider(Constants.WorkCalendarKey));
        var work = new GraphCalendar(Constants.WorkCalendarKey, new GraphClient(http), settings, loggerFactory.CreateLogger<GraphCalendar>());
        var runner = new PaddingRunner(work, [], settings, clock, loggerFactory.CreateLogger<PaddingRunner>(), TextWriter.Null);
        return await runner.RemoveAllAsync(dryRun, ct);
    }
}
