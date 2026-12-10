using Microsoft.Extensions.Configuration;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Data.Settings;

namespace VirtoCommerce.SiteBuilder.Data.Services;

/// <summary>
/// Applies a setting forced in configuration (<c>VirtoCommerce:Settings:Override</c>) under its Page Builder name
/// when the Site Builder name has none, so an installation keeps its overrides after the switch. The platform keys
/// an override by the setting's name, and Site Builder's settings have names of their own. Replaces the platform's
/// registration and reads the configuration through the platform's provider.
/// </summary>
public class PageBuilderSettingsOverrideProvider(IConfiguration configuration) : ISettingsOverrideProvider
{
    private readonly ConfigurationSettingsOverrideProvider _inner = new(configuration);

    /// <summary>Site Builder name to Page Builder name, for the settings the switch copies.</summary>
    public static IReadOnlyDictionary<string, string> PageBuilderNames { get; } =
        PageBuilderSettingsMigrationService.GlobalMappings
            .Concat(PageBuilderSettingsMigrationService.StoreMappings)
            .ToDictionary(x => x.Descriptor.Name, x => x.PageBuilderName, StringComparer.OrdinalIgnoreCase);

    public bool TryGetCurrentValue(SettingDescriptor descriptor, string objectType, string objectId, out object value)
    {
        return _inner.TryGetCurrentValue(descriptor, objectType, objectId, out value) ||
               (TryGetPageBuilderDescriptor(descriptor, out var pageBuilderDescriptor) &&
                _inner.TryGetCurrentValue(pageBuilderDescriptor, objectType, objectId, out value));
    }

    public bool TryGetDefaultValue(SettingDescriptor descriptor, string objectType, string objectId, out object value)
    {
        return _inner.TryGetDefaultValue(descriptor, objectType, objectId, out value) ||
               (TryGetPageBuilderDescriptor(descriptor, out var pageBuilderDescriptor) &&
                _inner.TryGetDefaultValue(pageBuilderDescriptor, objectType, objectId, out value));
    }

    private static bool TryGetPageBuilderDescriptor(SettingDescriptor descriptor, out SettingDescriptor pageBuilderDescriptor)
    {
        pageBuilderDescriptor = null;

        if (descriptor?.Name == null || !PageBuilderNames.TryGetValue(descriptor.Name, out var pageBuilderName))
        {
            return false;
        }

        pageBuilderDescriptor = (SettingDescriptor)descriptor.Clone();
        pageBuilderDescriptor.Name = pageBuilderName;

        return true;
    }
}
