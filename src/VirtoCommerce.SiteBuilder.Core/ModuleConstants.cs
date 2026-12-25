using VirtoCommerce.Platform.Core.Settings;

namespace VirtoCommerce.SiteBuilder.Core
{
    public static class ModuleConstants
    {
        public const string DefaultPageContent = "{ \"settings\": {}, \"content\": [] }";

        public const string DraftSuffix = "-draft";

        public static class ContentProviders
        {
            /// <summary>
            /// <see cref="VirtoCommerce.Pages.Core.ContentProviders.IPageContentProvider.ProviderName"/> of the Site Builder
            /// content provider. Consumers (for example, the standalone preview in XCMS) select the provider by this name,
            /// so it is a public contract and must not change.
            /// </summary>
            public const string SiteBuilder = "PageBuilder";
        }

        public static class SharedComponents
        {
            public const string ReferenceType = "componentRef";
            public const string ReferenceProperty = "componentRef";
            public const int NameMaxLength = 128;
        }

        public static class Theme
        {
            public const string DefaultThemeName = "default";
            public const string ThemeNamePropertyName = "DefaultThemeName";
            public const string FallbackLanguage = "en-US";

            /// <summary>
            /// The content type of the theme files the builder writes, as Content:PathMappings names it: they are kept apart from the theme
            /// folder, which a storefront deploy replaces.
            /// </summary>
            public const string ContentType = "sitebuilder";

            public static IReadOnlyList<string> DefaultContentPath { get; } = ["SiteBuilder", "_storeId"];
        }

        public static class Palette
        {
            public const string Light = "light";
            public const string Dark = "dark";

            /// <summary>WCAG 2.2 AA minimum contrast of normal text.</summary>
            public const double TextContrastRatio = 4.5;

            /// <summary>WCAG 2.2 AA minimum contrast of large text, icons and UI components.</summary>
            public const double NonTextContrastRatio = 3;
        }

        public static class GitHistory
        {
            public const int DefaultPageSize = 20;

            public const string SavedSummary = "Saved";
            public const string PublishedSummary = "Published";
            public const string DiscardedSummary = "Discarded unpublished changes";
            public const string RestoredSummary = "Restored";
            public const string PageSettingsMovedSummary = "Moved page settings to sections";
            public const string PageSettingsRolledBackSummary = "Rolled back the move of page settings to sections";

            public const int RestoredVersionLength = 7;
        }

        public static class PageSettingsMigration
        {
            public const int DefaultPageSize = 20;
        }

        public static class Headers
        {
            public const string SaveId = "X-SiteBuilder-Save";
        }

        public static class ChangePreview
        {
            public const string Page = "page";
            public const string FilePage = "file-page";
            public const string ThemeFile = "theme-file";
            public const string MultilanguagePage = "multilanguage-page";
            public const string SharedComponent = "shared-component";

            public const string Content = "content";
            public const string Status = "status";
            public const string Name = "name";
            public const string Permalink = "permalink";
            public const string StoreId = "storeId";
            public const string CultureName = "cultureName";
            public const string DefaultCultureName = "defaultCultureName";
            public const string OrganizationId = "organizationId";
            public const string Visibility = "visibility";
            public const string UserGroups = "userGroups";
            public const string StartDate = "startDate";
            public const string EndDate = "endDate";
            public const string MultilanguagePageId = "multilanguagePageId";
            public const string OverriddenFields = "overriddenFields";
            public const string SourceRevisionDate = "sourceRevisionDate";

            /// <summary>The status of what a publication takes off the live site; the other statuses are <see cref="PageStatuses"/>.</summary>
            public const string Removed = "Removed";
        }

        public static class PageStatuses
        {
            public const string Draft = "Draft";
            public const string Published = "Published";
            public const string Archived = "Archived";
        }

        public static class PageTypes
        {
            public const string Landing = "Landing";
            public const string Multilanguage = "Multilanguage";
        }

        public static class TranslationStatuses
        {
            /// <summary>A store language (or the requested one) has no version.</summary>
            public const string Missing = "Missing";

            /// <summary>A translation is behind the source language version.</summary>
            public const string Outdated = "Outdated";
        }

        public static class SchemaKinds
        {
            public const string Sections = "sections";
            public const string Templates = "templates";
            public const string Blocks = "blocks";
            public const string Objects = "objects";
            public const string Shared = "shared";

