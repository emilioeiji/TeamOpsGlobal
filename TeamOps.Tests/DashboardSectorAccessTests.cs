using Dapper;
using TeamOps.Core.Entities;
using TeamOps.Core.Security;
using TeamOps.Data.Db;
using TeamOps.Data.Repositories;
using TeamOps.Data.Security;
using Xunit;

namespace TeamOps.Tests;

public sealed class DashboardSectorAccessTests
{
    [Fact]
    public void AplMonitorDefaultsToAplAndRespectsSectorAndExplicitDisable()
    {
        using var db = new DatabaseTestContext();
        var user = CreateUser(db, "MANAGER");
        var apl = Sector(db, "APL");
        var dad = Sector(db, "DAD");
        var access = new DashboardAccessService(db.Factory);
        var tile = access.DescribeResources(user, null, true).Single(r => r.Key == "aplDh");
        Assert.True(tile.Available);
        Assert.Equal(apl, Assert.Single(tile.Sectors));
        Assert.True(access.CanUseRoute(user, "open:apldh", apl, true));
        Assert.False(access.CanUseRoute(user, "open:apldh", dad, true));
        Assert.False(access.CanUseRoute(CreateUser(db, "GL", "DAD"), "open:apldh", null, true));
        Override(db, apl, ModuleCodes.Production, false);
        Assert.False(access.CanUseRoute(user, "open:apldh", apl, true));
        Assert.False(access.DescribeResources(user, null, true).Single(r => r.Key == "aplDh").Available);
    }

    [Theory]
    [InlineData("GL", "DAD")]
    [InlineData("OP", "IAS")]
    [InlineData("MANAGER", null)]
    public void DashboardSnapshotAndNavigationUseTheSamePolicy(string profile, string? selectedCode)
    {
        using var db = new DatabaseTestContext();
        var user = CreateUser(db, profile, selectedCode == null ? [] : [selectedCode]);
        var selected = selectedCode == null ? (int?)null : Sector(db, selectedCode);
        var service = new DashboardAccessService(db.Factory);
        foreach (var resource in service.DescribeResources(user, selected, true))
        {
            Assert.Equal(service.CanUseRoute(user, resource.Route, selected, true), resource.Available);
            if (!resource.Available) Assert.Empty(resource.Sectors);
        }
    }

