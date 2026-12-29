using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.AssetsModule.Core.Assets;
using VirtoCommerce.AssetsModule.Core.Services;
using VirtoCommerce.ContentModule.Core.Services;
using VirtoCommerce.CustomerModule.Core.Services;
using VirtoCommerce.SiteBuilder.Core.GitContent;
using VirtoCommerce.SiteBuilder.Core.History;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Authorization;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.Data.Validation;
using VirtoCommerce.Platform.Core.DistributedLock;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.SiteBuilder.Web.Controllers.Api;
using VirtoCommerce.StoreModule.Core.Services;
using Fakes = VirtoCommerce.SiteBuilder.Tests.PublishedRenameContentPreservationTests;

namespace VirtoCommerce.SiteBuilder.Tests;

internal static class TestServices
{
    public static SiteBuilderContentGuard ContentGuard { get; } = new(new SiteBuilderHtmlSanitizer(), () => CustomSectionUrlPolicy());

    public const string AssetsUrl = "https://cdn.example/assets/";

    public static ContentPermissionService Permissions(IAuthorizationService authorizationService) => new(authorizationService);

    /// <param name="assetsUrl">The asset library's public address; <c>null</c> for a library that gives none.</param>
    public static CustomSectionValidator CustomSectionValidator(string assetsUrl = AssetsUrl, ThemeSnapshotOptions options = null,
        CustomSectionCssValidator cssValidator = null)
    {
        var urlPolicy = CustomSectionUrlPolicy(assetsUrl);

        return new CustomSectionValidator(new CustomSectionTemplateValidator(urlPolicy), cssValidator ?? new CustomSectionCssValidator(urlPolicy), urlPolicy,
            Options.Create(options ?? new ThemeSnapshotOptions()), NullLogger<CustomSectionValidator>.Instance);
    }

    /// <summary>One data protection key for every service it makes, as one platform has: a link one makes the others read.</summary>
    public static IDataProtectionProvider DataProtection { get; } = new EphemeralDataProtectionProvider();

    /// <summary>
    /// Signs preview links; visitors have no member, so only a public page shows to them. Without <paramref name="pages"/>, every id is a page
    /// of the store it is asked for.
    /// </summary>
    public static SiteBuilderPreviewAccessService PreviewAccess(IAuthorizationService authorizationService = null, IMemberService memberService = null,
        Func<UserManager<ApplicationUser>> userManagerFactory = null, IValidator<SiteBuilderStoreRequest> storeRequestValidator = null,
        IReadOnlyCollection<SiteBuilderPage> pages = null) =>
        new(authorizationService ?? new FakeAuthorizationService(true), storeRequestValidator ?? RequestValidators.Stores(), DataProtection,
            userManagerFactory ?? (() => throw new NotSupportedException("No member is looked up here.")),
            memberService ?? new Mock<IMemberService>(MockBehavior.Strict).Object,
            PageSearch(pages), GroupSearch(pages));

    private static ISiteBuilderPageSearchService PageSearch(IReadOnlyCollection<SiteBuilderPage> pages)
    {
        var search = new Mock<ISiteBuilderPageSearchService>();
        search
            .Setup(x => x.SearchAsync(It.IsAny<SiteBuilderPageSearchCriteria>(), It.IsAny<bool>()))
            .ReturnsAsync((SiteBuilderPageSearchCriteria criteria, bool _) =>
            {
                var results = pages?.Where(x => x.StoreId == criteria.StoreId && criteria.ObjectIds.Contains(x.Id)).ToList()
                    ?? criteria.ObjectIds.Select(x => new SiteBuilderPage { Id = x, StoreId = criteria.StoreId }).ToList();
                return new SiteBuilderPageSearchResult { TotalCount = results.Count, Results = results };
            });

        return search.Object;
    }

    private static IGroupedPageSearchService GroupSearch(IReadOnlyCollection<SiteBuilderPage> pages)
    {
        var search = new Mock<IGroupedPageSearchService>();
        search
            .Setup(x => x.SearchAsync(It.IsAny<SiteBuilderPageSearchCriteria>(), It.IsAny<bool>()))
            .ReturnsAsync((SiteBuilderPageSearchCriteria criteria, bool _) =>
            {
                var results = (pages ?? [])
                    .Where(x => x.StoreId == criteria.StoreId && criteria.ObjectIds.Contains(x.GroupId))
                    .Select(x => new GroupedSiteBuilderPage { Id = x.GroupId, StoreId = x.StoreId })
                    .DistinctBy(x => x.Id)
                    .ToList();
                return new GroupedSiteBuilderPageSearchResult { TotalCount = results.Count, Results = results };
            });

        return search.Object;
    }

