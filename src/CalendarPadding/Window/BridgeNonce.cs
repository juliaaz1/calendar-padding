using System.Security.Cryptography;
using System.Text;

namespace CalendarPadding.Window;

// A random value made each time the window opens. The page sends it with every message, and messages without it are refused.
internal static class BridgeNonce
{
    public static string Create() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(BridgeConstants.NonceBytes));

    // Compares in constant time.
    public static bool Matches(string expected, string? given) =>
        given is not null
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given));
}
