using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VirtoCommerce.ContentModule.Core;
using VirtoCommerce.SiteBuilder.Core.Events;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Validation;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.DistributedLock;
using VirtoCommerce.Platform.Core.Events;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

public class ThemeTemplateService(
    IThemeStorageFactory themeStorageFactory,
    IThemeTemplatePageReferenceService pageReferenceService,
    IDistributedLock distributedLock,
    IEventPublisher eventPublisher) : IThemeTemplateService
{
    public const string NotDeletableMessage = "Only an alternate template, such as 'product.with-video', can be deleted: the storefront has product, category and page whatever the theme holds.";

    public virtual Task<ThemeTemplateDeleteResult> DeleteAsync(string storeId, string key, string eTag, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(storeId);
        if (!ThemeTemplateDeletion.IsDeletable(key))
        {
            throw new ArgumentException(NotDeletableMessage, nameof(key));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(eTag);

        return DeleteInternalAsync(storeId, key, eTag, cancellationToken);
    }

    private async Task<ThemeTemplateDeleteResult> DeleteInternalAsync(string storeId, string key, string eTag, CancellationToken cancellationToken)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        // the theme's other writers and its publication take the same lock: the template checked here is the one deleted
        var result = await distributedLock.ExecuteAsync(
            ThemeStorage.GetLockResource(storeId),
            lockToken => DeleteUnderLockAsync(storeId, storage, key, eTag, lockToken),
            cancellationToken: cancellationToken);

        if (result.References.Count == 0)
        {
            await PublishChangedEventAsync(result, cancellationToken);
        }

        return result;
    }

    public virtual Task<IList<ThemeTemplateReference>> FindReferencesAsync(string storeId, string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(storeId);
        ArgumentException.ThrowIfNullOrEmpty(key);

        return FindReferencesInternalAsync(storeId, key, cancellationToken);
    }

    private async Task<IList<ThemeTemplateReference>> FindReferencesInternalAsync(string storeId, string key, CancellationToken cancellationToken)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        return await FindReferencesAsync(storeId, storage, key, cancellationToken);
    }

    protected virtual async Task<ThemeTemplateDeleteResult> DeleteUnderLockAsync(string storeId, IThemeStorage storage, string key, string eTag,
        CancellationToken cancellationToken)
    {
        var file = ThemeStorage.GetTemplateFile(key);
        var draftFile = storage.GetDraftPath(file);
        var draft = await storage.ReadAsync(draftFile);
        var published = await storage.ExistsAsync(file);
        if (ThemeTemplateDeletion.IsDeletion(file, draft) || (draft == null && !published))
        {
            throw new KeyNotFoundException($"The theme has no template '{key}'.");
        }

        var result = AbstractTypeFactory<ThemeTemplateDeleteResult>.TryCreateInstance();
        result.Key = key;
        result.Path = storage.GetPath(file);
        result.Published = published;

        // the version of the template as the designer reads it: its draft, else its live file
        var current = draft ?? await storage.ReadAsync(file);
        if (!string.Equals(SiteBuilderContentVersion.CreateForThemeFile(storeId, result.Path, current), eTag.Trim(), StringComparison.Ordinal))
        {
            throw new SiteBuilderContentConflictException(SiteBuilderContentConflictException.ThemeFileMessage);
        }

        // a rule or a page naming a built-in template gets the storefront's own
        result.References = ThemeStorage.IsBuiltInTemplate(key) ? [] : await FindReferencesAsync(storeId, storage, key, cancellationToken);
        if (result.References.Count > 0)
        {
            return result;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (published)
        {
            await storage.WriteAsync(draftFile, ThemeTemplateDeletion.Tombstone);
        }
        else
        {
            // a draft never published is the template's only copy: nothing would be left for a Discard to bring back
            await storage.RemoveAsync([draftFile]);
        }

        return result;
    }

    /// <summary>The rules the next publication puts live, its draft or its live file, and the pages of the store.</summary>
    protected virtual async Task<IList<ThemeTemplateReference>> FindReferencesAsync(string storeId, IThemeStorage storage, string key,
        CancellationToken cancellationToken)
    {
        var rulesFile = ThemeStorage.TemplateRulesFile;
        var rules = await storage.ReadAsync(storage.GetDraftPath(rulesFile)) ?? await storage.ReadAsync(rulesFile);
        var pages = await pageReferenceService.FindAsync(storeId, key, cancellationToken);

        return ThemeTemplateDeletion.FindRules(ParseRules(rules), key).Concat(pages).ToList();
    }

    /// <summary>
    /// No rules file, or one that cannot be read, gives the storefront's default rules, as the theme's publication refuses an unreadable one:
    /// an empty object names no list of its own.
    /// </summary>
    protected virtual JToken ParseRules(string content)
    {
        if (content == null)
        {
            return new JObject();
        }

        try
        {
            return ThemeJson.Parse(content);
        }
        catch (JsonReaderException)
        {
            return new JObject();
        }
    }

    /// <summary>A template never published is gone with its draft.</summary>
    protected virtual Task PublishChangedEventAsync(ThemeTemplateDeleteResult result, CancellationToken cancellationToken)
    {
        var file = AbstractTypeFactory<FileEntity>.TryCreateInstance();
        file.Path = result.Path;
        file.Type = ContentConstants.ContentTypes.Themes;

        return eventPublisher.Publish(new SiteBuilderContentChangedEvent(ContentConstants.ContentTypes.Themes,
            [new GenericChangedEntry<FileEntity>(file, result.Published ? EntryState.Modified : EntryState.Deleted)]), cancellationToken);
    }
}
