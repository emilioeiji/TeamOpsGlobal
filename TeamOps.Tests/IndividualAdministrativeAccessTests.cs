using Dapper;
using TeamOps.Core.Security;
using TeamOps.Data.Repositories;
using TeamOps.Data.Security;
using Xunit;

namespace TeamOps.Tests;

public sealed class IndividualAdministrativeAccessTests
{
    private const string Password = "AdminTest123!";

    [Fact]
    public void AdministrativeGrantIsIndividualAndKeepsGlSectorScope()
    {
        using var db = new DatabaseTestContext();
        var director = Director(db);
        var enabled = Create(db, director, "GL", "DAD", true);
        var disabled = Create(db, director, "GL", "DAD", false);
        var auth = new AuthorizationService(db.Factory);
        Assert.True(auth.IsAllowed(enabled, ModuleCodes.Organization, PermissionActions.Administer));
        Assert.True(auth.IsAllowed(enabled, ModuleCodes.AccessControl, PermissionActions.Administer));
        Assert.False(auth.IsAllowed(disabled, ModuleCodes.Organization, PermissionActions.Administer));
        Assert.Equal("GL", auth.GetContext(enabled).ProfileCode);
        Assert.Equal(new[] { Sector(db, "DAD") }, auth.GetContext(enabled).AuthorizedSectorIds.ToArray());
        Assert.False(auth.IsAllowed(enabled, ModuleCodes.Organization, PermissionActions.Edit, Sector(db, "IAS")));
        var dashboard = new DashboardAccessService(db.Factory).DescribeResources(enabled, Sector(db, "DAD"), true);
        Assert.True(dashboard.Single(item => item.Route == "open:admin").Available);
        Assert.True(dashboard.Single(item => item.Route == "open:accesscontrol").Available);
    }

    [Fact]
    public void LegacyManagerInheritanceIsPreservedButAnExplicitDenialOverridesIt()
    {
        using var db = new DatabaseTestContext();
        var director = Director(db);
        var inherited = Create(db, director, "MANAGER", "DAD", null);
        var disabled = Create(db, director, "MANAGER", "DAD", false);
        var auth = new AuthorizationService(db.Factory);
        Assert.True(auth.IsAllowed(inherited, ModuleCodes.AccessControl, PermissionActions.Administer));
        Assert.False(auth.IsAllowed(disabled, ModuleCodes.AccessControl, PermissionActions.Administer));
    }

