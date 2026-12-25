using System.Diagnostics.CodeAnalysis;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>Reads theme files and catalogs as written: a string that looks like a date stays that string, as the designer sends it.</summary>
public static class ThemeJson
{
    public static JToken Parse(string json)
    {
        using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
        var token = JToken.ReadFrom(reader);
        while (reader.Read())
        {
            // as JToken.Parse: the reader throws on anything but a comment after the document
        }

        return token;
    }

    public static JObject ParseObject(string json) =>
        Parse(json) as JObject ?? throw new JsonReaderException("The JSON document is not an object.");

    /// <returns><c>null</c> for no content, or one that is not JSON.</returns>
    [SuppressMessage("Major Code Smell", "S1168:Empty arrays and collections should be returned instead of null",
        Justification = "null means there is no JSON to read, which an empty token would not say.")]
    internal static JToken TryParse(string content)
    {
        try
        {
            return content == null ? null : Parse(content);
        }
        catch (JsonReaderException)
        {
            return null;
        }
    }

    /// <returns><c>null</c> for no value, or one that is not a text.</returns>
    public static string GetString(JObject item, string name) => item[name] is JValue { Type: JTokenType.String } value ? (string)value : null;
}
