namespace VirtoCommerce.SiteBuilder.Core.Models;

/// <summary>Why a run skipped a document, or failed to write it.</summary>
public static class PageSettingsMigrationReasons
{
    public const string Empty = "empty";
    public const string InvalidJson = "invalid-json";
    public const string UnknownFormat = "unknown-format";
    public const string HeaderIsNotText = "header-is-not-text";

    /// <summary>Saved by someone else between the read and the write of the run.</summary>
    public const string ChangedMeanwhile = "changed-meanwhile";

    /// <summary>Edited after the move, so a rollback would lose the edit.</summary>
    public const string EditedSince = "edited-since";

    /// <summary>Deleted or archived after the move.</summary>
    public const string DocumentGone = "document-gone";

    /// <summary>In a repository assigned by hand, whose own deployment takes the pages live.</summary>
    public const string CustomerRepository = "customer-repository";

    /// <summary>On an editor's branch of the store's repository: an editor's work the run does not touch.</summary>
    public const string UnpublishedDraft = "unpublished-draft";

    /// <summary>The store keeps its pages in git, and the repository cannot be used now.</summary>
    public const string GitUnavailable = "git-unavailable";

    public const string WriteFailed = "write-failed";
}
