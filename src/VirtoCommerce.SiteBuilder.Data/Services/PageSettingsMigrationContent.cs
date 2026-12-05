using VirtoCommerce.SiteBuilder.Core.GitContent;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Data.Services;

/// <summary>What the move and the rollback have in common for every document, wherever it is kept.</summary>
internal static class PageSettingsMigrationContent
{
    /// <summary>
    /// The version of what a run wrote, as the rollback compares it. Line ends and a trailing one do not count: the live copy of a page kept in git
    /// is written again from the repository with its own.
    /// </summary>
    public static string GetContentVersion(string content) =>
        SiteBuilderContentVersion.CreateForFileContent(PageJson.Canonicalize(content)?.TrimEnd('\n'));

    /// <summary>Converts a file, whose byte order mark is part of its content here and no part of the JSON.</summary>
    public static PageSettingsConversion ConvertFile(string content)
    {
        if (content?.StartsWith(PageJson.Bom) != true)
        {
            return PageSettingsConverter.Convert(content);
        }

        var conversion = PageSettingsConverter.Convert(content[1..]);

        return conversion with { Content = PageJson.Bom + conversion.Content };
    }

    /// <summary>The report of a document as the conversion left it; a converted one counts as changed until its write fails.</summary>
    public static PageSettingsMigrationDocument Report(PageSettingsMigrationDocument page, PageSettingsMigrationVersion version,
        PageSettingsConversion conversion)
    {
        ArgumentNullException.ThrowIfNull(conversion);

        var document = conversion.Status switch
        {
            PageSettingsConversionStatus.Converted => Report(page, version, PageSettingsMigrationOutcome.Changed),
            PageSettingsConversionStatus.Skipped => Report(page, version, PageSettingsMigrationOutcome.Skipped, conversion.Problem),
            _ => Report(page, version, PageSettingsMigrationOutcome.Unchanged),
        };
        document.AddedBreadcrumbs = conversion.AddedBreadcrumbs;
        document.AddedHeading = conversion.AddedHeading;

        return document;
    }

    public static PageSettingsMigrationDocument Report(PageSettingsMigrationDocument page, PageSettingsMigrationVersion version,
        PageSettingsMigrationOutcome outcome, string reason = null)
    {
        ArgumentNullException.ThrowIfNull(page);

        var document = AbstractTypeFactory<PageSettingsMigrationDocument>.TryCreateInstance();
        document.Kind = page.Kind;
        document.Id = page.Id;
        document.Name = page.Name;
        document.Path = page.Path;
        document.Language = page.Language;
        document.Version = version;
        document.Outcome = outcome;
        document.Reason = reason;

        return document;
    }

    public static void Refuse(PageSettingsMigrationDocument document, PageSettingsMigrationOutcome outcome, string reason)
    {
        ArgumentNullException.ThrowIfNull(document);

        document.Outcome = outcome;
        document.Reason = reason;
        document.AddedBreadcrumbs = false;
        document.AddedHeading = false;
    }

    /// <summary>
    /// Walks the backups of one document newest first and takes each one whose run wrote what the document holds by then; a backup that does not
    /// match is passed over.
    /// </summary>
    /// <param name="original">What to restore; <c>null</c> for a document that stays as it is.</param>
    public static PageSettingsMigrationOutcome FindOriginal(string current, IEnumerable<PageSettingsMigrationBackup> backups,
        IDictionary<string, string> originals, out string original)
    {
        ArgumentNullException.ThrowIfNull(backups);
        ArgumentNullException.ThrowIfNull(originals);

        original = null;
        var currentVersion = GetContentVersion(current);
        var isOriginal = false;
        foreach (var backup in backups)
        {
            var backedUp = originals[backup.Id];
            if (GetContentVersion(original ?? current) == backup.WrittenContentVersion)
            {
                original = backedUp;
            }

            isOriginal |= GetContentVersion(backedUp) == currentVersion;
        }

        if (original != null)
        {
            return PageSettingsMigrationOutcome.Changed;
        }

        // restored by a rollback that did not finish, or never written by a move that did not
        return isOriginal ? PageSettingsMigrationOutcome.Unchanged : PageSettingsMigrationOutcome.Skipped;
    }

    /// <summary>What to restore of a document a run emptied: the original of the newest backup, and further back as <see cref="FindOriginal"/> goes.</summary>
    /// <returns><c>null</c> without a backup.</returns>
    public static string FindEmptiedOriginal(IList<PageSettingsMigrationBackup> backups, IDictionary<string, string> originals)
    {
        ArgumentNullException.ThrowIfNull(backups);
        ArgumentNullException.ThrowIfNull(originals);

        if (backups.Count == 0)
        {
            return null;
        }

        var newest = originals[backups[0].Id];
        FindOriginal(newest, backups.Skip(1), originals, out var older);

        return older ?? newest;
    }
}
