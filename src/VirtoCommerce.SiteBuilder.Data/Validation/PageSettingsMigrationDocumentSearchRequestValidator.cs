using FluentValidation;
using VirtoCommerce.SiteBuilder.Core.Models;
using static VirtoCommerce.Platform.Data.Infrastructure.DbContextBase;

namespace VirtoCommerce.SiteBuilder.Data.Validation;

public class PageSettingsMigrationDocumentSearchRequestValidator : AbstractValidator<PageSettingsMigrationDocumentSearchRequest>
{
    // a report is read from one JSON value, so a page of it is cut in memory
    private const int MaxTake = 1000;

    public PageSettingsMigrationDocumentSearchRequestValidator(IValidator<SiteBuilderStoreRequest> storeRequestValidator)
    {
        ClassLevelCascadeMode = CascadeMode.Stop;
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(x => x.RunId)
            .NotEmpty()
            .WithMessage("runId is required.")
            .MaximumLength(IdLength)
            .WithMessage($"runId must not be longer than {IdLength} characters.");

        RuleFor(x => x.Skip)
            .GreaterThanOrEqualTo(0)
            .WithMessage("skip must not be negative.");

        RuleFor(x => x.Take)
            .InclusiveBetween(1, MaxTake)
            .WithMessage($"take must be between 1 and {MaxTake}.");

        Include(storeRequestValidator);
    }
}
