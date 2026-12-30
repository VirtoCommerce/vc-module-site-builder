using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Newtonsoft.Json.Linq;
using VirtoCommerce.MCP.Core;
using VirtoCommerce.MCP.Core.Attributes;
using VirtoCommerce.MCP.Core.Extensions;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.MCP.Core.Services;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Extensions;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.MCP.Extensions;
using VirtoCommerce.SiteBuilder.MCP.Services;
using VirtoCommerce.StoreModule.Core.Services;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;
using Formatting = Newtonsoft.Json.Formatting;

namespace VirtoCommerce.SiteBuilder.MCP.Tools;

// The designs of a store's theme: each own design a folder of sources in the storefront's format, as many as the store's limit, and the design
// the store shows, a built-in one of the storefront or an own one. The server cannot build a design's CSS: the storefront's preview in the
// designer does, so these tools edit the sources only, and the readiness of a publication says when the CSS is still to be built.
[McpServerToolType]
[McpScope(McpScopes.Admin)]
public class ThemeDesignTools(
    IAuthorizationService authorizationService,
    IThemeDesignService themeDesignService,
    ISchemaCatalogService schemaCatalogService,
    IStoreService storeService)
{
    // of the storefront's lists an answer carries; larger ones are left out rather than cut
    private const int MaxCatalogPartLength = 64 * 1024;

    private const string PublishStep = "Customers see it only after the theme is published (publish_theme), which a second person approves.";

    private const string BrokenDeletion = "restore_theme_design cannot bring it back: only its files saved again with edit_theme_design do.";

    private const string DraftOnly = "Changes a draft only: customers see it after a publication, which waits for approval.";

    [McpServerTool(Name = "list_theme_designs", ReadOnly = true, Destructive = false, Idempotent = true)]
    [McpPermission(Read)]
    [Authorize(Theme)]
    [Description("List the designs a store's theme can show: the storefront's built-in ones (kind built-in, as classic and soft) and the " +
        "theme's own ones (kind own, named sb-...), deleted ones too until the next publication removes them. Each row says whether the store " +
        "shows it now (live) and once the drafts are published (chosen). One with the status broken has its sources cut short: delete it, or save " +
        "them again, with edit_theme_design and an empty base_hash, or take it back to its published sources with reset_theme_design. The theme keeps as many own designs as the store's " +
        "\"SiteBuilder.Store.DesignLimit\" setting, 50 by default, deleted ones counted. Read one with get_theme_design.")]
    public async Task<McpPage<ThemeDesignRow>> ListThemeDesigns(
        RequestContext<CallToolRequestParams> context,
        IMcpPageSizeResolver pageSizeResolver,
        [Description("Store id.")] string store_id,
        [Description("Rows to skip, from 0. Use next_skip of the previous page.")] int? skip = null,
        [Description("Rows to return. Omit it for the default page size.")] int? take = null,
        CancellationToken cancellationToken = default)
    {
        RequireStore(store_id);
        await EnsureCanReadAsync(context.User, store_id);

        var list = await themeDesignService.ListAsync(store_id, cancellationToken);
        var rows = list.BuiltIns
            .Select(x => new ThemeDesignRow
            {
                Name = x.Name,
                Kind = ThemeDesignRow.BuiltInKind,
                Chosen = string.Equals(x.Name, list.Choice.Draft, StringComparison.Ordinal),
                Live = string.Equals(x.Name, list.Choice.Live, StringComparison.Ordinal),
            })
            .Concat(list.Designs.Select(x => new ThemeDesignRow
            {
                Name = x.Name,
                Kind = ThemeDesignRow.OwnKind,
                Title = x.Title,
                Base = x.Base,
                Status = x.Status,
                Chosen = string.Equals(x.Name, list.Choice.Draft, StringComparison.Ordinal),
                Live = string.Equals(x.Name, list.Choice.Live, StringComparison.Ordinal),
                HasDraft = x.HasDraft,
                Stale = x.Stale,
                SourcesHash = x.SourcesHash,
            }))
            .ToList();

        return McpPage<ThemeDesignRow>.FromList(rows, await pageSizeResolver.GetPagingAsync(skip, take));
    }

    [McpServerTool(Name = "get_theme_design", ReadOnly = true, Destructive = false, Idempotent = true)]
    [McpPermission(Read)]
    [Authorize(Theme)]
    [Description("Read one own design of a store's theme: its files in the storefront's format (presets, the design's index, tokens, blocks and " +
        "dark styles), sources_hash, which edit_theme_design takes as base_hash, and whether its CSS is built from them. Without name it reads " +
        "the design the store shows, or the only one; list_theme_designs lists them all. When there is no such design, the answer carries " +
        "the storefront's example design (sb-example) to start from. It also lists what the storefront's version takes: its layers, blocks and tokens, and style_token_types, the only names the tokens of styles.json may have.")]
    public async Task<ThemeDesignView> GetThemeDesign(
        RequestContext<CallToolRequestParams> context,
        [Description("Store id.")] string store_id,
        [Description("The own design to read, as \"sb-acme\"; omit it for the one the store shows, or the only one.")] string name = null,
        CancellationToken cancellationToken = default)
    {
        RequireStore(store_id);
        await EnsureCanReadAsync(context.User, store_id);

        var sources = await themeDesignService.GetSourcesAsync(store_id, GetTheme(name), cancellationToken);
        var catalog = await schemaCatalogService.GetCatalogObjectAsync(store_id, hash: null, cancellationToken);
        var designs = ThemeDesignCatalog.GetDesigns(catalog);
        var hasDesign = sources.Name != null;
        var frontendVersion = ThemeDesignCatalog.GetFrontendVersion(catalog);

        var leftOut = new List<string>();
        var view = new ThemeDesignView
        {
            StoreId = store_id,
            Theme = sources.Name,
            Title = sources.Title,
            Base = sources.Base,
            Deleted = IsDeleted(sources),
            Choice = sources.Choice,
            Designs = designs.Count > 0 ? designs : null,
            Files = sources.Files,
            SourcesHash = sources.SourcesHash ?? string.Empty,
            BuiltWith = sources.Build?.BuiltWith,
            Stale = sources.Stale,
            FrontendVersion = frontendVersion,
            Layers = ReadCatalogPart(catalog, "layers", leftOut),
            Blocks = ReadCatalogPart(catalog, "blocks", leftOut),
            Tokens = ReadCatalogPart(catalog, "tokens", leftOut),
            StyleTokenTypes = ReadPart(catalog?[ThemeStyles.CatalogTokensKey] as JObject, "style_token_types", leftOut),
            Example = hasDesign ? null : GetExample(catalog, designs),
        };
        view.LeftOutNote = GetLeftOutNote(leftOut);
        view.RebuildNeeded = hasDesign && !sources.Stale && IsBuiltWithOther(view.BuiltWith, frontendVersion);
        var hasOthers = !hasDesign && (await themeDesignService.ListAsync(store_id, cancellationToken)).Designs.Count > 0;
        view.NextStep = GetNextStep(view, sources, catalog?[ThemeDesignCatalog.ThemeKey] is JObject, hasOthers);

        return view;
    }

    [McpServerTool(Name = "edit_theme_design", ReadOnly = false, Destructive = true, Idempotent = false)]
    [McpPermission(Read)]
    [Authorize(Update)]
    [Authorize(Theme)]
    [Description("Save one own design of a store's theme as a draft: every file of its folder, which replaces the folder. delete_design deletes " +
        "the design instead: restore_theme_design brings it back until the theme is published (publish_theme), and nothing does after; one with the status broken is not brought back. A design the theme has not is made, with an " +
        "empty base_hash, within the store's limit of designs; it does not change what the store shows: call " +
        "choose_theme_design to show it. title names it or renames one, and title without files only renames it. Read it " +
        "first with get_theme_design and pass its sources_hash as base_hash; a save over sources changed since is refused. The files are checked " +
        "(paths, sizes, the theme name, the presets, the fonts of design.json and the shape of styles.json); the CSS is not built here: the storefront's preview in the " +
        "designer builds it, and the theme cannot be published before. Colors of the presets below WCAG 2.2 AA contrast are saved, with a warning that names each pair. " +
        "Returns what changes in each file; call it with dryRun first to show it.")]
    [SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
        Justification = "Each parameter is a field of the tool's input schema that agents call.")]
    public async Task<ThemeDesignChange> EditThemeDesign(
        RequestContext<CallToolRequestParams> context,
        [Description("Store id.")] string store_id,
        [Description("sources_hash of the last get_theme_design or edit_theme_design answer of this design; an empty text for a new design.")] string base_hash,
        [Description("Every file of the design by its path in the folder, for example { \"designs/sb-acme/index.scss\": \"...\" }: " +
            "assets/presets/<theme>.json, <theme>.dark.json and <theme>.scss, and designs/<theme>/index.scss, design.json, _tokens.scss, styles.json, " +
            "blocks/*.scss and dark/*.scss. A file left out is deleted; an empty object is refused. A call holds about 1 MB, so a larger design is edited in the designer or over REST. Omit it with delete_design, or with title to rename only.")] Dictionary<string, string> files = null,
        [Description("The design's name, \"sb-\" and lowercase letters, digits and hyphens. Left out, it is taken from " +
            "designs/<theme>/index.scss of files; a call with title or delete_design alone is then of the design the store shows, or the only one.")] string name = null,
        [Description("The name people see, as \"Acme spring\", at most 60 characters: a new design gets it, another one is renamed; its theme name stays.")] string title = null,
        [Description("true to delete the design with all its files; pass it without files and title.")] bool delete_design = false,
        [Description("true to check the files and return what the save would change, without saving it.")] bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        RequireStore(store_id);
        title = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        CheckEditArguments(files, title, delete_design, base_hash);

        base_hash = base_hash.Trim();
        await EnsureCanEditAsync(context.User, store_id);

        name = GetThemeToEdit(name, files);
        var current = await themeDesignService.GetSourcesAsync(store_id, name, cancellationToken);
        var change = CreateEditChange(store_id, name ?? current.Name, delete_design, dryRun);
        var toDelete = delete_design ? await FindListedAsync(store_id, name ?? current.Name, cancellationToken) : null;
        if (delete_design && toDelete == null)
        {
            var nothingToDelete = GetNothingToDeleteError(store_id, name);

            return dryRun ? WithErrors(change, [nothingToDelete]) : throw new McpException(nothingToDelete);
        }

        var edit = new DesignEdit(name, delete_design ? null : files, title, base_hash, toDelete);

        AddEdit(change, current, edit);

        return dryRun
            ? await DescribeDryRunAsync(change, current, edit, cancellationToken)
            : await ApplyEditAsync(change, current, edit, cancellationToken);
    }

    [McpServerTool(Name = "create_theme_design", ReadOnly = false, Destructive = false, Idempotent = false)]
    [McpPermission(Read)]
    [Authorize(Update)]
    [Authorize(Theme)]
    [Description("Make a new own design of a store's theme as a draft, named after its title: from the storefront's example of a built-in design " +
        "(base, as soft or classic) with the theme's colors and styles, as the store shows it, or as a copy of another own design (copy_of). It does not change what the " +
        "store shows: call choose_theme_design to show the new design. The theme keeps as many designs as the store's limit, deleted ones counted until the next publication. The new " +
        "design has no CSS until the designer's preview builds it. Returns its theme name and sources_hash, which edit_theme_design takes to change it. Call it with " +
        "dryRun first to show the design it makes.")]
    public async Task<ThemeDesignChange> CreateThemeDesign(
        RequestContext<CallToolRequestParams> context,
        [Description("Store id.")] string store_id,
        [Description("The name people see, as \"Acme spring\", at most 60 characters; its theme name, as sb-acme-spring, is made from it. A copy " +
            "without one is called after the design it copies.")] string title = null,
        [Description("The built-in design it starts from, as \"soft\"; list_theme_designs lists them. Not with copy_of.")] string @base = null,
        [Description("The own design it copies, as \"sb-acme\". Not with base.")] string copy_of = null,
        [Description("true to check the design and return the one the call would make, without making it.")] bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        RequireStore(store_id);
        if (string.IsNullOrWhiteSpace(@base) == string.IsNullOrWhiteSpace(copy_of))
        {
            throw new McpException("Pass base, the built-in design to start from, or copy_of, the own design to copy: one of them.");
        }

        await EnsureCanEditAsync(context.User, store_id);

        var change = new ThemeDesignChange
        {
            Action = "create_theme_design",
            ObjectType = "theme-design",
            ObjectId = store_id,
            ObjectName = $"A new design of the theme of store '{store_id}'",
            StoreId = store_id,
            DryRun = dryRun,
        };
        var request = new ThemeDesignCreateRequest { Base = @base?.Trim(), CopyOf = copy_of?.Trim(), Title = title?.Trim(), KeepChoice = true, DryRun = dryRun };
        ThemeDesignSources created;
        try
        {
            created = await themeDesignService.CreateAsync(store_id, request, cancellationToken);
        }
        catch (ThemeValidationException ex) when (dryRun)
        {
            return WithErrors(change, ex.Errors);
        }
        catch (ThemeValidationException ex)
        {
            throw new McpException($"No design was made for store '{store_id}': {string.Join("; ", ex.Errors)}.");
        }

        change.ObjectName = $"The design {created.Name} of the theme of store '{store_id}'";
        change.Theme = created.Name;
        change.SourcesHash = created.SourcesHash ?? string.Empty;
        change.Stale = created.Stale;
        change.NextStep = dryRun ? "Call create_theme_design again without dryRun to make the design." : GetSavedStep(created, needsBuild: true);
        change.AddChange("design", null, created.Title ?? created.Name);

        return change;
    }

    [McpServerTool(Name = "choose_theme_design", ReadOnly = false, Destructive = true, Idempotent = true)]
    [McpPermission(Read)]
    [Authorize(Update)]
    [Authorize(Theme)]
    [Description("Choose the design a store shows, as a draft the next publication puts live: a built-in design of the storefront, as soft, or " +
        "one of the theme's own designs by its name; an empty name takes the store back to the storefront's default. list_theme_designs lists them. A deleted design cannot be chosen: restore_theme_design " +
        "brings it back first. An own design goes live only built from its sources: publish_theme refuses it until the designer's preview builds it. " +
        "Call it with dryRun first to show the change.")]
    public async Task<ThemeDesignChange> ChooseThemeDesign(
        RequestContext<CallToolRequestParams> context,
        [Description("Store id.")] string store_id,
        [Description("The design to show, as \"soft\" or \"sb-acme\"; \"\" for the storefront's default, also when the storefront no longer has " +
            "the design chosen.")] string name,
        [Description("true to check the choice and return what it would change, without choosing the design.")] bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        RequireStore(store_id);
        await EnsureCanEditAsync(context.User, store_id);

        var choice = await themeDesignService.GetChoiceAsync(store_id, cancellationToken);
        var change = new ThemeDesignChange
        {
            Action = "choose_theme_design",
            ObjectType = "theme-design",
            ObjectId = store_id,
            ObjectName = $"The design store '{store_id}' shows",
            StoreId = store_id,
            DryRun = dryRun,
        };
        ThemeDesignSources chosen;
        try
        {
            chosen = await themeDesignService.SaveChoiceAsync(store_id, new ThemeDesignChoiceSaveRequest { Name = name, DryRun = dryRun },
                cancellationToken);
        }
        catch (ThemeValidationException ex) when (dryRun)
        {
            return WithErrors(change, ex.Errors);
        }
        catch (ThemeValidationException ex)
        {
            throw new McpException($"The design of store '{store_id}' was not chosen: {string.Join("; ", ex.Errors)}.");
        }

        return DescribeChoice(change, choice, chosen);
    }

    private static ThemeDesignChange DescribeChoice(ThemeDesignChange change, string before, ThemeDesignSources chosen)
    {
        // an own design chosen is to be built before a publication; a built-in one is the storefront's
        var own = chosen.Name != null && string.Equals(chosen.Name, chosen.Choice, StringComparison.Ordinal);
        var isUnbuilt = own && chosen.Stale;
        change.Theme = chosen.Choice;
        change.SourcesHash = own ? chosen.SourcesHash ?? string.Empty : null;
        change.Stale = isUnbuilt;
        change.NextStep = isUnbuilt ? GetSavedStep(chosen, needsBuild: true) : PublishStep;
        if (change.DryRun)
        {
            change.NextStep = GetChooseStep(chosen.Choice);
        }

        AddChoice(change, before, chosen);
        if (change.Changes is not { Count: > 0 })
        {
            change.AddWarning($"The store is to show {chosen.Choice ?? "the storefront's default"} already; the choice is kept whatever designs the theme gets.");
        }

        // the server cannot build the CSS: a publication refuses the design until the designer's preview builds it
        if (isUnbuilt)
        {
            change.AddWarning($"The design {chosen.Choice} is not built from its sources: publish_theme refuses it until it is built in the designer.");
        }

        return change;
    }

    private static string GetChooseStep(string choice) => choice == null
        ? "Call choose_theme_design again with the same empty name and without dryRun to go back to the storefront's default."
        : "Call choose_theme_design again without dryRun to choose the design.";

    [McpServerTool(Name = "restore_theme_design", ReadOnly = false, Destructive = false, Idempotent = true)]
    [McpPermission(Read)]
    [Authorize(Update)]
    [Authorize(Theme)]
    [Description("Bring back an own design deleted since the store's theme was last published, as it was; the publication removes it for good. " +
        "list_theme_designs shows the deleted ones (status deleted). Call it with dryRun first to show the design. " + DraftOnly)]
    public async Task<ThemeDesignChange> RestoreThemeDesign(
        RequestContext<CallToolRequestParams> context,
        [Description("Store id.")] string store_id,
        [Description("The deleted design, as \"sb-acme\"; omit it when one design only was deleted.")] string name = null,
        [Description("true to check the design and return it as the call would bring it back, without bringing it back.")] bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        RequireStore(store_id);
        await EnsureCanEditAsync(context.User, store_id);

        name = GetTheme(name);
        var change = new ThemeDesignChange
        {
            Action = "restore_theme_design",
            ObjectType = "theme-design",
            ObjectId = store_id,
            ObjectName = name == null ? $"The deleted design of the theme of store '{store_id}'" : $"The design {name} of the theme of store '{store_id}'",
            StoreId = store_id,
            DryRun = dryRun,
        };
        ThemeDesignSources restored;
        try
        {
            // read as it is first: only that says whether there is a deletion to take back
            restored = await themeDesignService.RestoreAsync(store_id, name, dryRun: true, cancellationToken);
            if (IsDeleted(restored))
            {
                change.AddChange("deleted", "true", "false");
            }
            else
            {
                change.AddWarning("The call changes nothing: the design is not deleted.");
            }

            if (!dryRun)
            {
                restored = await themeDesignService.RestoreAsync(store_id, restored.Name, dryRun: false, cancellationToken);
            }
        }
        catch (ThemeValidationException ex) when (dryRun)
        {
            return WithErrors(change, ex.Errors);
        }
        catch (ThemeValidationException ex)
        {
            throw new McpException($"No design of store '{store_id}' was brought back: {string.Join("; ", ex.Errors)}.");
        }

        change.ObjectName = $"The design {restored.Name} of the theme of store '{store_id}'";
        change.Theme = restored.Name;
        change.SourcesHash = restored.SourcesHash ?? string.Empty;
        change.Stale = restored.Stale;
        change.NextStep = GetSavedStep(restored, restored.Stale);
        if (dryRun)
        {
            change.NextStep = "Call restore_theme_design again without dryRun to bring the design back.";
        }

        return change;
    }

    [McpServerTool(Name = "reset_theme_design", ReadOnly = false, Destructive = true, Idempotent = true)]
    [McpPermission(Read)]
    [Authorize(Update)]
    [Authorize(Theme)]
    [McpRequiresConfirmation(Fallback = McpConfirmationFallback.Refuse)]
    [Description("Discard the unpublished changes of an own design, as the designer's Theme tab does: every file of it goes back to the " +
        "published one, and only its title stays. A design never published has nothing to go " +
        "back to, and a deleted one is brought back first with restore_theme_design. Read it first with get_theme_design and pass its " +
        "sources_hash as base_hash; a reset over sources changed since is refused. A design with the status broken goes back too when its published " +
        "sources can be read: pass an empty base_hash for it. Call it with dryRun first to show the files it changes. " + DraftOnly)]
    public async Task<ThemeDesignChange> ResetThemeDesign(
        RequestContext<CallToolRequestParams> context,
        [Description("Store id.")] string store_id,
        [Description("sources_hash of the last get_theme_design or edit_theme_design answer of this design; an empty text for one with the status broken.")] string base_hash,
        [Description("The own design, as \"sb-acme\"; omit it for the one the store shows, or the only one.")] string name = null,
        [Description("true to check the reset and return the files it would change, without changing them.")] bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        RequireStore(store_id);
        if (base_hash == null)
        {
            throw new McpException("Pass base_hash: sources_hash of get_theme_design for the design, or an empty text for one with the status broken.");
        }

        await EnsureCanEditAsync(context.User, store_id);

        name = GetTheme(name);
        var before = await themeDesignService.GetSourcesAsync(store_id, name, cancellationToken);
        var change = new ThemeDesignChange
        {
            Action = "reset_theme_design",
            ObjectType = "theme-design",
            ObjectId = store_id,
            ObjectName = $"The design {name ?? before.Name} of the theme of store '{store_id}'",
            StoreId = store_id,
            Theme = name ?? before.Name,
            SourcesHash = before.SourcesHash ?? string.Empty,
            Stale = before.Stale,
            DryRun = dryRun,
        };
        ThemeDesignSources reset;
        try
        {
            reset = await themeDesignService.ResetLookAsync(store_id, name, base_hash.Trim(), dryRun, cancellationToken);
        }
        catch (ThemeValidationException ex) when (dryRun)
        {
            return WithErrors(change, ex.Errors);
        }
        catch (SiteBuilderContentConflictException ex) when (dryRun)
        {
            return WithErrors(change, [ex.Message]);
        }
        catch (ThemeValidationException ex)
        {
            throw new McpException($"The design of store '{store_id}' was not reset: {string.Join("; ", ex.Errors)}.");
        }
        catch (SiteBuilderContentConflictException ex)
        {
            throw new McpException($"The design of store '{store_id}' was not reset: {ex.Message}");
        }

        change.ObjectName = $"The design {reset.Name} of the theme of store '{store_id}'";
        change.Theme = reset.Name;
        if (dryRun)
        {
            change.NextStep = "Call reset_theme_design again without dryRun to discard the changes.";
        }
        else
        {
            change.SourcesHash = reset.SourcesHash ?? string.Empty;
            change.Stale = reset.Stale;
            change.NextStep = GetSavedStep(reset, reset.Stale);
        }

        AddChanges(change, before.Files, reset.Files, changed: false);

        return change;
    }

    // no files and nothing to delete renames the design only
    private sealed record DesignEdit(string Name, Dictionary<string, string> Files, string Title, string BaseHash, ThemeDesignSummary ToDelete)
    {
        public bool IsDeletion => ToDelete != null;
    }

    private static string GetThemeToEdit(string theme, Dictionary<string, string> files) =>
        GetTheme(theme) ?? (files is { Count: > 0 } ? ThemeDesignFiles.GetName(files.Keys) : null);

    private static ThemeDesignChange CreateEditChange(string storeId, string theme, bool isDeletion, bool dryRun) =>
        new()
        {
            Action = "edit_theme_design",
            ObjectType = "theme-design",
            ObjectId = storeId,
            ObjectName = $"The design {theme} of the theme of store '{storeId}'",
            StoreId = storeId,
            Theme = isDeletion ? null : theme,
            DryRun = dryRun,
        };

    private static void AddEdit(ThemeDesignChange change, ThemeDesignSources current, DesignEdit edit)
    {
        if (edit.ToDelete is { Deleted: true })
        {
            change.AddWarning("The call changes nothing: the design is deleted already.");

            return;
        }

        if (edit.ToDelete is { CanUndoDelete: false })
        {
            change.AddChange("deleted", "false", "true");
            change.AddWarning($"The design's sources cannot be read, so its files are not listed. {BrokenDeletion}");

            return;
        }

        var renamed = edit.Title != null && !string.Equals(edit.Title, current.Title, StringComparison.Ordinal);
        if (renamed)
        {
            change.AddChange("title", current.Title, edit.Title);
        }

        AddChanges(change, current.Files, edit.IsDeletion ? new Dictionary<string, string>() : edit.Files ?? current.Files, renamed);
    }

    // the design the store is to show, when the call changes it
    private static void AddChoice(ThemeDesignChange change, string before, ThemeDesignSources after)
    {
        if (!string.Equals(before, after.Choice, StringComparison.Ordinal))
        {
            change.AddChange("choice", before, after.Choice);
        }
    }

    private static ThemeDesignChange DescribeDeletion(ThemeDesignChange change, ThemeDesignSummary deleted)
    {
        change.Theme = null;
        change.SourcesHash = string.Empty;
        change.NextStep = deleted.CanUndoDelete
            ? "The design is deleted in the draft: restore_theme_design brings it back until the theme is published (publish_theme), which removes it."
            : $"The design is deleted in the draft; the next publication (publish_theme) removes it. {BrokenDeletion}";

        return change;
    }

    private static ThemeDesignChange DescribeSave(ThemeDesignChange change, ThemeDesignSources saved, bool onlyRenamed)
    {
        change.Theme = saved.Name;
        change.SourcesHash = saved.SourcesHash ?? string.Empty;
        change.Stale = saved.Stale;
        change.NextStep = GetSavedStep(saved, needsBuild: !onlyRenamed || saved.Stale);

        return change;
    }

    private async Task<ThemeDesignChange> ApplyEditAsync(ThemeDesignChange change, ThemeDesignSources current, DesignEdit edit,
        CancellationToken cancellationToken)
    {
        var saved = await SaveEditAsync(change.StoreId, edit, cancellationToken);
        AddChoice(change, current.Choice, saved);
        await AddColorWarningAsync(change, saved.Name, edit.Files, cancellationToken);

        return edit.IsDeletion ? DescribeDeletion(change, edit.ToDelete) : DescribeSave(change, saved, onlyRenamed: edit.Files == null);
    }

    private async Task<ThemeDesignSources> SaveEditAsync(string storeId, DesignEdit edit, CancellationToken cancellationToken)
    {
        try
        {
            return await SaveDesignAsync(storeId, edit, dryRun: false, cancellationToken);
        }
        catch (ThemeValidationException ex)
        {
            throw new McpException($"The design of store '{storeId}' was not saved: {string.Join("; ", ex.Errors)}. Do what each error says, then dry-run again.");
        }
        catch (SiteBuilderContentConflictException ex)
        {
            throw new McpException($"The design of store '{storeId}' was not saved: {ex.Message}");
        }
    }

    private Task<ThemeDesignSources> SaveDesignAsync(string storeId, DesignEdit edit, bool dryRun, CancellationToken cancellationToken)
    {
        if (edit.IsDeletion)
        {
            return themeDesignService.DeleteAsync(storeId, edit.Name, edit.BaseHash, dryRun, cancellationToken);
        }

        return edit.Files == null
            ? themeDesignService.RenameAsync(storeId,
                new ThemeDesignRenameRequest { Name = edit.Name, Title = edit.Title, BaseHash = edit.BaseHash, DryRun = dryRun }, cancellationToken)
            : themeDesignService.SaveSourcesAsync(storeId,
                new ThemeDesignSourcesSaveRequest { Name = edit.Name, Files = edit.Files, BaseHash = edit.BaseHash, Title = edit.Title, DryRun = dryRun },
                cancellationToken);
    }

    private async Task<IEnumerable<string>> CheckSaveAsync(ThemeDesignChange change, ThemeDesignSources current, DesignEdit edit,
        CancellationToken cancellationToken)
    {
        try
        {
            AddChoice(change, current.Choice, await SaveDesignAsync(change.StoreId, edit, dryRun: true, cancellationToken));

            return [];
        }
        catch (ThemeValidationException ex)
        {
            return ex.Errors;
        }
        catch (SiteBuilderContentConflictException ex)
        {
            return [ex.Message];
        }
    }

    // a design whose files do not read has no sources, yet it is listed and can be deleted
    private async Task<ThemeDesignSummary> FindListedAsync(string storeId, string name, CancellationToken cancellationToken)
    {
        var list = name == null ? null : await themeDesignService.ListAsync(storeId, cancellationToken);

        return list?.Designs.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.Ordinal));
    }

    private static string GetNothingToDeleteError(string storeId, string name) =>
        name == null
            ? $"The theme of store '{storeId}' has no design of its own to delete, or several: pass the one to delete as name; list_theme_designs lists them."
            : $"The theme of store '{storeId}' has no design \"{name}\", so nothing was deleted; list_theme_designs lists its designs.";

    private async Task AddColorWarningAsync(ThemeDesignChange change, string name, Dictionary<string, string> files, CancellationToken cancellationToken)
    {
        if (files == null)
        {
            return;
        }

        var failures = await themeDesignService.CheckColorsAsync(change.StoreId, name, files, cancellationToken);
        if (failures.Count > 0)
        {
            change.AddWarning($"Colors of the design {name} fail WCAG 2.2 AA, which refuses neither the save nor the publication: {string.Join("; ", failures)}.");
        }
    }

    // a dry run answers what the call would refuse as its errors, as edit_theme_design does, and no next step
    private static ThemeDesignChange WithErrors(ThemeDesignChange change, IEnumerable<string> errors)
    {
        change.Errors = errors.ToList();
        change.NextStep = null;

        return change;
    }

    // a renaming and a deletion send no files, so only the sources they were asked at can match
    private static bool CanSave(DesignEdit edit, ThemeDesignSources current) =>
        edit.Files == null
            ? string.Equals(edit.BaseHash, current.SourcesHash ?? string.Empty, StringComparison.Ordinal)
            : ThemeDesignFiles.CanReplaceSources(edit.BaseHash, current.SourcesHash, edit.Files);

    // Deleted may name another design than the one read
    private static bool IsDeleted(ThemeDesignSources sources) =>
        sources.Name != null && string.Equals(sources.Deleted?.Name, sources.Name, StringComparison.Ordinal);

    private static bool IsBuiltWithOther(string builtWith, string frontendVersion) =>
        frontendVersion != null && !string.Equals(builtWith, frontendVersion, StringComparison.Ordinal);

    private static string GetTheme(string theme) => string.IsNullOrWhiteSpace(theme) ? null : theme.Trim();

    private async Task<ThemeDesignChange> DescribeDryRunAsync(ThemeDesignChange change, ThemeDesignSources current, DesignEdit edit,
        CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        if (!CanSave(edit, current))
        {
            errors.Add("The design's sources changed since base_hash: read them again with get_theme_design and apply the changes to them.");
        }

        if (edit.Files != null)
        {
            errors.AddRange(themeDesignService.ValidateSources(edit.Name, edit.Files));
        }

        if (edit.Title != null && ThemeDesignFiles.GetTitleError(edit.Title) is { } titleError)
        {
            errors.Add(titleError);
        }

        // what the store's other designs refuse, as its limit, only the service knows
        if (errors.Count == 0)
        {
            errors.AddRange(await CheckSaveAsync(change, current, edit, cancellationToken));
        }

        if (errors.Count == 0)
        {
            await AddColorWarningAsync(change, edit.Name, edit.Files, cancellationToken);
        }

        change.Errors = errors.Count > 0 ? errors : null;
        change.SourcesHash = current.SourcesHash ?? string.Empty;
        change.Stale = current.Stale;
        change.NextStep = GetDryRunNextStep(errors.Count > 0, edit.ToDelete);

        return change;
    }

    private static string GetDryRunNextStep(bool hasErrors, ThemeDesignSummary toDelete)
    {
        if (hasErrors)
        {
            return null;
        }

        if (toDelete == null)
        {
            return "Call edit_theme_design again without dryRun to save the changes.";
        }

        return "Call edit_theme_design again without dryRun to delete the design" +
            (toDelete.CanUndoDelete ? ": restore_theme_design brings it back until the theme is published." : ".");
    }

    private static void CheckEditArguments(Dictionary<string, string> files, string title, bool deleteDesign, string baseHash)
    {
        if (deleteDesign && (files is { Count: > 0 } || title != null))
        {
            throw new McpException("Pass delete_design without files and title: it deletes the design with all its files.");
        }

        if (!deleteDesign && (files is { Count: 0 } || (files == null && title == null)))
        {
            throw new McpException("Pass files: every file of the design by its path, or title alone to rename it. Nothing was changed; " +
                "to delete the design, pass delete_design true without files.");
        }

        if (baseHash == null)
        {
            throw new McpException("Pass base_hash: sources_hash of get_theme_design, or an empty text for a new design.");
        }
    }

    private static void RequireStore(string storeId)
    {
        if (string.IsNullOrWhiteSpace(storeId))
        {
            throw new McpException("Pass store_id: the theme belongs to a store.");
        }
    }

    private async Task EnsureCanEditAsync(ClaimsPrincipal user, string storeId)
    {
        await authorizationService.EnsureStoreAllowedAsync(user, storeId);
        await authorizationService.EnsureStoreAllowedAsync(user, storeId, Update);
        await authorizationService.EnsureStoreAllowedAsync(user, storeId, Theme);
        await EnsureStoreExistsAsync(storeId);
    }

    private async Task EnsureCanReadAsync(ClaimsPrincipal user, string storeId)
    {
        await authorizationService.EnsureStoreAllowedAsync(user, storeId);
        await authorizationService.EnsureStoreAllowedAsync(user, storeId, Theme);
        await EnsureStoreExistsAsync(storeId);
    }

    // after the permissions, so that a refused call does not tell which stores exist
    private async Task EnsureStoreExistsAsync(string storeId) =>
        _ = await storeService.GetNoCloneAsync(storeId) ?? throw new McpException($"Store '{storeId}' was not found.");

    // the designer opens the design the store shows, so another one is named, with what makes the store show it
    private static string GetSavedStep(ThemeDesignSources saved, bool needsBuild)
    {
        var isShown = string.Equals(saved.Name, saved.Choice, StringComparison.Ordinal);
        var build = needsBuild
            ? $"Open the design {saved.Name} in the Theme tab of the designer: its preview builds the CSS from the sources and saves it. "
            : string.Empty;
        if (!isShown)
        {
            return $"{build}The store does not show this design: choose_theme_design makes the store show it, once the theme is published (publish_theme), " +
                "which a second person approves.";
        }

        return needsBuild
            ? $"{build}Then check get_publish_readiness and publish the theme (publish_theme), which a second person approves."
            : PublishStep;
    }

    // what the storefront's version takes, as it says it
    private static JsonNode ReadCatalogPart(JObject catalog, string key, List<string> leftOut) =>
        catalog?[ThemeDesignCatalog.ThemeKey] is JObject theme ? ReadPart(theme[key], key, leftOut) : null;

    // the storefront sends lists of names or objects by name: anything else, or a text too long for an answer, is not passed on
    private static JsonNode ReadPart(JToken part, string name, List<string> leftOut)
    {
        if (part is not (JArray or JObject))
        {
            return null;
        }

        var json = part.ToString(Formatting.None);

        if (json.Length > MaxCatalogPartLength)
        {
            leftOut.Add(name);
            return null;
        }

        return JsonNode.Parse(json);
    }

    private static string GetLeftOutNote(List<string> leftOut) =>
        leftOut.Count > 0 ? $"Too long for this answer, so null here although the storefront lists them: {string.Join(", ", leftOut)}." : null;

    // the example of soft, else of the first built-in design the storefront has one for
    private static Dictionary<string, string> GetExample(JObject catalog, IList<string> designs) =>
        designs.Prepend("soft").Select(x => ThemeDesignCatalog.GetExample(catalog, x)).FirstOrDefault(x => x != null);

    private static void AddChanges(ThemeDesignChange change, IDictionary<string, string> before, IDictionary<string, string> after, bool changed)
    {
        foreach (var path in before.Keys.Union(after.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var from = before.TryGetValue(path, out var oldContent) ? oldContent : null;
            var to = after.TryGetValue(path, out var newContent) ? newContent : null;
            if (!string.Equals(from, to, StringComparison.Ordinal))
            {
                foreach (var item in ThemeFileEdits.CompareFile(path, from, to))
                {
                    change.AddChange(item.Field, item.From, item.To);
                }

                changed = true;
            }
        }

        if (!changed)
        {
            change.AddWarning("The call changes nothing.");
        }
    }

    private static string GetNextStep(ThemeDesignView view, ThemeDesignSources sources, bool hasCatalogTheme, bool hasOthers)
    {
        if (!hasCatalogTheme)
        {
            return "The storefront does not take theme designs: its catalog has no theme. Open the store in the designer once with a newer storefront.";
        }

        if (view.Theme == null && hasOthers)
        {
            return "The theme has designs of its own, but not the one asked for, or none the store shows: list_theme_designs lists them with their " +
                "status. Pass the one to read as name.";
        }

        if (view.Theme == null)
        {
            return "Make a design with create_theme_design, or start from example: rename sb-example in its paths and files to the new design's " +
                "name, change it, and save it with edit_theme_design and an empty base_hash.";
        }

        if (view.Deleted)
        {
            return "The design is deleted until the next publication removes it: restore_theme_design brings it back.";
        }

        return view.Stale || view.RebuildNeeded ? GetSavedStep(sources, needsBuild: true) : null;
    }
}

