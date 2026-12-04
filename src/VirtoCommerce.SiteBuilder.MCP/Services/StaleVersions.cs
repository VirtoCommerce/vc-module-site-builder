using System.Text.Json.Nodes;
using VirtoCommerce.SiteBuilder.Data.Services;

namespace VirtoCommerce.SiteBuilder.MCP.Services;

/// <summary>
/// What an edit refused for a stale version_token tells the agent besides the refusal: the version stored now and its sections, so that it can
/// repeat the edit there. Someone else's change to a section the edit touches would be lost by repeating it blindly, so it is told to read those again.
/// </summary>
public static class StaleVersions
{
    private const int MaxListed = 40;

    public static string Describe(string currentToken, JsonArray sections)
    {
        var rows = sections?.OfType<JsonObject>().Select(x => $"{SiteBuilderPageItems.GetId(x)} ({SiteBuilderPageItems.GetItemType(x)})").ToList() ?? [];
        var listed = rows.Count > MaxListed ? $"{string.Join(", ", rows.Take(MaxListed))} and {rows.Count - MaxListed} more" : string.Join(", ", rows);
        var sectionsText = rows.Count == 0 ? "no sections" : $"the sections {listed}";

        return $" It is now at version_token '{currentToken}', with {sectionsText}. Someone else may have changed the sections your operations touch: " +
            "read them again and check them before you repeat the edit with that version_token.";
    }

    public static string Describe(string currentToken) =>
        $" It is now at version_token '{currentToken}'. Read it again and check what changed before you repeat the edit with that version_token.";
}
