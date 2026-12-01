namespace Erio.Providers;

internal static class ProviderText
{
    public static string Limit(string text, int maximumLength)
    {
        if (maximumLength < 1) throw new ArgumentOutOfRangeException(nameof(maximumLength));
        if (text.Length <= maximumLength) return text;
        var length = char.IsHighSurrogate(text[maximumLength - 1]) ? maximumLength - 1 : maximumLength;
        return text[..length];
    }
}
