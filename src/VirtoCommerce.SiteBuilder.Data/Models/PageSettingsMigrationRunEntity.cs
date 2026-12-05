using System.ComponentModel.DataAnnotations;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.Platform.Core.Common;
using static VirtoCommerce.Platform.Data.Infrastructure.DbContextBase;

namespace VirtoCommerce.SiteBuilder.Data.Models;

/// <summary>A check, a move or a rollback of a store's page settings, with its progress and its report.</summary>
public class PageSettingsMigrationRunEntity : AuditableEntity
{
    [StringLength(IdLength)]
    [Required]
    public string StoreId { get; set; }

    [StringLength(32)]
    [Required]
    public string Action { get; set; }

    [StringLength(32)]
    [Required]
    public string State { get; set; }

    /// <summary>When the run last told that it goes on: a run silent for too long was interrupted.</summary>
    public DateTime HeartbeatDate { get; set; }

    public DateTime? FinishedDate { get; set; }

    public int ProcessedCount { get; set; }

    public int TotalCount { get; set; }

    public string Error { get; set; }

    /// <summary>The totals and the findings about the store as JSON, apart from the report, which a poll of the progress does not need.</summary>
    public string Summary { get; set; }

    /// <summary>The documents of the run as JSON.</summary>
    public string Report { get; set; }

    /// <summary>Without the summary and the report, which are JSON.</summary>
    public PageSettingsMigrationRun ToModel(PageSettingsMigrationRun model)
    {
        ArgumentNullException.ThrowIfNull(model);

        model.Id = Id;
        model.CreatedBy = CreatedBy;
        model.CreatedDate = CreatedDate;

        model.Action = Enum.Parse<PageSettingsMigrationAction>(Action);
        model.State = Enum.Parse<PageSettingsMigrationState>(State);
        model.FinishedDate = FinishedDate;
        model.ProcessedCount = ProcessedCount;
        model.TotalCount = TotalCount;
        model.Error = Error;

        return model;
    }
}