    [Theory]
    [InlineData("OP")]
    [InlineData("KL")]
    public void ProfilesBelowGlCannotReceiveAdministrativeAccess(string profile)
    {
        using var db = new DatabaseTestContext();
        var director = Director(db);
        Assert.Throws<InvalidOperationException>(() => Create(db, director, profile, "DAD", true));
        var user = Create(db, director, profile, "DAD", false);
        using var conn = db.Factory.CreateOpenConnection();
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => conn.Execute(
            "UPDATE Users SET AdminAccessEnabled=1 WHERE Id=@user;", new { user }));
    }

    [Fact]
    public void GlAdministratorCannotReadOrResetUsersFromOtherAssignedSectors()
    {
        using var db = new DatabaseTestContext();
        var director = Director(db);
        var gl = Create(db, director, "GL", "DAD", true);
        var local = Create(db, director, "KL", "DAD", false);
        var external = Create(db, director, "OP", "IAS", false);
        var service = new UserAdministrationService(db.Factory);
        var payload = service.GetPayload(gl);
        Assert.Contains(payload.Users, item => item.Id == local);
        Assert.DoesNotContain(payload.Users, item => item.Id == external);
        Assert.All(payload.Sectors, item => Assert.Equal(Sector(db, "DAD"), item.Id));
        Assert.Throws<UnauthorizedAccessException>(() => service.ResetPassword(gl, external, "Changed123!"));
        Assert.Throws<UnauthorizedAccessException>(() => service.UpdateUser(gl, external, Request(db, director, external, false)));
        service.ResetPassword(gl, local, "Changed123!");
    }

    [Fact]
    public void RevokingIndividualAccessInvalidatesTheOldSessionAndAuditsTheChoice()
    {
        using var db = new DatabaseTestContext();
        var director = Director(db);
        var gl = Create(db, director, "GL", "DAD", true);
        var service = new UserAdministrationService(db.Factory);
        var request = Request(db, director, gl, false);
        var user = new AuthenticationService(db.Factory).Authenticate(request.Login, Password).User!;
        service.UpdateUser(director, gl, request);
        Assert.False(new SessionValidationService(db.Factory).IsCurrent(user));
        Assert.False(new AuthorizationService(db.Factory).IsAllowed(gl, ModuleCodes.AccessControl, PermissionActions.Administer));
        using var conn = db.Factory.CreateOpenConnection();
        Assert.Contains("AdminAccess=False", conn.ExecuteScalar<string>(@"
            SELECT Details FROM SecurityAudit WHERE EventType='UserAccessConfigured' AND TargetId=@target ORDER BY Id DESC LIMIT 1;",
            new { target = gl.ToString() }));
    }

    [Fact]
    public void DelegatedAdministratorsCannotGrantAdministrationOrModifyGlobalCatalogs()
    {
        using var db = new DatabaseTestContext();
        var director = Director(db);
        var sv = Create(db, director, "SV", "DAD", true);
        var gl = Create(db, director, "GL", "DAD", false);
        var service = new UserAdministrationService(db.Factory);
        Assert.Throws<UnauthorizedAccessException>(() => service.UpdateUser(sv, gl, Request(db, director, gl, true)));
        Assert.Throws<UnauthorizedAccessException>(() => new AdministrativeScopeService(db.Factory).DemandGlobal(sv, PermissionActions.Edit));
        Assert.Throws<UnauthorizedAccessException>(() => new PermissionMatrixAdministrationService(db.Factory).GetPayload(sv));
        Assert.Throws<UnauthorizedAccessException>(() => service.ResetPassword(sv, director, "Changed123!"));
    }

    [Fact]
    public void LoweringAnEnabledProfileRequiresRemovingTheAdministrativeGrant()
    {
        using var db = new DatabaseTestContext();
        var director = Director(db);
        var gl = Create(db, director, "GL", "DAD", true);
        var service = new UserAdministrationService(db.Factory);
        Assert.Throws<InvalidOperationException>(() => service.UpdateUser(director, gl,
            Request(db, director, gl, true) with { ProfileCode = "KL" }));
        service.UpdateUser(director, gl, Request(db, director, gl, false) with { ProfileCode = "KL" });
        Assert.False(new AuthorizationService(db.Factory).IsAllowed(gl, ModuleCodes.Organization, PermissionActions.Administer));
    }

    private static int Director(DatabaseTestContext db) => new FirstRunProvisioningService(db.Factory)
        .ProvisionDirector("director", "Director", Password);

    private static int Sector(DatabaseTestContext db, string code)
    {
        using var conn = db.Factory.CreateOpenConnection();
        return conn.ExecuteScalar<int>("SELECT Id FROM Sectors WHERE Code=@code;", new { code });
    }

    private static int Create(DatabaseTestContext db, int director, string profile, string sectorCode, bool? enabled)
    {
        var key = "FJ-" + Guid.NewGuid().ToString("N")[..10];
        var sector = Sector(db, sectorCode);
        using var conn = db.Factory.CreateOpenConnection();
        conn.Execute(@"INSERT OR IGNORE INTO Shifts(Id,NamePt,NameJp) VALUES(1,'Turno','Shift');
            INSERT OR IGNORE INTO Groups(Id,NamePt,NameJp) VALUES(1,'Grupo','Group');
            INSERT INTO Operators(CodigoFJ,NameRomanji,NameNihongo,ShiftId,GroupId,SectorId,StartDate,Trainer,Status)
            VALUES(@key,@key,@key,1,1,@sector,date('now'),0,1);", new { key, sector });
        var unit = new OrganizationRepository(db.Factory).GetByCode("5552")!.Id;
        var assigned = profile is "GL" or "KL" or "OP";
        return new UserAdministrationService(db.Factory).CreateUser(director,
            new(key, key, key, profile, unit, assigned ? [sector] : [], true, enabled), Password);
    }

    private static UserAdministrationSaveRequest Request(DatabaseTestContext db, int director, int user, bool? enabled)
    {
        var row = new UserAdministrationService(db.Factory).GetPayload(director).Users.Single(item => item.Id == user);
        return new(row.Login, row.CodigoFJ, row.Name, row.ProfileCode, row.ReferenceNodeId, row.SectorIds, row.IsActive, enabled);
    }
}
