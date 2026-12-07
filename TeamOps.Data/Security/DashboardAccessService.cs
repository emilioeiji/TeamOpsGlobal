using Dapper;
using TeamOps.Core.Security;
using TeamOps.Data.Db;

namespace TeamOps.Data.Security;

public sealed record DashboardResourceAccess(string ButtonId, string Key, string Route, bool Available,
    bool Common, int[] Sectors);

public sealed class DashboardAccessService(SqliteConnectionFactory factory)
{
    private readonly AuthorizationService _authorization = new(factory);

    // One permission snapshot and one availability read per module, shared by all shortcuts/actions.
    public IReadOnlyList<DashboardResourceAccess> DescribeResources(int userId, int? selectedSectorId,
        bool hasOperationalIdentity)
    {
        var context = _authorization.GetContext(userId);
        using var conn = factory.CreateOpenConnection();
        var permissions = conn.Query<(string ModuleCode, string ActionCode)>(@"
            SELECT p.ModuleCode, p.ActionCode FROM ModulePermissions p
            JOIN Users u ON u.ProfileId = p.ProfileId WHERE u.Id=@userId AND p.IsAllowed=1;", new { userId })
            .Select(p => $"{p.ModuleCode}:{p.ActionCode}".ToLowerInvariant()).ToHashSet();
        var candidates = AuthorizationService.ResolveSelectedSectors(context, selectedSectorId);
        var validContext = candidates.Count > 0;
        var availability = new SectorModuleAvailabilityService(factory);
        var scopes = DashboardResourceCatalog.All.Select(r => r.Module).Distinct()
            .ToDictionary(module => module, module => availability.Filter(module, candidates).OrderBy(id => id).ToArray());
        var dhCode = System.Configuration.ConfigurationManager.AppSettings["AplDhSectorCode"];
        var dhSector = string.IsNullOrWhiteSpace(dhCode) ? 0 : conn.QuerySingleOrDefault<int>(
            "SELECT Id FROM Sectors WHERE IsActive=1 AND Code=@code COLLATE NOCASE", new { code = dhCode.Trim() });
        return DashboardResourceCatalog.All.Select(resource =>
        {
            var permission = AdministrativeAccessPolicy.GetOverride(context, resource.Module, resource.Action)
                ?? permissions.Contains($"{resource.Module}:{resource.Action}");
            var administrativeIdentity = resource.Module == ModuleCodes.Operators
                && !selectedSectorId.HasValue && context.AuthorizedSectorIds.Count == 0;
            var available = permission && (!selectedSectorId.HasValue || validContext)
                && (!resource.RequiresOperationalIdentity || hasOperationalIdentity)
                && (DashboardResourceCatalog.IsGlobal(resource.Module) || administrativeIdentity
                    || validContext && scopes[resource.Module].Length > 0);
            if (resource.Key == "aplDh")
                return new DashboardResourceAccess(resource.ButtonId, resource.Key, resource.Route, available && scopes[resource.Module].Contains(dhSector),
                    false, available && scopes[resource.Module].Contains(dhSector) ? [dhSector] : []);
            return new DashboardResourceAccess(resource.ButtonId, resource.Key, resource.Route, available,
                DashboardResourceCatalog.IsCommon(resource.Module), available ? scopes[resource.Module] : []);
        }).ToArray();
    }

    public bool CanOpen(int userId, string module, string action, int? selectedSectorId)
    {
        if (!_authorization.IsAllowed(userId, module, action, selectedSectorId)) return false;
        if (DashboardResourceCatalog.IsGlobal(module)) return true;
        var context = _authorization.GetContext(userId);
        if (module == ModuleCodes.Operators && context.AuthorizedSectorIds.Count == 0 && !selectedSectorId.HasValue)
            return true;
        return _authorization.GetModuleContext(userId, module, selectedSectorId, action).AuthorizedSectorIds.Count > 0;
    }

    public bool CanUseRoute(int userId, string route, int? selectedSectorId, bool hasOperationalIdentity)
    {
        var resource = DashboardResourceCatalog.All.FirstOrDefault(item => item.Route == route);
        if (resource?.Key == "aplDh")
            return hasOperationalIdentity && new Services.AplDhService(factory, userId, selectedSectorId).Sector(PermissionActions.View) > 0;
        return resource != null && (!resource.RequiresOperationalIdentity || hasOperationalIdentity)
            && CanOpen(userId, resource.Module, resource.Action, selectedSectorId);
    }
}
