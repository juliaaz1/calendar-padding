namespace CalendarPadding.Security;

public static class EncryptionKeyReader
{
    public static byte[] Read(Func<string, string?> getEnv)
    {
        var text = getEnv(Constants.EncryptionKeyEnv);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new PaddingConfigurationException($"Environment variable {Constants.EncryptionKeyEnv} is not set.");
        }
        byte[] key;
        try
        {
            key = Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            throw new PaddingConfigurationException($"Environment variable {Constants.EncryptionKeyEnv} is not valid base64.");
        }
        if (key.Length != Constants.EncryptionKeyBytes)
        {
            throw new PaddingConfigurationException(
                $"Environment variable {Constants.EncryptionKeyEnv} must decode to {Constants.EncryptionKeyBytes} bytes, but decodes to {key.Length}.");
        }
        return key;
    }
}
