using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Repositories;
using VirtoCommerce.Platform.Core.Common;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.PageStatuses;

namespace VirtoCommerce.SiteBuilder.Data.Services;

/// <summary>
/// The database pages whose settings name a template: only a page whose content holds the key as a JSON string is read, and it names the
/// template when its settings' "template" is that key. Pages kept as files are not searched: there is no query over them, and the storefront
/// leaves a template it does not have to the template rules.
/// </summary>
public class ThemeTemplatePageReferenceService(Func<ISiteBuilderRepository> repositoryFactory) : IThemeTemplatePageReferenceService
{
    private const string TemplateSetting = "template";

    public virtual Task<IList<ThemeTemplateReference>> FindAsync(string storeId, string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(storeId);
        ArgumentException.ThrowIfNullOrEmpty(key);

        return FindInternalAsync(storeId, key, cancellationToken);
    }

    private async Task<IList<ThemeTemplateReference>> FindInternalAsync(string storeId, string key, CancellationToken cancellationToken)
    {
        // a template key has no character JSON escapes, so the key as a JSON string is in any content whose settings name it
        var needle = $"\"{key}\"";

        using var repository = repositoryFactory();
        var versions = await repository.SiteBuilderPages
            .Where(x => x.StoreId == storeId && x.Status != Archived && x.Content.PageContent.Contains(needle))
            .Select(x => new { x.GroupId, x.Status, x.Content.PageContent })
            .ToListAsync(cancellationToken);

        var naming = versions
            .Where(x => x.GroupId != null && NamesTemplate(x.PageContent, key))
            .GroupBy(x => x.GroupId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.Any(version => version.Status == Published), StringComparer.OrdinalIgnoreCase);
        if (naming.Count == 0)
        {
            return [];
        }

        var groupIds = naming.Keys.ToList();
        var groups = await repository.GroupedSiteBuilderPages
            .Where(x => groupIds.Contains(x.Id))
            .Select(x => new { x.Id, x.Name, x.Permalink, x.CultureName })
            .ToListAsync(cancellationToken);

        return groups
            .OrderBy(x => x.Permalink, StringComparer.Ordinal)
            .ThenBy(x => x.CultureName, StringComparer.Ordinal)
            .Select(x =>
            {
                var reference = AbstractTypeFactory<ThemeTemplateReference>.TryCreateInstance();
                reference.Kind = ThemeTemplateReference.PageKind;
                reference.Id = x.Id;
                reference.Name = x.Name;
                reference.Permalink = x.Permalink;
                reference.CultureName = x.CultureName;
                reference.Published = naming[x.Id];

                return reference;
            })
            .ToList();
    }

    protected virtual bool NamesTemplate(string content, string key)
    {
        var settings = SiteBuilderPageDocument.Read(content)?.Settings;

        return settings?[TemplateSetting] is JsonValue value && value.TryGetValue<string>(out var template) &&
               string.Equals(template.Trim(), key, StringComparison.Ordinal);
    }
}
