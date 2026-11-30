using TeamOps.Core.Security;
using TeamOps.Data.Db;

namespace TeamOps.Data.Security
{
    public sealed class AuthorizationService
    {
        private readonly SqliteConnectionFactory _factory;

        public AuthorizationService(SqliteConnectionFactory factory)
        {
            _factory = factory;
        }

        public UserAccessContext GetContext(int userId)
        {
            using var conn = _factory.CreateOpenConnection();
            using var userCommand = conn.CreateCommand();
            userCommand.CommandText = @"
                SELECT u.Id, COALESCE(u.CodigoFJ, ''), p.Code, p.HierarchyRank,
                       p.ScopeMode, u.ReferenceNodeId, u.AdminAccessEnabled
                FROM Users u
                JOIN AccessProfiles p ON p.Id = u.ProfileId AND p.IsActive = 1
                JOIN OrganizationNodes reference ON reference.Id = u.ReferenceNodeId AND reference.IsActive = 1
                WHERE u.Id = @userId AND u.IsActive = 1;";
            userCommand.Parameters.AddWithValue("@userId", userId);

            int referenceNodeId;
            string codigoFJ;
            string profileCode;
            int hierarchyRank;
            string scopeMode;
            bool? adminAccessEnabled;
            using (var reader = userCommand.ExecuteReader())
            {
                if (!reader.Read())
                    throw new UnauthorizedAccessException("Usuario inativo ou sem configuracao de acesso valida.");

                codigoFJ = reader.GetString(1);
                profileCode = reader.GetString(2);
                hierarchyRank = reader.GetInt32(3);
                scopeMode = reader.GetString(4);
                referenceNodeId = reader.GetInt32(5);
                adminAccessEnabled = reader.IsDBNull(6) ? null : reader.GetInt32(6) == 1;
            }

            var sectorIds = scopeMode == "OrganizationTree"
                ? GetTreeSectorIds(conn, referenceNodeId)
                : GetAssignedSectorIds(conn, userId, referenceNodeId);

            return new UserAccessContext
            {
                UserId = userId,
                CodigoFJ = codigoFJ,
                ProfileCode = profileCode,
                HierarchyRank = hierarchyRank,
                AdminAccessEnabled = adminAccessEnabled,
                ScopeMode = scopeMode,
                ReferenceNodeId = referenceNodeId,
                AuthorizedSectorIds = sectorIds
            };
        }

        public bool IsAllowed(int userId, string moduleCode, string actionCode, int? sectorId = null)
        {
            var context = GetContext(userId);
            if (sectorId.HasValue && !context.AuthorizedSectorIds.Contains(sectorId.Value))
                return false;

            var administrativeOverride = AdministrativeAccessPolicy.GetOverride(context, Normalize(moduleCode), Normalize(actionCode));
            if (administrativeOverride.HasValue) return administrativeOverride.Value;

            using var conn = _factory.CreateOpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT EXISTS (
                    SELECT 1
                    FROM Users u
                    JOIN ModulePermissions permission ON permission.ProfileId = u.ProfileId
                    WHERE u.Id = @userId
                      AND permission.ModuleCode = @moduleCode COLLATE NOCASE
                      AND permission.ActionCode = @actionCode COLLATE NOCASE
                      AND permission.IsAllowed = 1
                );";
            cmd.Parameters.AddWithValue("@userId", userId);
            cmd.Parameters.AddWithValue("@moduleCode", Normalize(moduleCode));
            cmd.Parameters.AddWithValue("@actionCode", Normalize(actionCode));
            if ((long)cmd.ExecuteScalar()! != 1)
                return false;
            // Without a sector this method checks the permission matrix only.
            // Lists and aggregate views must obtain their effective scope through GetModuleContext.
            if (!sectorId.HasValue)
                return true;
            if (DashboardResourceCatalog.IsGlobal(Normalize(moduleCode)))
                return true;
            var applicable = new SectorModuleAvailabilityService(_factory)
                .Filter(Normalize(moduleCode), context.AuthorizedSectorIds);
            return sectorId.HasValue ? applicable.Contains(sectorId.Value) : applicable.Count > 0;
        }

        public UserAccessContext GetModuleContext(int userId, string moduleCode, int? selectedSectorId = null,
            string actionCode = PermissionActions.View)
        {
            var context = GetContext(userId);
            var ids = IsAllowed(userId, moduleCode, actionCode)
                ? new SectorModuleAvailabilityService(_factory).Filter(moduleCode, ResolveSelectedSectors(context, selectedSectorId))
                : [];
            return new UserAccessContext
            {
                UserId = context.UserId, CodigoFJ = context.CodigoFJ, ProfileCode = context.ProfileCode,
                HierarchyRank = context.HierarchyRank, ScopeMode = context.ScopeMode,
                AdminAccessEnabled = context.AdminAccessEnabled,
                ReferenceNodeId = context.ReferenceNodeId, AuthorizedSectorIds = ids
            };
        }

