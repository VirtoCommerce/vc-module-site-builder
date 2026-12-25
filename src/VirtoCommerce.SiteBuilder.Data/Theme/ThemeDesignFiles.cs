using System.Text;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>The limits of the files a theme's design is kept in.</summary>
public static class ThemeDesignFiles
{
    public const int MaxCssSize = 1024 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <returns>The UTF-8 size; -1 when the text cannot be written as UTF-8 (a lone surrogate).</returns>
    public static long GetSize(string content)
    {
        try
        {
            return StrictUtf8.GetByteCount(content ?? string.Empty);
        }
        catch (EncoderFallbackException)
        {
            return -1;
        }
    }
}
