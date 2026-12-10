using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.Authorization;
using VirtoCommerce.StoreModule.Core.Model;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests;

internal sealed class FakeAuthorizationService(bool allowed) : IAuthorizationService
{
    // The permissions a role can scope to a store: such a claim passes the store requirement, never a named policy.
    private static readonly string[] StoreScopedPermissions = [Permissions.Read, Permissions.SharedComponentsRead, Permissions.PreviewAs];

    private readonly string _storeId;
    private readonly string[] _permissions = [];
    private readonly bool _readScoped;

    public FakeAuthorizationService(string storeId, params string[] permissions)
        : this(allowed: false)
    {
        _storeId = storeId;
        _permissions = permissions;
    }

    private FakeAuthorizationService(string storeId, string[] permissions, bool readScoped)
        : this(storeId, permissions)
    {
        _readScoped = readScoped;
    }

    /// <summary>
    /// A role that scopes builder:read to the store and holds the other permissions globally: the real handler grants a global permission for
    /// every store, so only builder:read keeps the user out of the others.
    /// </summary>
    public static FakeAuthorizationService ReadScopedTo(string storeId, params string[] permissions) => new(storeId, permissions, readScoped: true);

    public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object resource, IEnumerable<IAuthorizationRequirement> requirements) =>
        CreateResult(_storeId == null ? allowed : (IsInStore(resource) && requirements.All(IsGranted)) || (_readScoped && requirements.All(IsGlobal)));

    public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object resource, string policyName) =>
        CreateResult(_storeId == null ? allowed : _permissions.Contains(policyName) && !StoreScopedPermissions.Contains(policyName));

    private bool IsInStore(object resource) => resource switch
    {
        Store store => store.Id == _storeId,
        IHasStoreId hasStoreId => hasStoreId.StoreId == _storeId,
        _ => false,
    };

    // Store mode stands for a user who works in the store, so builder:read there comes without being listed.
    private bool IsGranted(IAuthorizationRequirement requirement) =>
        requirement is not SiteBuilderAuthorizationRequirement storeRequirement ||
        storeRequirement.Permission == Permissions.Read ||
        _permissions.Contains(storeRequirement.Permission);

    private bool IsGlobal(IAuthorizationRequirement requirement) =>
        requirement is SiteBuilderAuthorizationRequirement storeRequirement &&
        !StoreScopedPermissions.Contains(storeRequirement.Permission) &&
        _permissions.Contains(storeRequirement.Permission);

    private static Task<AuthorizationResult> CreateResult(bool succeeded) =>
        Task.FromResult(succeeded ? AuthorizationResult.Success() : AuthorizationResult.Failed());
}