        internal static IReadOnlySet<int> ResolveSelectedSectors(UserAccessContext context, int? selectedSectorId)
        {
            if (selectedSectorId is not int id)
                return context.AuthorizedSectorIds;
            return context.AuthorizedSectorIds.Contains(id) ? new HashSet<int> { id } : new HashSet<int>();
        }

        public IReadOnlyList<SectorAccessOption> GetAuthorizedSectors(UserAccessContext context)
        {
            if (context.AuthorizedSectorIds.Count == 0)
                return [];

            using var conn = _factory.CreateOpenConnection();
            using var cmd = conn.CreateCommand();
            var parameterNames = context.AuthorizedSectorIds
                .Select((_, index) => $"@sector{index}")
                .ToArray();
            cmd.CommandText = $@"
                SELECT Id, COALESCE(Code, ''), NamePt, NameJp
                FROM Sectors
                WHERE IsActive = 1 AND Id IN ({string.Join(",", parameterNames)})
                ORDER BY NamePt, Id;";
            var index = 0;
            foreach (var sectorId in context.AuthorizedSectorIds)
                cmd.Parameters.AddWithValue(parameterNames[index++], sectorId);

            var result = new List<SectorAccessOption>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result.Add(new SectorAccessOption(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
            return result;
        }

        public void Demand(int userId, string moduleCode, string actionCode, int? sectorId = null)
        {
            if (!IsAllowed(userId, moduleCode, actionCode, sectorId))
                throw new UnauthorizedAccessException(
                    $"Acesso negado para {moduleCode}:{actionCode} no escopo solicitado.");
        }

        public void DemandProductionImport(int userId, int sectorId, int? selectedSectorId)
        {
            if (sectorId < 0)
                throw new ArgumentException("Selecione um setor valido.");
            var sectors = GetModuleContext(userId, ModuleCodes.Production, selectedSectorId, PermissionActions.Edit).AuthorizedSectorIds;
            if (sectorId > 0 && sectors.Contains(sectorId)) return;
            if (sectorId == 0 && sectors.Count > 0)
            {
                using var conn = _factory.CreateOpenConnection();
                using var command = conn.CreateCommand();
                command.CommandText = "SELECT Id FROM Sectors WHERE IsActive=1";
                using var rows = command.ExecuteReader();
                var active = new HashSet<int>();
                while (rows.Read()) active.Add(rows.GetInt32(0));
                if (active.SetEquals(sectors)) return;
            }
            throw new UnauthorizedAccessException("Selecione um setor autorizado para importar.");
        }

        public void DemandSectorOrAggregate(int userId, string moduleCode, string actionCode, int sectorId)
        {
            if (sectorId > 0)
            {
                Demand(userId, moduleCode, actionCode, sectorId);
                return;
            }

            if (sectorId != 0 || GetModuleContext(userId, moduleCode, null, actionCode).AuthorizedSectorIds.Count == 0)
                throw new UnauthorizedAccessException("Nenhum setor autorizado para a operação solicitada.");
        }

        private static HashSet<int> GetTreeSectorIds(Microsoft.Data.Sqlite.SqliteConnection conn, int referenceNodeId)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                WITH RECURSIVE scope(Id) AS (
                    SELECT Id FROM OrganizationNodes WHERE Id = @referenceNodeId AND IsActive = 1
                    UNION ALL
                    SELECT child.Id
                    FROM OrganizationNodes child
                    JOIN scope parent ON child.ParentId = parent.Id
                    WHERE child.IsActive = 1
                )
                SELECT s.Id
                FROM Sectors s
                JOIN scope ON scope.Id = s.OrganizationNodeId
                WHERE s.IsActive = 1;";
            cmd.Parameters.AddWithValue("@referenceNodeId", referenceNodeId);
            return ReadIds(cmd);
        }

        private static HashSet<int> GetAssignedSectorIds(
            Microsoft.Data.Sqlite.SqliteConnection conn,
            int userId,
            int referenceNodeId)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                WITH RECURSIVE reference_scope(Id) AS (
                    SELECT Id FROM OrganizationNodes
                    WHERE Id = @referenceNodeId AND IsActive = 1
                    UNION ALL
                    SELECT child.Id
                    FROM OrganizationNodes child
                    JOIN reference_scope parent ON child.ParentId = parent.Id
                    WHERE child.IsActive = 1
                )
                SELECT assignment.SectorId
                FROM UserSectorAssignments assignment
                JOIN Sectors sector ON sector.Id = assignment.SectorId AND sector.IsActive = 1
                JOIN OrganizationNodes node ON node.Id = sector.OrganizationNodeId AND node.IsActive = 1
                JOIN reference_scope ON reference_scope.Id = node.Id
                WHERE assignment.UserId = @userId;";
            cmd.Parameters.AddWithValue("@userId", userId);
            cmd.Parameters.AddWithValue("@referenceNodeId", referenceNodeId);
            return ReadIds(cmd);
        }

        private static HashSet<int> ReadIds(Microsoft.Data.Sqlite.SqliteCommand cmd)
        {
            var ids = new HashSet<int>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                ids.Add(reader.GetInt32(0));
            return ids;
        }

        private static string Normalize(string value) => (value ?? string.Empty).Trim().ToLowerInvariant();
    }
}