            public static IReadOnlyList<string> All { get; } = [Sections, Templates, Blocks, Objects, Shared];
        }

        public static class PageLifecycleFilters
        {
            public const string Drafts = "drafts";
            public const string Pending = "pending";
            public const string Active = "active";
            public const string Archived = "archived";
        }

        public static class Security
        {
            public static class Permissions
            {
                public const string Theme = "builder:theme";
                public const string Templates = "builder:templates";
                public const string Access = "builder:access";
                public const string Create = "builder:create";
                public const string Read = "builder:read";
                public const string Update = "builder:update";
                public const string Delete = "builder:delete";
                public const string Publish = "builder:publish";
                public const string SharedComponentsRead = "builder:shared-components:read";
                public const string SharedComponentsCreate = "builder:shared-components:create";
                public const string SharedComponentsUpdate = "builder:shared-components:update";
                public const string SharedComponentsDelete = "builder:shared-components:delete";

                /// <summary>
                /// Promoting a page to production. Deliberately separate from <see cref="Publish"/>: that
                /// one writes to the environment editors work against, this one changes the public site.
                /// Folding them together would make "may edit pages" mean "may change the live site".
                /// </summary>
                public const string Promote = "builder:promote";

                public const string PreviewAs = "builder:preview-as";

                public static string[] AllPermissions { get; } =
                [
                    Theme,
                    Templates,
                    Access,
                    Create,
                    Read,
                    Update,
                    Delete,
                    Publish,
                    Promote,
                    PreviewAs,
                    SharedComponentsRead,
                    SharedComponentsCreate,
                    SharedComponentsUpdate,
                    SharedComponentsDelete,
                ];
            }

            public static class GrantTypes
            {
                /// <summary>Exchanges a preview code for an access token of the user the designer previews as.</summary>
                public const string SiteBuilderPreview = "site_builder_preview";
            }

            public static class PreviewAuth
            {
                public const string CodePurpose = "VirtoCommerce.SiteBuilder.PreviewCode.v1";

                public static readonly TimeSpan CodeLifetime = TimeSpan.FromSeconds(60);

                /// <summary>The sign-in log type of a preview token, at most 32 characters.</summary>
                public const string SignInType = "SiteBuilderPreview";

                public const string PageLinkPurpose = "VirtoCommerce.SiteBuilder.PreviewPageLink.v1";

                /// <summary>
                /// Starts the page id of a preview link. A page group or page id and a content document id (base64 with '-' for '=') never
                /// hold a dot.
                /// </summary>
                public const string PageLinkPrefix = "preview.";

                public const string ThemeLinkPurpose = "VirtoCommerce.SiteBuilder.PreviewThemeLink.v1";

                /// <summary>How long a preview link opened from the designer shows the draft: reloads of the tab work meanwhile.</summary>
                public static readonly TimeSpan PageLinkLifetime = TimeSpan.FromHours(1);
            }
        }

        public static class Settings
        {
            /// <summary>
            /// Object type store-level settings are registered and looked up under. Matches
            /// <c>nameof(Store)</c>, kept here so layers that only need the key do not have to
            /// reference the store module.
            /// </summary>
            public const string StoreSettingsObjectType = "Store";

            public static class General
            {
                public static SettingDescriptor StoreUrl { get; } = new()
                {
                    Name = "SiteBuilder.General.StoreUrl",
                    GroupName = "CMS|General",
                    ValueType = SettingValueType.ShortText
                };

                public static SettingDescriptor StorePreviewPath { get; } = new()
                {
                    Name = "SiteBuilder.General.StorePreviewPath",
                    ValueType = SettingValueType.ShortText,
                    GroupName = "CMS|General",
                    DefaultValue = "/designer-preview"
                };

                public static SettingDescriptor OzAgentUrl { get; } = new()
                {
                    Name = "SiteBuilder.General.OzAgentUrl",
                    GroupName = "CMS|General",
                    ValueType = SettingValueType.ShortText,
                    DefaultValue = "",
                };

                public static IEnumerable<SettingDescriptor> AllGeneralSettings
                {
                    get
                    {
                        yield return StoreUrl;
                        yield return StorePreviewPath;
                        yield return OzAgentUrl;
                    }
                }
            }