public sealed class ThemeDesignView
{
    [JsonPropertyName("store_id")]
    public string StoreId { get; set; }

    // null when no design was read: the theme has none, has several and shows none, or the one named is not there or is broken
    [JsonPropertyName("theme")]
    public string Theme { get; set; }

    // the name the owner gave the design in the designer, when it made the design
    [JsonPropertyName("title")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Title { get; set; }

    // the built-in design it was made from
    [JsonPropertyName("base")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Base { get; set; }

    // deleted until the next publication removes it
    [JsonPropertyName("deleted")]
    public bool Deleted { get; set; }

    // the design the store is to show: a built-in one of the storefront, as "soft", or an own one by its name; none shows the storefront's
    // default
    [JsonPropertyName("choice")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Choice { get; set; }

    // the storefront's built-in designs, in its order
    [JsonPropertyName("designs")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IList<string> Designs { get; set; }

    [JsonPropertyName("files")]
    public IDictionary<string, string> Files { get; set; }

    // an empty text when no design was read
    [JsonPropertyName("sources_hash")]
    public string SourcesHash { get; set; }

    // the storefront version that built the CSS; null before it is built
    [JsonPropertyName("built_with")]
    public string BuiltWith { get; set; }

    // the CSS is missing or was built from other sources
    [JsonPropertyName("stale")]
    public bool Stale { get; set; }

    // the CSS was built by another storefront version than the store's
    [JsonPropertyName("rebuild_needed")]
    public bool RebuildNeeded { get; set; }

    [JsonPropertyName("frontend_version")]
    public string FrontendVersion { get; set; }

    [JsonPropertyName("layers")]
    public JsonNode Layers { get; set; }

    [JsonPropertyName("blocks")]
    public JsonNode Blocks { get; set; }

    [JsonPropertyName("tokens")]
    public JsonNode Tokens { get; set; }

    // the names styles.json takes, each with the type of its value and its level
    [JsonPropertyName("style_token_types")]
    public JsonNode StyleTokenTypes { get; set; }

    [JsonPropertyName("storefront_data_note")]
    public string StorefrontDataNote { get; } =
        $"layers, blocks, tokens, style_token_types and example are the storefront's own, as its catalog sends them: {SectionKitGuide.StorefrontData}.";

    // the storefront's lists over the size limit, by name
    [JsonPropertyName("left_out_note")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string LeftOutNote { get; set; }

    // only when the theme has no design: the storefront's example, named sb-example
    [JsonPropertyName("example")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IDictionary<string, string> Example { get; set; }

    [JsonPropertyName("next_step")]
    public string NextStep { get; set; }
}

public sealed class ThemeDesignRow
{
    public const string BuiltInKind = "built-in";
    public const string OwnKind = "own";

    [JsonPropertyName("name")]
    public string Name { get; set; }

    // built-in: the storefront ships it; own: the theme's
    [JsonPropertyName("kind")]
    public string Kind { get; set; }

    [JsonPropertyName("title")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Title { get; set; }

    // the built-in design an own one was made from
    [JsonPropertyName("base")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Base { get; set; }

    // an own design's: new, changed, published, deleted, or broken when its sources are cut short
    [JsonPropertyName("status")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Status { get; set; }

    // the store shows it once the drafts are published
    [JsonPropertyName("chosen")]
    public bool Chosen { get; set; }

    // the store shows it now
    [JsonPropertyName("live")]
    public bool Live { get; set; }

    [JsonPropertyName("has_draft")]
    public bool HasDraft { get; set; }

    // its CSS is to be built in the designer
    [JsonPropertyName("stale")]
    public bool Stale { get; set; }

    // base_hash of edit_theme_design
    [JsonPropertyName("sources_hash")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string SourcesHash { get; set; }
}

public sealed class ThemeDesignChange : McpChangePreview
{
    [JsonPropertyName("store_id")]
    public string StoreId { get; set; }

    [JsonPropertyName("theme")]
    public string Theme { get; set; }

    // after a save, the base_hash of the next one; on a dry run, that of the sources as they are, or of the design a creation would make
    [JsonPropertyName("sources_hash")]
    public string SourcesHash { get; set; }

    // the CSS is to be built from the sources that sources_hash is of
    [JsonPropertyName("stale")]
    public bool Stale { get; set; }

    // Only on a dry run: what refuses the save.
    [JsonPropertyName("errors")]
    public IList<string> Errors { get; set; }

    [JsonPropertyName("next_step")]
    public string NextStep { get; set; }
}
