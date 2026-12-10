using FluentValidation;
using VirtoCommerce.SiteBuilder.Core.Models;

namespace VirtoCommerce.SiteBuilder.Data.Validation;

public class DesignerSaveRequestValidator : AbstractValidator<DesignerSaveRequest>
{
    public DesignerSaveRequestValidator(IValidator<DesignerSavePage> pageValidator)
    {
        ClassLevelCascadeMode = CascadeMode.Stop;

        RuleFor(x => x)
            .Must(x => x.Page != null || x.ThemeFiles?.Count > 0)
            .WithMessage("Name the page or a theme file.");

        RuleFor(x => x.ThemeFiles)
            .Must(files => DesignerThemeFiles.AreNamedOnce(files?.Select(x => x?.Path).ToList()))
            .WithMessage(DesignerThemeFiles.NamingError);

        RuleFor(x => x.Page)
            .SetValidator(pageValidator)
            .When(x => x.Page != null);

        RuleFor(x => x.Page.Content)
            .PageEnvelope()
            .When(x => !string.IsNullOrEmpty(x.Page?.GroupId));

        RuleFor(x => x)
            .Must(x => AreSides(x.Page?.Resolutions) && x.ThemeFiles?.All(file => AreSides(file?.Resolutions)) != false)
            .WithMessage($"A resolution is \"{ContentMergeSides.Mine}\" or \"{ContentMergeSides.Theirs}\".");
    }

    private static bool AreSides(IDictionary<string, string> resolutions) =>
        resolutions?.Values.All(x => x is ContentMergeSides.Mine or ContentMergeSides.Theirs) != false;
}