            public static class Migration
            {
                public static SettingDescriptor MetadataFromContentMigrated { get; } = new()
                {
                    Name = "VirtoCommerce.PageBuilderModule.Migration.MetadataFromContentMigrated",
                    GroupName = "CMS|Migration",
                    ValueType = SettingValueType.Boolean,
                    DefaultValue = false,
                };

                public static SettingDescriptor AssetReferenceIndexMigrated { get; } = new()
                {
                    Name = "VirtoCommerce.PageBuilderModule.Migration.AssetReferenceIndexMigrated",
                    GroupName = "CMS|Migration",
                    ValueType = SettingValueType.Boolean,
                    DefaultValue = false,
                };

                public static SettingDescriptor SettingsCopiedFromPageBuilder { get; } = new()
                {
                    Name = "SiteBuilder.Migration.SettingsCopiedFromPageBuilder",
                    GroupName = "CMS|Migration",
                    ValueType = SettingValueType.Boolean,
                    DefaultValue = false,
                    IsHidden = true,
                };

                public static IEnumerable<SettingDescriptor> AllMigrationSettings
                {
                    get
                    {
                        yield return MetadataFromContentMigrated;
                        yield return AssetReferenceIndexMigrated;
                        yield return SettingsCopiedFromPageBuilder;
                    }
                }
            }

            public static class StoreLevelSettings
            {
                public static SettingDescriptor PreviewUserIds { get; } = new()
                {
                    Name = "SiteBuilder.Store.PreviewUserIds",
                    GroupName = "CMS|Site builder",
                    ValueType = SettingValueType.LongText,
                    DefaultValue = "",
                };

                /// <summary>
                /// Turns the git content flow on for this store: pages are edited on git work branches
                /// and published by merging into the production branch, instead of being written straight
                /// to blob storage. Off by default — a store keeps its current behaviour until someone
                /// opts it in. The connection itself (repository, token, base branch) lives in
                /// appsettings under <see cref="GitContent.GitContentOptions.SectionName"/>; this switch
                /// only decides which stores use it.
                /// </summary>
                public static SettingDescriptor GitContentEnabled { get; } = new()
                {
                    Name = "SiteBuilder.Store.GitContentEnabled",
                    GroupName = "CMS|Site builder",
                    ValueType = SettingValueType.Boolean,
                    DefaultValue = false,
                };

                public static SettingDescriptor GitContentRepository { get; } = new()
                {
                    Name = "SiteBuilder.Store.GitContentRepository",
                    GroupName = "CMS|Site builder",
                    ValueType = SettingValueType.ShortText,
                    DefaultValue = "",
                };

                private const int DefaultDesignLimit = 50;

                /// <summary>
                /// How many own designs a store's theme keeps, deleted ones counted until the publication removes them: a design made past it
                /// is refused.
                /// </summary>
                public static SettingDescriptor DesignLimit { get; } = new()
                {
                    Name = "SiteBuilder.Store.DesignLimit",
                    GroupName = "CMS|Site builder",
                    ValueType = SettingValueType.Integer,
                    DefaultValue = DefaultDesignLimit,
                };

                public static IEnumerable<SettingDescriptor> AllStoreLevelSettings
                {
                    get
                    {
                        yield return PreviewUserIds;
                        yield return GitContentEnabled;
                        yield return GitContentRepository;
                        yield return DesignLimit;
                    }
                }
            }

            public static class GitHub
            {
                /// <summary>Encrypted with the data protection keys.</summary>
                public static SettingDescriptor AppConnection { get; } = new()
                {
                    Name = "SiteBuilder.GitHub.AppConnection",
                    GroupName = "CMS|Site builder",
                    ValueType = SettingValueType.LongText,
                    DefaultValue = "",
                    IsHidden = true,
                };

                public static IEnumerable<SettingDescriptor> AllGitHubSettings
                {
                    get
                    {
                        yield return AppConnection;
                    }
                }
            }

            public static IEnumerable<SettingDescriptor> AllSettings =>
                General.AllGeneralSettings
                    .Union(Migration.AllMigrationSettings)
                    .Union(GitHub.AllGitHubSettings)
                    .Union(StoreLevelSettings.AllStoreLevelSettings);
        }
    }
}
