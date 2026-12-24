using VirtoCommerce.AssetsModule.Core.Services;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.SiteBuilder.Core.Theme;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// The platform's file extension whitelist, which the asset storage checks on each write: it refuses a file of a type the whitelist does not
/// name. A refusal is the platform's setup, not the content, so it is answered as a refused request that names the extension to add.
/// </summary>
public static class ThemeFileExtensions
{
    /// <summary>The page of the module's docs that lists the extensions the platform must allow.</summary>
    public const string SetupDocument = "docs/admin/setup.md";

    /// <summary>Checks every file before any is written, so a refused one leaves nothing half saved.</summary>
    /// <param name="fileExtensionService">Null checks nothing: the write itself is refused then.</param>
    /// <exception cref="ThemeValidationException">The whitelist refuses a file.</exception>
    public static async Task CheckAsync(IFileExtensionService fileExtensionService, IEnumerable<string> files)
    {
        if (fileExtensionService == null)
        {
            return;
        }

        var errors = new List<string>();
        foreach (var file in files.Distinct(StringComparer.Ordinal))
        {
            if (!await fileExtensionService.IsExtensionAllowedAsync(file))
            {
                errors.Add(GetRefusedError(file));
            }
        }

        if (errors.Count > 0)
        {
            throw new ThemeValidationException(errors);
        }
    }

    /// <exception cref="ThemeValidationException">The storage refused the file, for its extension or anything else.</exception>
    public static async Task WriteAsync(IThemeStorage storage, string file, string content)
    {
        try
        {
            await storage.WriteAsync(file, content);
        }
        catch (PlatformException ex)
        {
            // the platform throws the same exception for every refusal, so its own words tell which one it is
            throw new ThemeValidationException([$"{file}: the platform did not store the file: {ex.Message}"]);
        }
    }

    public static string GetRefusedError(string file)
    {
        var extension = Path.GetExtension(file);

        return $"{file}: the platform does not store files with the extension \"{extension}\": an administrator adds \"{extension}\" " +
               $"to the platform's file extension whitelist, as {SetupDocument} says.";
    }
}
