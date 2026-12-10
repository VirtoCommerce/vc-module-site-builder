using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.SiteBuilder.Core.GitContent;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Web;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

public class PageBuilderConfigurationFallbackTests
{
    private const string OverrideRoot = "VirtoCommerce:Settings:Override";

    [Fact]
    public void AddSiteBuilderOptions_BothSections_SiteBuilderWins()
    {
        var (services, keys) = AddOptions(new()
        {
            ["SiteBuilder:ThemeSnapshot:SizeWarningThreshold"] = "100",
            ["PageBuilder:ThemeSnapshot:SizeWarningThreshold"] = "200",
            ["SiteBuilder:GitContent:BaseBranch"] = "new",
            ["PageBuilder:GitContent:BaseBranch"] = "old",
        });

        Assert.Equal(100, services.GetRequiredService<IOptions<ThemeSnapshotOptions>>().Value.SizeWarningThreshold);
        Assert.Equal("new", services.GetRequiredService<IOptions<GitContentOptions>>().Value.BaseBranch);
        Assert.Empty(keys);
    }

    [Fact]
    public void AddSiteBuilderOptions_OnlyPageBuilderSections_BindsThem()
    {
        var (services, keys) = AddOptions(new()
        {
            ["PageBuilder:ThemeSnapshot:SizeWarningThreshold"] = "200",
            ["PageBuilder:GitContent:BaseBranch"] = "old",
            // an empty new section counts as absent
            ["SiteBuilder:GitContent"] = "",
        });

        Assert.Equal(200, services.GetRequiredService<IOptions<ThemeSnapshotOptions>>().Value.SizeWarningThreshold);
        Assert.Equal("old", services.GetRequiredService<IOptions<GitContentOptions>>().Value.BaseBranch);
        Assert.Equal(
            [new("PageBuilder:GitContent", GitContentOptions.SectionName), new("PageBuilder:ThemeSnapshot", ThemeSnapshotOptions.SectionName)],
            keys);
    }

    [Fact]
    public void AddSiteBuilderOptions_InvalidPageBuilderGitContent_FailsFast()
    {
        Assert.Throws<InvalidOperationException>(() => AddOptions(new()
        {
            ["PageBuilder:GitContent:Enabled"] = "true",
        }));
    }

    [Fact]
    public void WarnAboutPageBuilderConfiguration_PageBuilderKeysUsed_LogsOneWarning()
    {
        var logger = new RecordingLogger();

        Module.WarnAboutPageBuilderConfiguration(logger, [
            new("PageBuilder:GitContent", "SiteBuilder:GitContent"),
            new("PageBuilder:ThemeSnapshot", "SiteBuilder:ThemeSnapshot"),
        ]);
        Module.WarnAboutPageBuilderConfiguration(logger, []);

        var warning = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains("PageBuilder:GitContent -> SiteBuilder:GitContent", warning.Message);
        Assert.Contains("PageBuilder:ThemeSnapshot -> SiteBuilder:ThemeSnapshot", warning.Message);
    }

    [Fact]
    public void GetPageBuilderSettingsOverrideKeys_ListsOnlyTheOnesInUse()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            [$"{OverrideRoot}:CurrentValue:Global:VirtoCommerce.PageBuilderModule.General.StoreUrl"] = "https://old.example.com",
            [$"{OverrideRoot}:CurrentValue:Tenants:Store:B2B-store:VirtoCommerce_PageBuilderModule_Store_PreviewUserIds:0"] = "user-1",
            [$"{OverrideRoot}:CurrentValue:Tenants:Store:B2B-store:VirtoCommerce_PageBuilderModule_Store_PreviewUserIds:1"] = "user-2",
            // the Site Builder name is set too, so nothing is lost
            [$"{OverrideRoot}:CurrentValue:Global:VirtoCommerce.PageBuilderModule.General.OzAgentUrl"] = "https://old-oz.example.com",
            [$"{OverrideRoot}:CurrentValue:Global:SiteBuilder.General.OzAgentUrl"] = "https://oz.example.com",
            [$"{OverrideRoot}:CurrentValue:Global:Platform.SendDiagnosticData"] = "true",
            // the Site Builder name in the other form counts as set
            [$"{OverrideRoot}:DefaultValue:Global:VirtoCommerce.PageBuilderModule.General.StorePreviewPath"] = "/old",
            [$"{OverrideRoot}:DefaultValue:Global:SiteBuilder_General_StorePreviewPath"] = "/new",
            // a store whose id is a setting name is not a setting
            [$"{OverrideRoot}:CurrentValue:Tenants:Store:VirtoCommerce.PageBuilderModule.General.StoreUrl:Platform.SendDiagnosticData"] = "true",
        }).Build();

        var keys = Module.GetPageBuilderSettingsOverrideKeys(configuration).OrderBy(x => x.PageBuilderKey).ToList();

        Assert.Equal(
            [
                new($"{OverrideRoot}:CurrentValue:Global:VirtoCommerce.PageBuilderModule.General.StoreUrl", $"{OverrideRoot}:CurrentValue:Global:SiteBuilder.General.StoreUrl"),
                new($"{OverrideRoot}:CurrentValue:Tenants:Store:B2B-store:VirtoCommerce_PageBuilderModule_Store_PreviewUserIds", $"{OverrideRoot}:CurrentValue:Tenants:Store:B2B-store:SiteBuilder_Store_PreviewUserIds"),
            ],
            keys);
    }

    [Fact]
    public void WarnAboutPageBuilderSettingsOverrides_KeysFound_LogsOneWarning()
    {
        var logger = new RecordingLogger();

        Module.WarnAboutPageBuilderSettingsOverrides(logger, [
            new($"{OverrideRoot}:CurrentValue:Global:VirtoCommerce.PageBuilderModule.General.StoreUrl", $"{OverrideRoot}:CurrentValue:Global:SiteBuilder.General.StoreUrl"),
        ]);
        Module.WarnAboutPageBuilderSettingsOverrides(logger, []);

        var warning = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains("do not apply to Site Builder", warning.Message);
        Assert.Contains("VirtoCommerce.PageBuilderModule.General.StoreUrl -> " + OverrideRoot + ":CurrentValue:Global:SiteBuilder.General.StoreUrl", warning.Message);
    }

    private static (ServiceProvider Services, List<Module.RenamedConfigurationKey> Keys) AddOptions(Dictionary<string, string> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        var keys = Module.AddSiteBuilderOptions(services, configuration);
        return (services.BuildServiceProvider(), keys);
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception)));
        }
    }
}
