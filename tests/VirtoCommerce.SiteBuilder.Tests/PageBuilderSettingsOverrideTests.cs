using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Data.Settings;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.Web;
using Xunit;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.Settings;

namespace VirtoCommerce.SiteBuilder.Tests;

public class PageBuilderSettingsOverrideTests
{
    private const string Root = "VirtoCommerce:Settings:Override";

    [Fact]
    public void TryGetCurrentValue_OnlyPageBuilderName_AppliesIt()
    {
        var provider = CreateProvider(new()
        {
            [$"{Root}:CurrentValue:Global:VirtoCommerce.PageBuilderModule.General.StoreUrl"] = "https://old.example.com",
        });

        Assert.True(provider.TryGetCurrentValue(General.StoreUrl, null, null, out var value));
        Assert.Equal("https://old.example.com", value);
    }

    [Fact]
    public void TryGetCurrentValue_BothNames_SiteBuilderWins()
    {
        var provider = CreateProvider(new()
        {
            [$"{Root}:CurrentValue:Global:VirtoCommerce.PageBuilderModule.General.StoreUrl"] = "https://old.example.com",
            [$"{Root}:CurrentValue:Global:SiteBuilder.General.StoreUrl"] = "https://new.example.com",
        });

        Assert.True(provider.TryGetCurrentValue(General.StoreUrl, null, null, out var value));
        Assert.Equal("https://new.example.com", value);
    }

    [Fact]
    public void TryGetCurrentValue_PageBuilderNameWithUnderscoresForAStore_AppliesIt()
    {
        var provider = CreateProvider(new()
        {
            [$"{Root}:CurrentValue:Tenants:Store:B2B-store:VirtoCommerce_PageBuilderModule_Store_GitContentEnabled"] = "true",
        });

        Assert.True(provider.TryGetCurrentValue(StoreLevelSettings.GitContentEnabled, "Store", "B2B-store", out var value));
        Assert.Equal(true, value);
        Assert.False(provider.TryGetCurrentValue(StoreLevelSettings.GitContentEnabled, "Store", "Electronics", out _));
    }

    [Fact]
    public void TryGetDefaultValue_OnlyPageBuilderName_AppliesIt()
    {
        var provider = CreateProvider(new()
        {
            [$"{Root}:DefaultValue:Global:VirtoCommerce.PageBuilderModule.General.StorePreviewPath"] = "/preview",
        });

        Assert.True(provider.TryGetDefaultValue(General.StorePreviewPath, null, null, out var value));
        Assert.Equal("/preview", value);
    }

    [Fact]
    public void TryGetCurrentValue_SettingPageBuilderDidNotHave_LeftAlone()
    {
        var provider = CreateProvider(new()
        {
            [$"{Root}:CurrentValue:Global:VirtoCommerce.PageBuilderModule.General.StoreUrl"] = "https://old.example.com",
        });
        var other = new SettingDescriptor { Name = "Some.Other.Setting", ValueType = SettingValueType.ShortText };

        Assert.False(provider.TryGetCurrentValue(other, null, null, out _));
        Assert.Equal("SiteBuilder.General.StoreUrl", General.StoreUrl.Name);
    }

    [Fact]
    public void AddPageBuilderSettingsOverrides_WrapsThePlatformProvider()
    {
        var configuration = Build(new()
        {
            [$"{Root}:CurrentValue:Global:VirtoCommerce.PageBuilderModule.General.OzAgentUrl"] = "https://oz.example.com",
        });
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<ISettingsOverrideProvider, ConfigurationSettingsOverrideProvider>();

        Module.AddPageBuilderSettingsOverrides(services);
        Module.AddPageBuilderSettingsOverrides(new ServiceCollection());

        var provider = services.BuildServiceProvider().GetRequiredService<ISettingsOverrideProvider>();
        Assert.IsType<PageBuilderSettingsOverrideProvider>(provider);
        Assert.True(provider.TryGetCurrentValue(General.OzAgentUrl, null, null, out var value));
        Assert.Equal("https://oz.example.com", value);
        Assert.Single(services, x => x.ServiceType == typeof(ISettingsOverrideProvider));
    }

    [Fact]
    public void GetPageBuilderSettingsOverrideKeys_ListsOnlyTheOnesInUse()
    {
        var configuration = Build(new()
        {
            [$"{Root}:CurrentValue:Global:VirtoCommerce.PageBuilderModule.General.StoreUrl"] = "https://old.example.com",
            [$"{Root}:CurrentValue:Tenants:Store:B2B-store:VirtoCommerce_PageBuilderModule_Store_PreviewUserIds:0"] = "user-1",
            [$"{Root}:CurrentValue:Tenants:Store:B2B-store:VirtoCommerce_PageBuilderModule_Store_PreviewUserIds:1"] = "user-2",
            // the Site Builder name is set too, so the Page Builder one is not read
            [$"{Root}:CurrentValue:Global:VirtoCommerce.PageBuilderModule.General.OzAgentUrl"] = "https://old-oz.example.com",
            [$"{Root}:CurrentValue:Global:SiteBuilder.General.OzAgentUrl"] = "https://oz.example.com",
            [$"{Root}:CurrentValue:Global:Platform.SendDiagnosticData"] = "true",
        });

        var keys = Module.GetPageBuilderSettingsOverrideKeys(configuration).OrderBy(x => x.PageBuilderKey).ToList();

        Assert.Equal(
            [
                new($"{Root}:CurrentValue:Global:VirtoCommerce.PageBuilderModule.General.StoreUrl", $"{Root}:CurrentValue:Global:SiteBuilder.General.StoreUrl"),
                new($"{Root}:CurrentValue:Tenants:Store:B2B-store:VirtoCommerce_PageBuilderModule_Store_PreviewUserIds", $"{Root}:CurrentValue:Tenants:Store:B2B-store:SiteBuilder_Store_PreviewUserIds"),
            ],
            keys);
    }

    private static PageBuilderSettingsOverrideProvider CreateProvider(Dictionary<string, string> values)
    {
        return new PageBuilderSettingsOverrideProvider(new ConfigurationSettingsOverrideProvider(Build(values)));
    }

    private static IConfigurationRoot Build(Dictionary<string, string> values)
    {
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }
}