    [Fact]
    public void NewSectorReceivesCommonResourcesWithoutImporters()
    {
        using var db = new DatabaseTestContext();
        var org = new OrganizationRepository(db.Factory);
        var sector = org.AddSector("NEW", "Novo", "New", org.GetByCode("5552")!.Id);
        var service = new SectorModuleAvailabilityService(db.Factory);
        Assert.Contains(sector.Id, service.Filter(ModuleCodes.Tasks, [sector.Id]));
        Assert.Contains(sector.Id, service.Filter(ModuleCodes.Hikitsugui, [sector.Id]));
        Assert.Empty(service.Filter(ModuleCodes.Production, [sector.Id]));
        Assert.Empty(service.Filter(ModuleCodes.SobraDePeca, [sector.Id]));
        using var conn = db.Factory.CreateOpenConnection();
        Assert.Equal(0, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM SectorCapabilities WHERE SectorId=@Id;", sector));
    }

    [Fact]
    public void AggregateScopeContainsOnlyEnabledAuthorizedSectors()
    {
        using var db = new DatabaseTestContext();
        var user = CreateUser(db, "MANAGER");
        var dad = Sector(db, "DAD");
        var bareru = Sector(db, "G-BARERU");
        Override(db, dad, ModuleCodes.Tasks, false);
        var auth = new AuthorizationService(db.Factory);
        var scope = auth.GetModuleContext(user, ModuleCodes.Tasks);
        Assert.DoesNotContain(dad, scope.AuthorizedSectorIds);
        Assert.Contains(bareru, scope.AuthorizedSectorIds);
        Assert.False(auth.IsAllowed(user, ModuleCodes.Tasks, PermissionActions.View, dad));
        Assert.Empty(auth.GetModuleContext(user, ModuleCodes.Tasks, dad).AuthorizedSectorIds);
    }

    [Fact]
    public void ReliefCanSwitchOnlyBetweenAuthorizedApplicableSectors()
    {
        using var db = new DatabaseTestContext();
        var user = CreateUser(db, "GL", "DAD", "G-BARERU");
        var auth = new AuthorizationService(db.Factory);
        var session = new UserSession(auth.GetContext(user), auth.GetAuthorizedSectors(auth.GetContext(user)));
        var access = new DashboardAccessService(db.Factory);
        session.SelectSector(Sector(db, "DAD"));
        Assert.False(access.CanUseRoute(user, "open:sobradepeca", session.SelectedSectorId, true));
        session.SelectSector(Sector(db, "G-BARERU"));
        Assert.True(access.CanUseRoute(user, "open:sobradepeca", session.SelectedSectorId, true));
        Assert.Throws<UnauthorizedAccessException>(() => session.SelectSector(Sector(db, "IAS")));
        session.SelectSector(null);
        var resources = access.DescribeResources(user, session.SelectedSectorId, true);
        Assert.Equal(new[] { Sector(db, "DAD"), Sector(db, "G-BARERU") }.Order(),
            Assert.Single(resources, r => r.Route == "open:tasks").Sectors);
        Assert.True(access.CanUseRoute(user, "open:tasks", null, true));
        Assert.True(access.CanUseRoute(user, "open:sobradepeca", null, true));
        auth.DemandSectorOrAggregate(user, ModuleCodes.Tasks, PermissionActions.View, 0);
    }

    [Fact]
    public void AvailabilityCannotGrantPermissionAndUnknownRoutesAreDenied()
    {
        using var db = new DatabaseTestContext();
        var user = CreateUser(db, "OP", "DAD");
        var dad = Sector(db, "DAD");
        Override(db, dad, ModuleCodes.Production, true);
        var access = new DashboardAccessService(db.Factory);
        Assert.False(access.CanUseRoute(user, "open:production", dad, true));
        Assert.False(access.CanUseRoute(user, "open:tasks", Sector(db, "G-BARERU"), true));
        Assert.False(access.CanUseRoute(user, "open:arbitrary", dad, true));
        Assert.False(access.CanUseRoute(user, "open:hikitsugui_read", dad, false));
        Assert.True(access.CanUseRoute(user, "open:hikitsugui_read", dad, true));
    }

    [Fact]
    public void ProductionCanBeEnabledInMultipleSectorsWithoutMovingCapabilities()
    {
        using var db = new DatabaseTestContext();
        var ids = new[] { Sector(db, "IAS"), Sector(db, "APL") };
        foreach (var id in ids) Override(db, id, ModuleCodes.Production, true);
        Assert.Equal(ids.OrderBy(x => x), new SectorModuleAvailabilityService(db.Factory)
            .Filter(ModuleCodes.Production, ids).OrderBy(x => x));
        Assert.Empty(new SectorModuleAvailabilityService(db.Factory).Filter(ModuleCodes.SobraDePeca, ids));
        using var conn = db.Factory.CreateOpenConnection();
        Assert.Equal(1, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM SectorCapabilities WHERE FeatureCode='production.import.gbareru' AND IsActive=1;"));
    }

    [Fact]
    public void InactiveSectorAndDisabledResourceAreExcludedImmediately()
    {
        using var db = new DatabaseTestContext();
        var user = CreateUser(db, "GL", "DAD");
        var dad = Sector(db, "DAD");
        var access = new DashboardAccessService(db.Factory);
        Assert.True(access.CanUseRoute(user, "open:tasks", dad, true));
        Override(db, dad, ModuleCodes.Tasks, false);
        Assert.False(access.CanUseRoute(user, "open:tasks", dad, true));
        Override(db, dad, ModuleCodes.Tasks, true);
        using var conn = db.Factory.CreateOpenConnection();
        conn.Execute("UPDATE Sectors SET IsActive=0 WHERE Id=@dad;", new { dad });
        Assert.False(access.CanUseRoute(user, "open:tasks", dad, true));
        var auth = new AuthorizationService(db.Factory);
        var context = auth.GetContext(user);
        var refreshed = new UserSession(context, auth.GetAuthorizedSectors(context), dad);
        Assert.Equal(dad, refreshed.SelectedSectorId);
        Assert.Empty(auth.GetModuleContext(user, ModuleCodes.Tasks, refreshed.SelectedSectorId).AuthorizedSectorIds);
    }

    [Fact]
    public void ReinitializationPreservesAdministrativeOverrides()
    {
        using var db = new DatabaseTestContext();
        var dad = Sector(db, "DAD");
        Override(db, dad, ModuleCodes.Production, false);
        new DbInitializer(db.Settings).EnsureCreated();
        Assert.Empty(new SectorModuleAvailabilityService(db.Factory).Filter(ModuleCodes.Production, [dad]));
    }

    [Fact]
    public void ExistingVersion14DatabaseIsUpgradedWithoutRecreatingSectors()
    {
        using var db = new DatabaseTestContext();
        var dad = Sector(db, "DAD");
        using (var conn = db.Factory.CreateOpenConnection())
        {
            // The prior schema differs only by this migration's new table and version record.
            conn.Execute(@"DROP TRIGGER TR_MachineEvents_InvalidateFileAfterDelete;
                DROP TABLE ProductionEventFiles;
                DROP TRIGGER TR_Users_AdminAccess_Insert;
                DROP TRIGGER TR_Users_AdminAccess_Update;
                ALTER TABLE Users DROP COLUMN AdminAccessEnabled;
                DROP TABLE SectorModuleAvailability;
                DELETE FROM SchemaMigrations WHERE Version>=15;
                UPDATE Sectors SET NamePt='Existing customized sector' WHERE Id=@dad;", new { dad });
        }
        new DbInitializer(db.Settings).EnsureCreated();
        using var verify = db.Factory.CreateOpenConnection();
        Assert.Equal("Existing customized sector", verify.ExecuteScalar<string>("SELECT NamePt FROM Sectors WHERE Id=@dad;", new { dad }));
        Assert.Equal(18, verify.ExecuteScalar<int>("SELECT MAX(Version) FROM SchemaMigrations;"));
        Assert.Contains(dad, new SectorModuleAvailabilityService(db.Factory).Filter(ModuleCodes.Production, [dad]));
    }

    [Fact]
    public void LegacyProductionAndSobraAssignmentsRemainAvailable()
    {
        using var db = new DatabaseTestContext();
        var service = new SectorModuleAvailabilityService(db.Factory);
        var dad = Sector(db, "DAD");
        var bareru = Sector(db, "G-BARERU");
        Assert.Equal(2, service.Filter(ModuleCodes.Production, [dad, bareru]).Count);
        Assert.Equal(new[] { bareru }, service.Filter(ModuleCodes.SobraDePeca, [dad, bareru]).ToArray());
        Override(db, dad, ModuleCodes.SobraDePeca, true);
        Assert.Empty(service.Filter(ModuleCodes.SobraDePeca, [dad]));
    }

    private static void Override(DatabaseTestContext db, int sector, string module, bool enabled)
    {
        using var conn = db.Factory.CreateOpenConnection();
        conn.Execute(@"INSERT INTO SectorModuleAvailability (SectorId, ModuleCode, IsEnabled) VALUES (@sector,@module,@enabled)
            ON CONFLICT(SectorId,ModuleCode) DO UPDATE SET IsEnabled=excluded.IsEnabled;",
            new { sector, module, enabled = enabled ? 1 : 0 });
    }

    private static int Sector(DatabaseTestContext db, string code)
    {
        using var conn = db.Factory.CreateOpenConnection();
        return conn.ExecuteScalar<int>("SELECT Id FROM Sectors WHERE Code=@code;", new { code });
    }

    private static int CreateUser(DatabaseTestContext db, string profile, params string[] sectors)
    {
        var key = "dash-" + Guid.NewGuid().ToString("N");
        var user = new UserRepository(db.Factory).Add(new User
        {
            Login = key, Name = key, PasswordHash = "unused-test-hash"
        });
        new UserAccessRepository(db.Factory).Configure(user, profile,
            new OrganizationRepository(db.Factory).GetByCode("5552")!.Id,
            sectors.Select(code => Sector(db, code)));
        return user;
    }
}
