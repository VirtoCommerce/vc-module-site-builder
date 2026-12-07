namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>The keys of a section schema and of the schema catalog, and the setting types of a custom section type's schema that its checks read.</summary>
public static class CustomSectionFields
{
    public const string SettingsKey = "settings";
    public const string IncludeSharedKey = "includeShared";
    public const string ExcludeSharedKey = "excludeShared";
    /// <summary>Of the shared schemas: the fields every section takes unless its schema excludes them.</summary>
    public const string SharedSectionsKey = "_sections";
    /// <summary>Of the shared schemas: the fields every block takes unless its schema excludes them.</summary>
    public const string SharedBlocksKey = "_blocks";
    /// <summary>Of a setting: "url" for a string that holds a link.</summary>
    public const string FormatKey = "format";
    public const string UrlFormat = "url";

    public const string StringType = "string";
    public const string TextType = "text";
    public const string SelectType = "select";
    public const string ImagesType = "images";
    public const string ListType = "list";
    public const string ObjectType = "object";
    public const string NumberType = "number";
    public const string SliderType = "slider";
    public const string CheckboxType = "checkbox";
    public const string ColorTokenType = "color-token";
    public const string CalendarType = "calendar";
}
