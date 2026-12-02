namespace VirtoCommerce.SiteBuilder.Core.Models;

/// <param name="Status">The status the page has to be at.</param>
/// <param name="ExpectedContent">The content the page has to hold, character for character.</param>
public sealed record GroupedPageContentReplacement(string PageId, string Status, string ExpectedContent, string Content);