    /// <summary>The page id of a preview link an editor of the store made.</summary>
    public static async Task<string> PageLinkAsync(string storeId, string pageId) =>
        (await PreviewAccess(storeRequestValidator: RequestValidators.Stores(storeId))
            .CreatePageLinkAsync(new PreviewPageLinkOperationRequest { StoreId = storeId, PageId = pageId }, null)).Value.PageId;

    public static CustomSectionUrlPolicy CustomSectionUrlPolicy(string assetsUrl = AssetsUrl) =>
        new(new AssetUrls(assetsUrl), NullLogger<CustomSectionUrlPolicy>.Instance);

    public static ThemeCssValidator ThemeCssValidator(string assetsUrl = AssetsUrl) => new(CustomSectionUrlPolicy(assetsUrl));

    /// <summary>The platform's file extension whitelist: no extensions allow every file, as an empty whitelist does.</summary>
    public static IFileExtensionService FileExtensions(params string[] allowed)
    {
        var service = new Mock<IFileExtensionService>();
        service.Setup(x => x.IsExtensionAllowedAsync(It.IsAny<string>()))
            .ReturnsAsync((string path) => allowed.Length == 0 || allowed.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase));

        return service.Object;
    }

    public static ThemeStorageMigration ThemeMigration() => new(new InProcessDistributedLock(), NullLogger<ThemeStorageMigration>.Instance);

    public static ThemeSnapshotBuilder ThemeSnapshotBuilder(string assetsUrl = AssetsUrl) => new(CustomSectionUrlPolicy(assetsUrl));

    public static FilePageDraftService FilePageDrafts(
        IOptions<GitContentOptions> options,
        IGitHubConnectionService connection,
        IGitContentPolicy policy,
        IGitContentRepository repository = null,
        IGitContentHistory history = null,
        IGitContentProvisioner provisioner = null,
        IStoreService storeService = null,
        IContentPathResolver pathResolver = null,
        IBlobContentStorageProviderFactory blobs = null,
        IPublishingService publishing = null,
        IEventPublisher events = null) =>
        new(policy, repository, history, provisioner ?? new FakeGitContentProvisioner(), connection, options,
            new ThemeStorageFactory(storeService, pathResolver, blobs, publishing, ThemeMigration()), blobs, publishing, events);

    public static FilePageDraftService FilePageDrafts(FakeBlobStorage live, IOptions<GitContentOptions> options, IGitHubConnectionService connection,
        IGitContentPolicy policy, IGitContentRepository repository = null, IGitContentHistory history = null, IGitContentProvisioner provisioner = null) =>
        FilePageDrafts(options, connection, policy, repository, history, provisioner, live?.StoreService, live, live, live, live);

    public static DesignerContentService Designer(
        IContentHistory contentHistory,
        IFilePageDraftService filePageDrafts = null,
        IThemeDraftService themeDrafts = null,
        Fakes.FakeGroupedPageService pages = null,
        IEventPublisher events = null,
        IThemePublisher themePublisher = null,
        ISchemaCatalogService catalogs = null,
        IThemeStorageFactory themes = null,
        ICustomSectionValidator customSectionValidator = null,
        ICustomSectionService customSectionService = null)
    {
        var contentGuard = ContentGuard;
        var contentWriter = pages == null
            ? null
            : new GroupedPageContentWriter(pages, new Fakes.FakeSiteBuilderPageService(pages), events ?? new Fakes.NoopEventPublisher(), contentGuard,
                catalogs ?? new NoSchemaCatalogs());

        return new DesignerContentService(themeDrafts, themePublisher, pages == null ? null : new Fakes.FakeSiteBuilderPageService(pages),
            pages, pages, contentWriter, filePageDrafts, contentHistory, contentGuard, catalogs ?? new NoSchemaCatalogs(),
            customSectionService ?? new CustomSectionService(themes, themeDrafts), customSectionValidator ?? CustomSectionValidator());
    }

    public static DesignerOperationService DesignerOperations(
        IAuthorizationService authorizationService,
        IContentPermissionService contentPermissionService,
        IValidator<SiteBuilderContentRequest> requestValidator,
        IDesignerContentService designerContentService,
        IThemeDraftService themeDraftService = null,
        IGroupedPageService groupedPageService = null,
        ISiteBuilderSharedComponentPlacementValidator sharedComponentPlacementValidator = null) =>
        new(authorizationService, contentPermissionService, requestValidator, RequestValidators.DesignerSave, RequestValidators.DesignerDiscard,
            groupedPageService, sharedComponentPlacementValidator, designerContentService, themeDraftService);

    public static GroupedPageOperationService GroupedPageOperations(
        IAuthorizationService authorizationService,
        IGroupedPageService groupedPageService,
        SiteBuilderPageContentService pageContentService = null,
        ISiteBuilderPageService pageService = null,
        ISiteBuilderSharedComponentPlacementValidator sharedComponentPlacementValidator = null,
        IDesignerContentService designerContentService = null,
        IContentHistory contentHistory = null,
        ISiteBuilderPublishConflictService publishConflictService = null,
        ISchemaCatalogService catalogs = null) =>
        new(authorizationService, groupedPageService, pageService, pageContentService,
            sharedComponentPlacementValidator ?? new SiteBuilderSharedComponentPlacementValidator(new NoopSharedComponentReferenceIndexService(), authorizationService),
            designerContentService ?? Designer(contentHistory ?? new NoContentHistory()), ContentGuard, contentHistory ?? new NoContentHistory(),
            publishConflictService ?? new SiteBuilderPublishConflictService(groupedPageService, new Fakes.FakeGroupedPageSearchService(), storeService: null,
                distributedLock: null),
            catalogs ?? new NoSchemaCatalogs());

    public static ThemeOperationService ThemeOperations(IAuthorizationService authorizationService, IThemePublisher themePublisher,
        IContentHistory contentHistory = null, string storeId = "s1", IThemeTemplateService themeTemplateService = null) =>
        new(authorizationService, RequestValidators.Stores(storeId), themePublisher, contentHistory ?? new NoContentHistory(),
            themeTemplateService ?? new Moq.Mock<IThemeTemplateService>(Moq.MockBehavior.Strict).Object);

    public static ContentHistoryOperationService ContentHistoryOperations(IAuthorizationService authorizationService, IContentHistory contentHistory,
        IGroupedPageService groupedPageService, IDesignerContentService designerContentService, string storeId = "s1") =>
        new(authorizationService, contentHistory, groupedPageService, designerContentService, Permissions(authorizationService),
            new SiteBuilderSharedComponentPlacementValidator(new NoopSharedComponentReferenceIndexService(), authorizationService),
            RequestValidators.Stores(storeId), RequestValidators.History(storeId), RequestValidators.Restore(storeId));

    public static SiteBuilderSharedComponentOperationService SharedComponentOperations(IAuthorizationService authorizationService,
        ISiteBuilderSharedComponentService sharedComponentService, ISiteBuilderSharedComponentContentService sharedComponentContentService = null,
        ISiteBuilderSharedComponentUsageService sharedComponentUsageService = null, IStoreService storeService = null,
        ISiteBuilderSharedComponentSearchService sharedComponentSearchService = null, ISchemaCatalogService catalogs = null) =>
        new(sharedComponentService, sharedComponentSearchService, sharedComponentContentService, sharedComponentUsageService, authorizationService, storeService,
            ContentGuard, catalogs ?? new NoSchemaCatalogs());

    public static SiteBuilderPublishStatusQueryService PublishStatuses(IAuthorizationService authorizationService, IGroupedPageService groupedPageService) =>
        new(authorizationService, null, groupedPageService, null, null, null, null, null, null, null);

    [SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters", Justification = "One for each service of the operations.")]
    public static FilePageOperationService FilePageOperations(
        IAuthorizationService authorizationService,
        IValidator<SiteBuilderContentRequest> requestValidator,
        IOptions<GitContentOptions> gitContentOptions,
        IGitHubConnectionService gitHubConnectionService,
        IGitContentPolicy gitContentPolicy,
        IGitContentRepository gitContentRepository,
        IGitContentHistory gitContentHistory = null,
        IGitContentPublisher gitContentPublisher = null,
        IGitLivePageService gitLivePageService = null,
        IFilePageDraftService filePageDraftService = null,
        IPublishingService publishingService = null,
        IThemeDraftService themeDraftService = null,
        IContentHistory contentHistory = null,
        IContentPermissionService contentPermissionService = null,
        ISiteBuilderContentGuard contentGuard = null,
        ISchemaCatalogService catalogs = null) =>
        new(authorizationService, requestValidator, contentPermissionService ?? Permissions(authorizationService), publishingService, gitContentPolicy,
            gitContentRepository, gitContentHistory, gitContentPublisher, gitLivePageService, gitHubConnectionService, gitContentOptions, filePageDraftService,
            themeDraftService, contentHistory ?? new NoContentHistory(), contentGuard ?? ContentGuard, catalogs ?? new NoSchemaCatalogs());

    /// <summary>The controller with its query and operation services built from the same fakes, as the platform's container builds them.</summary>
    [SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters", Justification = "One for each service of the controller.")]
    public static SiteBuilderController CreateSiteBuilderController(
        IStoreService storeService,
        IContentPathResolver pathResolver,
        IBlobContentStorageProviderFactory blobContentStorageProviderFactory,
        IPublishingService publishingService,
        IEventPublisher eventPublisher,
        IOptions<GitContentOptions> gitContentOptions,
        IGitHubConnectionService gitHubConnectionService,
        IGitContentPolicy gitContentPolicy,
        IGitContentRepository gitContentRepository,
        IGitContentHistory gitContentHistory,
        IGitContentPublisher gitContentPublisher,
        IGitLivePageService gitLivePageService,
        ISettingsManager settingsManager,
        IAuthorizationService authorizationService,
        IDistributedLock distributedLock,
        IValidator<SiteBuilderContentRequest> requestValidator,
        IContentHistory contentHistory,
        IThemeDraftService themeDraftService,
        IDesignerOperationService designerOperationService,
        IContentPermissionService contentPermissionService,
        IFilePageDraftService filePageDraftService,
        IThemeStorageFactory themeStorageFactory,
        ISiteBuilderContentGuard contentGuard,
        IGroupedPageService groupedPageService = null,
        ISchemaCatalogService catalogs = null)
    {
        var contentQueries = new SiteBuilderContentQueryService(authorizationService, requestValidator, pathResolver, blobContentStorageProviderFactory,
            publishingService, themeStorageFactory, gitContentPolicy, gitContentRepository, gitHubConnectionService, gitContentOptions, gitContentHistory);
        var previews = new SiteBuilderPreviewQueryService(authorizationService, requestValidator, storeService, settingsManager, groupedPageService,
            contentQueries, gitContentPolicy, gitContentRepository, gitHubConnectionService, gitContentOptions, CustomSectionUrlPolicy(),
            PreviewAccess(authorizationService, storeRequestValidator: new SiteBuilderStoreRequestValidator(storeService)));
        var publishStatuses = new SiteBuilderPublishStatusQueryService(authorizationService, requestValidator, groupedPageService, publishingService,
            gitContentPolicy, gitContentRepository, gitContentPublisher, gitLivePageService, gitHubConnectionService, gitContentOptions);

        var filePageOperations = FilePageOperations(authorizationService, requestValidator, gitContentOptions, gitHubConnectionService, gitContentPolicy,
            gitContentRepository, gitContentHistory, gitContentPublisher, gitLivePageService, filePageDraftService, publishingService, themeDraftService,
            contentHistory, contentPermissionService, contentGuard, catalogs);

        return new SiteBuilderController(pathResolver, blobContentStorageProviderFactory, publishingService, eventPublisher, gitContentOptions,
            gitHubConnectionService, gitContentPolicy, gitContentRepository, authorizationService, distributedLock, requestValidator,
            contentHistory, designerOperationService, contentPermissionService, filePageDraftService, themeStorageFactory, contentGuard, contentQueries,
            previews, publishStatuses, filePageOperations, catalogs ?? new NoSchemaCatalogs());
    }

    internal sealed class NoSchemaCatalogs : ISchemaCatalogService
    {
        public Task<string> SaveAsync(string storeId, string catalogJson, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<string> GetAsync(string storeId, string hash, CancellationToken cancellationToken = default) => Task.FromResult<string>(null);

        public Task<string> GetCurrentHashAsync(string storeId, CancellationToken cancellationToken = default) => Task.FromResult<string>(null);
    }

    internal sealed class NoTemplatePageReferences : IThemeTemplatePageReferenceService
    {
        public Task<IList<ThemeTemplateReference>> FindAsync(string storeId, string key, CancellationToken cancellationToken = default) =>
            Task.FromResult<IList<ThemeTemplateReference>>([]);
    }

    private sealed class AssetUrls(string publicUrl) : IBlobUrlResolver
    {
        public string GetAbsoluteUrl(string blobKey) => publicUrl == null ? null : publicUrl + blobKey.TrimStart('/');
    }

    /// <summary>A store whose current catalog is the one given, and which has no other.</summary>
    internal sealed class CurrentSchemaCatalog(string catalog) : ISchemaCatalogService
    {
        public Task<string> SaveAsync(string storeId, string catalogJson, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        private readonly string _hash = catalog == null ? null : Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(catalog)));

        public Task<string> GetAsync(string storeId, string hash, CancellationToken cancellationToken = default) =>
            Task.FromResult(string.IsNullOrEmpty(hash) || hash == _hash ? catalog : null);

        public Task<string> GetCurrentHashAsync(string storeId, CancellationToken cancellationToken = default) => Task.FromResult(_hash);
    }
}
