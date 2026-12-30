namespace VirtoCommerce.SiteBuilder.Core.Models;

/// <summary>A write that replaces saved content does not say which version of it: nothing is written.</summary>
public sealed class SiteBuilderContentVersionRequiredException(string message) : Exception(message);
