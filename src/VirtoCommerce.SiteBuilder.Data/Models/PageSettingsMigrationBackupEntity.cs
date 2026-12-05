using System.ComponentModel.DataAnnotations;
using VirtoCommerce.Platform.Core.Common;
using static VirtoCommerce.Platform.Data.Infrastructure.DbContextBase;

namespace VirtoCommerce.SiteBuilder.Data.Models;

/// <summary>A document as it was before a run wrote it.</summary>
public class PageSettingsMigrationBackupEntity : Entity
{
    [StringLength(IdLength)]
    [Required]
    public string RunId { get; set; }

    [StringLength(32)]
    [Required]
    public string Kind { get; set; }

    /// <summary>The group id and the page id of a database page, as <c>{groupId}/{pageId}</c>; the content type and the path of a file page.</summary>
    [StringLength(1024)]
    [Required]
    public string DocumentId { get; set; }

    [StringLength(32)]
    [Required]
    public string Version { get; set; }

    [Required]
    public string OriginalContent { get; set; }

    /// <summary>The content version of what the run wrote: a document at another one was edited since, and a rollback leaves it alone.</summary>
    [StringLength(64)]
    [Required]
    public string WrittenContentVersion { get; set; }
}
