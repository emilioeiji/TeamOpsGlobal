using Dapper;
using TeamOps.Core.Security;
using TeamOps.Data.Db;

namespace TeamOps.Data.Security;

public sealed class SectorModuleAvailabilityService(SqliteConnectionFactory factory)
{
    public HashSet<int> Filter(string moduleCode, IEnumerable<int> sectorIds)
    {
        var ids = sectorIds.Distinct().ToArray();
        if (ids.Length == 0) return [];
        using var conn = factory.CreateOpenConnection();
        return conn.Query<int>(@"
            SELECT s.Id FROM Sectors s
            JOIN OrganizationNodes n ON n.Id = s.OrganizationNodeId AND n.IsActive = 1
            LEFT JOIN SectorModuleAvailability availability
              ON availability.SectorId = s.Id AND availability.ModuleCode = @moduleCode COLLATE NOCASE
            WHERE s.Id IN @ids AND s.IsActive = 1
              AND COALESCE(availability.IsEnabled,
                  CASE WHEN @defaultEnabled = 1 OR s.Code = @dhCode COLLATE NOCASE THEN 1 ELSE 0 END) = 1
              AND (@requiresSobra = 0 OR EXISTS (
                  SELECT 1 FROM SectorCapabilities c WHERE c.SectorId = s.Id
                  AND c.FeatureCode = 'sobra-de-peca' AND c.IsActive = 1));",
            new { ids, moduleCode, dhCode = Services.DhOptions.EffectiveSectorCode, defaultEnabled = moduleCode != ModuleCodes.Production ? 1 : 0,
                requiresSobra = moduleCode == ModuleCodes.SobraDePeca ? 1 : 0 }).ToHashSet();
    }
}
