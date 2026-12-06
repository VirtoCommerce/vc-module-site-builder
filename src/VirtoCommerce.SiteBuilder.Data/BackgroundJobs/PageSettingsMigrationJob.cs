using System.Security.Claims;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.Platform.Core.Jobs;
using VirtoCommerce.Platform.Core.Security;

namespace VirtoCommerce.SiteBuilder.Data.BackgroundJobs;

public class PageSettingsMigrationJobPayload
{
    public string StoreId { get; set; }

    public string RunId { get; set; }

    public PageSettingsMigrationAction Action { get; set; }

    /// <summary>Of the user who started the run: the author of its commits and of its history versions.</summary>
    public string UserName { get; set; }

    public string UserEmail { get; set; }

    /// <summary>Whom the platform records as the author of a save in the request that started the run: under login on behalf, the operator.</summary>
    public string CurrentUserName { get; set; }
}

public class PageSettingsMigrationJob(PageSettingsMigrationRunner runner, IUserNameResolver userNameResolver)
    : IBackgroundJobHandler<PageSettingsMigrationJobPayload>
{
    private const string AuthenticationType = "PageSettingsMigration";

    public virtual Task Execute(PageSettingsMigrationJobPayload payload, IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        // a job has no request user, so without this the saved entities record no author
        userNameResolver.SetCurrentUserName(payload.CurrentUserName);

        return runner.RunAsync(payload.StoreId, payload.RunId, payload.Action, CreateUser(payload), cancellationToken);
    }

    private static ClaimsPrincipal CreateUser(PageSettingsMigrationJobPayload payload)
    {
        var identity = new ClaimsIdentity(AuthenticationType);
        if (!string.IsNullOrEmpty(payload.UserName))
        {
            identity.AddClaim(new Claim(ClaimTypes.Name, payload.UserName));
        }

        if (!string.IsNullOrEmpty(payload.UserEmail))
        {
            identity.AddClaim(new Claim(ClaimTypes.Email, payload.UserEmail));
        }

        return new ClaimsPrincipal(identity);
    }
}
