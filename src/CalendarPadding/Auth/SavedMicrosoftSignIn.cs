using System.Globalization;
using System.Text.Json;

namespace CalendarPadding.Auth;

// What a saved Microsoft sign-in holds, read from the sign-in library's saved cache: whether it has an account,
// when its newest access token was saved, the app IDs its tokens were made for and the tenants of its accounts.
public sealed class SavedMicrosoftSignIn
{
    private SavedMicrosoftSignIn(bool hasAccount, DateTime? savedAtUtc, IReadOnlyList<string> clientIds, IReadOnlyList<string> realms)
    {
        HasAccount = hasAccount;
        SavedAtUtc = savedAtUtc;
        ClientIds = clientIds;
        Realms = realms;
    }

    public bool HasAccount { get; }

    public DateTime? SavedAtUtc { get; }

    public IReadOnlyList<string> ClientIds { get; }

    public IReadOnlyList<string> Realms { get; }

    // Null when data is null or not a JSON object.
    public static SavedMicrosoftSignIn? Parse(byte[]? data)
    {
        if (data is null)
        {
            return null;
        }
        try
        {
            using var document = JsonDocument.Parse(data);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            var accounts = Entries(root, Constants.MsalAccountSection).ToList();
            var credentials = Constants.MsalCredentialSections.SelectMany(section => Entries(root, section)).ToList();
            var clientIds = credentials.Select(e => Text(e, Constants.MsalClientIdField)).OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var realms = accounts.Select(e => Text(e, Constants.MsalRealmField)).OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var savedAt = Entries(root, Constants.MsalAccessTokenSection)
                .Select(e => Text(e, Constants.MsalCachedAtField))
                .Select(text => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ? seconds : (long?)null)
                .Max();
            return new SavedMicrosoftSignIn(
                accounts.Count > 0,
                savedAt is { } s ? DateTime.UnixEpoch.AddSeconds(s) : null,
                clientIds,
                realms);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    // False when the sign-in was made for another app ID, or its accounts belong to another tenant than tenant allows.
    // A value the cache doesn't hold counts as a fit. A tenant given as a domain name allows any account but a personal one.
    public bool Fits(string? clientId, string tenant)
    {
        if (!string.IsNullOrWhiteSpace(clientId) && ClientIds.Count > 0
            && !ClientIds.Contains(clientId.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }
        return Realms.Count == 0 || Realms.Any(realm => TenantAllows(tenant.Trim(), realm));
    }

    // A personal account's realm is the personal-account tenant ID, or "consumers" when it signed in through that authority.
    private static bool TenantAllows(string tenant, string realm)
    {
        var consumer = realm.Equals(Constants.ConsumersRealm, StringComparison.OrdinalIgnoreCase)
            || realm.Equals(Constants.ConsumersTenant, StringComparison.OrdinalIgnoreCase);
        if (tenant.Equals(Constants.CommonTenant, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (tenant.Equals(Constants.ConsumersTenant, StringComparison.OrdinalIgnoreCase))
        {
            return consumer;
        }
        if (Guid.TryParse(tenant, out _))
        {
            return realm.Equals(tenant, StringComparison.OrdinalIgnoreCase);
        }
        return !consumer;
    }

    private static IEnumerable<JsonElement> Entries(JsonElement root, string section) =>
        root.TryGetProperty(section, out var entries) && entries.ValueKind == JsonValueKind.Object
            ? entries.EnumerateObject().Select(p => p.Value).Where(v => v.ValueKind == JsonValueKind.Object)
            : [];

    private static string? Text(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;
}
